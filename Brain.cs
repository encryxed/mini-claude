using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace MiniClaude;

public enum NoticeKind { Done, Error, Attention, Info }
public enum Decision { Allow, AlwaysAllow, Deny, Handoff }

public sealed class Notice
{
    public NoticeKind Kind;
    public string Title = "";
    public string Body = "";
    public IntPtr Hwnd;
    public string? SessionId;
    public DateTime Expires;
    public Action? OnClick;
}

public sealed class SessionInfo
{
    public string Id = "";
    public string Cwd = "";
    public string Project = "Claude";
    public bool Busy;
    public string? Tool;
    public bool WaitingUser;
    public DateTime LastEvent = DateTime.Now;
    public IntPtr Hwnd;
}

public sealed class PendingPermission
{
    public string SessionId = "";
    public string Project = "";
    public string Tool = "";
    public string ToolLabel = "";
    public string Title = "";
    public string Detail = "";
    public string Subtitle = "";
    public JsonNode? Input;
    public JsonArray? Suggestions;
    public string SuggestionText = "";
    public IntPtr Hwnd;
    public DateTime Created = DateTime.Now;
    public DateTime Deadline;
    public CancellationTokenRegistration AbortReg;
    public readonly TaskCompletionSource<string?> Tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

internal static class J
{
    public static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    public static bool Bool(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;
}

/// <summary>All Claude state lives here. Only ever touched on the UI thread.</summary>
public sealed class Brain
{
    private static readonly Task<string?> NoAnswer = Task.FromResult<string?>(null);

    private readonly Settings _s;
    private readonly Dispatcher _ui;
    public readonly Dictionary<string, SessionInfo> Sessions = new();
    public readonly List<PendingPermission> Pending = new();
    public Notice? Notice { get; private set; }
    public bool PauseExpiry;
    public string? LastAutoAllowed;

    public event Action? Changed;
    public event Action<SoundKind>? Sound;
    public event Action? WantShow;
    public event Action? AutoAllowed;

    private DateTime _happyUntil, _sadUntil, _oopsUntil, _angryUntil, _excitedUntil;

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
    private DateTime _lastActivity = DateTime.Now, _lastInteraction = DateTime.Now;

    public Brain(Settings s, Dispatcher ui) { _s = s; _ui = ui; }

    public void NoteInteraction() => _lastInteraction = DateTime.Now;

    // ------------------------------------------------------------------ events

    public Task<string?> Handle(JsonObject ev, IntPtr hwnd, CancellationToken aborted)
    {
        string name = J.Str(ev["hook_event_name"]) ?? "";
        string sid = J.Str(ev["session_id"]) ?? "unknown";
        var s = GetSession(sid, J.Str(ev["cwd"]), hwnd);
        var now = DateTime.Now;
        s.LastEvent = now;
        _lastActivity = now;

        try
        {
            switch (name)
            {
                case "PermissionRequest":
                    return OnPermission(ev, s, aborted);

                case "UserPromptSubmit":
                    s.Busy = true; s.Tool = null; s.WaitingUser = false;
                    _excitedUntil = now.AddSeconds(1.2);   // "ooh, a new task!"
                    DropPending(s, "new prompt");
                    DismissNoticeFor(s);
                    break;

                case "PreToolUse":
                {
                    var tool = J.Str(ev["tool_name"]);
                    s.Busy = true; s.Tool = tool; s.WaitingUser = false;
                    if (tool == "AskUserQuestion") AskUser(s, $"Claude has a question · {s.Project}", "Answer it in Claude.");
                    break;
                }

                case "PostToolUse":
                case "PostToolUseFailure":
                {
                    var tool = J.Str(ev["tool_name"]);
                    s.Tool = null; s.Busy = true; s.WaitingUser = false;
                    DropMatching(s, tool, ev["tool_input"]);
                    if (Notice?.SessionId == s.Id && Notice.Kind == NoticeKind.Attention) Notice = null;
                    if (name == "PostToolUseFailure")
                    {
                        if (J.Bool(ev["is_interrupt"])) s.Busy = false;
                        else _oopsUntil = now.AddSeconds(1.4);
                    }
                    break;
                }

                case "Stop":
                {
                    s.Busy = false; s.Tool = null; s.WaitingUser = false;
                    DropPending(s, "stopped");
                    _happyUntil = now.AddSeconds(4);
                    var msg = Clean(J.Str(ev["last_assistant_message"]), 220);
                    ShowNotice(NoticeKind.Done, $"Done · {s.Project}", msg.Length > 0 ? msg : "Claude finished and is waiting for you.", s, 25);
                    Sound?.Invoke(SoundKind.Done);
                    break;
                }

                case "StopFailure":
                {
                    s.Busy = false; s.Tool = null;
                    DropPending(s, "error");
                    _sadUntil = now.AddSeconds(10);
                    var details = J.Str(ev["error_details"]) ?? J.Str(ev["last_assistant_message"]) ?? "";
                    ShowNotice(NoticeKind.Error, $"{FriendlyError(J.Str(ev["error"]))} · {s.Project}", Clean(details, 200), s, 40);
                    Sound?.Invoke(SoundKind.Error);
                    break;
                }

                case "Notification":
                    OnNotification(ev, s);
                    break;

                case "SessionEnd":
                    DropPending(s, "session ended");
                    if (Notice?.SessionId == s.Id && Notice.Kind == NoticeKind.Attention) Notice = null;
                    Sessions.Remove(s.Id);
                    break;
            }
        }
        catch (Exception ex) { Log.Write($"event {name} failed: {ex}"); }
        finally { Changed?.Invoke(); }
        return NoAnswer;
    }

    private void OnNotification(JsonObject ev, SessionInfo s)
    {
        var type = J.Str(ev["notification_type"]) ?? "";
        var message = J.Str(ev["message"]) ?? "";
        switch (type)
        {
            case "permission_prompt":
                if (Pending.Any(p => p.SessionId == s.Id)) return; // the pet is already asking
                AskUser(s, $"Needs your OK · {s.Project}", message.Length > 0 ? message : "Claude is waiting for permission.");
                break;
            case "idle_prompt":
                s.Busy = false; s.Tool = null;
                break;
            case "elicitation_dialog":
            case "elicitation_url_dialog":
            case "agent_needs_input":
                AskUser(s, $"{J.Str(ev["title"]) ?? "Needs your input"} · {s.Project}", message);
                break;
        }
    }

    private void AskUser(SessionInfo s, string title, string body)
    {
        s.WaitingUser = true;
        ShowNotice(NoticeKind.Attention, title, body, s, 180);
        Sound?.Invoke(SoundKind.Alert);
        WantShow?.Invoke();
    }

    // ------------------------------------------------------------------ permissions

    private Task<string?> OnPermission(JsonObject ev, SessionInfo s, CancellationToken aborted)
    {
        var tool = J.Str(ev["tool_name"]) ?? "?";

        // These need real answers typed into Claude's own UI; never auto-approve them.
        if (tool is "AskUserQuestion" or "ExitPlanMode")
        {
            AskUser(s, tool == "ExitPlanMode" ? $"Plan ready for review · {s.Project}" : $"Claude has a question · {s.Project}", "Open Claude to respond.");
            return NoAnswer;
        }

        switch (_s.Mode)
        {
            case PermissionMode.Off:
                return NoAnswer;
            case PermissionMode.AutoAll:
                return AutoAllow(tool);
            case PermissionMode.AutoMcp when tool.StartsWith("mcp__", StringComparison.Ordinal):
                return AutoAllow(tool);
        }

        var input = ev["tool_input"];
        var (label, title, detail, subtitle) = Describe(tool, input);
        var p = new PendingPermission
        {
            SessionId = s.Id,
            Project = s.Project,
            Tool = tool,
            ToolLabel = label,
            Title = title,
            Detail = detail,
            Subtitle = subtitle,
            Input = input?.DeepClone(),
            Suggestions = ev["permission_suggestions"] is JsonArray arr && arr.Count > 0 ? (JsonArray)arr.DeepClone() : null,
            Hwnd = s.Hwnd,
            Deadline = DateTime.Now.AddSeconds(_s.HandoffSeconds > 0 ? _s.HandoffSeconds : 3500),
        };
        p.SuggestionText = DescribeSuggestions(p.Suggestions);
        Pending.Add(p);
        if (aborted.CanBeCanceled)
            p.AbortReg = aborted.Register(() => _ui.BeginInvoke(() => Finish(p, null, "answered elsewhere")));
        Log.Write($"permission asked: {s.Project} {tool}");
        Sound?.Invoke(SoundKind.Alert);
        WantShow?.Invoke();
        return p.Tcs.Task;
    }

    private Task<string?> AutoAllow(string tool)
    {
        LastAutoAllowed = $"{tool} at {DateTime.Now:HH:mm:ss}";
        Log.Write($"auto-allowed {tool} (mode {_s.Mode})");
        AutoAllowed?.Invoke();
        return Task.FromResult<string?>(AllowJson(null));
    }

    public void Resolve(PendingPermission p, Decision d)
    {
        string? json = d switch
        {
            Decision.Allow => AllowJson(null),
            Decision.AlwaysAllow => AllowJson(p.Suggestions),
            Decision.Deny => DenyJson(),
            _ => null,
        };
        if (!Finish(p, json, d.ToString())) return;
        if (d == Decision.Handoff && Sessions.TryGetValue(p.SessionId, out var s))
        {
            s.WaitingUser = true;
            ShowNotice(NoticeKind.Attention, $"Answer in Claude · {p.Project}", "Claude's own permission prompt is up now.", s, 120);
        }
        if (d == Decision.Deny) _angryUntil = DateTime.Now.AddSeconds(2.5);
        if (d is Decision.Allow or Decision.AlwaysAllow) _happyUntil = DateTime.Now.AddSeconds(1.5);
        Changed?.Invoke();
    }

    private bool Finish(PendingPermission p, string? json, string why)
    {
        if (!Pending.Remove(p)) return false;
        p.AbortReg.Dispose();
        p.Tcs.TrySetResult(json);
        Log.Write($"permission {p.Tool} ({p.Project}) -> {why}");
        Changed?.Invoke();
        return true;
    }

    private void DropPending(SessionInfo s, string why)
    {
        foreach (var p in Pending.Where(p => p.SessionId == s.Id).ToList()) Finish(p, null, why);
    }

    private void DropMatching(SessionInfo s, string? tool, JsonNode? input)
    {
        foreach (var p in Pending.Where(p => p.SessionId == s.Id && p.Tool == tool && JsonNode.DeepEquals(p.Input, input)).ToList())
            Finish(p, null, "answered elsewhere");
    }

    public static string AllowJson(JsonArray? perms)
    {
        var decision = new JsonObject { ["behavior"] = "allow" };
        if (perms is { Count: > 0 }) decision["updatedPermissions"] = perms.DeepClone();
        return Wrap(decision);
    }

    public static string DenyJson() =>
        Wrap(new JsonObject { ["behavior"] = "deny", ["message"] = "The user denied this from the Mini Claude desktop pet." });

    private static string Wrap(JsonObject decision) =>
        new JsonObject
        {
            ["hookSpecificOutput"] = new JsonObject { ["hookEventName"] = "PermissionRequest", ["decision"] = decision },
        }.ToJsonString();

    // ------------------------------------------------------------------ tick / mood

    public void Tick()
    {
        var now = DateTime.Now;
        foreach (var p in Pending.Where(p => now >= p.Deadline).ToList()) Resolve(p, Decision.Handoff);

        if (Notice != null && !PauseExpiry && now >= Notice.Expires) { Notice = null; Changed?.Invoke(); }

        foreach (var s in Sessions.Values)
            if (s.Busy && now - s.LastEvent > TimeSpan.FromMinutes(6)) { s.Busy = false; s.Tool = null; Changed?.Invoke(); }

        foreach (var id in Sessions.Values.Where(s => now - s.LastEvent > TimeSpan.FromHours(3) && !s.Busy).Select(s => s.Id).ToList())
            Sessions.Remove(id);
    }

    public Mood CurrentMood()
    {
        var now = DateTime.Now;
        if (Pending.Count > 0) return Mood.Alert;
        if (Sessions.Values.Any(s => s.WaitingUser)) return Mood.Question;
        if (now < _angryUntil) return Mood.Angry;
        if (now < _sadUntil) return Mood.Sad;
        if (now < _happyUntil) return Mood.Happy;
        if (now < _oopsUntil) return Mood.Oops;
        if (now < _excitedUntil) return Mood.Excited;
        var busy = Sessions.Values.Where(s => s.Busy).ToList();
        if (busy.Any(s => s.Tool != null)) return Mood.Working;
        if (busy.Count > 0) return Mood.Thinking;
        var quietFor = Min(now - _lastActivity, now - _lastInteraction);
        if (quietFor > TimeSpan.FromMinutes(10)) return Mood.Sleepy;
        if (quietFor > TimeSpan.FromMinutes(3)) return Mood.Bored;
        return Mood.Idle;
    }

    public int BusyCount => Sessions.Values.Count(s => s.Busy);

    public string Summary()
    {
        if (Sessions.Count == 0) return "Mini Claude: no Claude sessions seen yet";
        var sb = new StringBuilder();
        foreach (var s in Sessions.Values.OrderByDescending(s => s.LastEvent).Take(6))
        {
            string state = Pending.Any(p => p.SessionId == s.Id) ? "needs permission"
                : s.WaitingUser ? "waiting for you"
                : s.Busy ? (s.Tool != null ? $"using {Short(s.Tool)}" : "thinking")
                : "idle";
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(s.Project).Append(": ").Append(state);
        }
        if (LastAutoAllowed != null) sb.Append("\nLast auto-allowed: ").Append(LastAutoAllowed);
        return sb.ToString();
    }

    // ------------------------------------------------------------------ notices

    public void ShowNotice(NoticeKind kind, string title, string body, SessionInfo? s, int seconds, Action? onClick = null)
    {
        Notice = new Notice
        {
            Kind = kind, Title = title, Body = body, SessionId = s?.Id, Hwnd = s?.Hwnd ?? IntPtr.Zero,
            Expires = DateTime.Now.AddSeconds(seconds), OnClick = onClick,
        };
        Changed?.Invoke();
    }

    public void DismissNotice() { if (Notice != null) { Notice = null; Changed?.Invoke(); } }

    private void DismissNoticeFor(SessionInfo s)
    {
        if (Notice != null && Notice.SessionId == s.Id && Notice.Kind != NoticeKind.Error) Notice = null;
    }

    // ------------------------------------------------------------------ helpers

    private SessionInfo GetSession(string id, string? cwd, IntPtr hwnd)
    {
        if (!Sessions.TryGetValue(id, out var s)) { s = new SessionInfo { Id = id }; Sessions[id] = s; }
        if (!string.IsNullOrEmpty(cwd) && cwd != s.Cwd)
        {
            s.Cwd = cwd;
            var name = Path.GetFileName(cwd.TrimEnd('\\', '/'));
            s.Project = string.IsNullOrEmpty(name) ? cwd : name;
        }
        if (hwnd != IntPtr.Zero) s.Hwnd = hwnd;
        return s;
    }

    public static string Short(string tool)
    {
        if (tool.StartsWith("mcp__", StringComparison.Ordinal))
        {
            var rest = tool[5..];
            int i = rest.IndexOf("__", StringComparison.Ordinal);
            return i > 0 ? $"{rest[..i]} › {rest[(i + 2)..]}" : rest;
        }
        return tool;
    }

    private static (string Label, string Title, string Detail, string Subtitle) Describe(string tool, JsonNode? input)
    {
        string F(string key) => J.Str(input?[key]) ?? "";
        string compact = input == null ? "" : Trunc(input.ToJsonString(new JsonSerializerOptions { WriteIndented = false }), 600);

        if (tool.StartsWith("mcp__", StringComparison.Ordinal))
            return ($"MCP · {Short(tool)}", "wants to use an MCP tool", compact == "{}" ? "(no arguments)" : compact, "");

        return tool switch
        {
            "Bash" => ("Bash", "wants to run a command", Trunc(F("command"), 700), F("description")),
            "PowerShell" => ("PowerShell", "wants to run a PowerShell command", Trunc(F("command"), 700), F("description")),
            "Edit" or "MultiEdit" => (tool, "wants to edit a file", F("file_path"), ""),
            "Write" => ("Write", "wants to write a file", F("file_path"), ""),
            "Read" => ("Read", "wants to read a file", F("file_path"), ""),
            "NotebookEdit" => ("NotebookEdit", "wants to edit a notebook", F("notebook_path"), ""),
            "WebFetch" => ("WebFetch", "wants to open a web page", F("url"), Trunc(F("prompt"), 140)),
            "WebSearch" => ("WebSearch", "wants to search the web", F("query"), ""),
            "Glob" or "Grep" => (tool, "wants to search files", F("pattern"), F("path")),
            "Task" or "Agent" => (tool, "wants to start a subagent", F("description"), ""),
            _ => (tool, $"wants to use {tool}", compact, ""),
        };
    }

    private static string DescribeSuggestions(JsonArray? suggestions)
    {
        if (suggestions == null) return "";
        var parts = new List<string>();
        foreach (var node in suggestions)
        {
            if (node is not JsonObject o) continue;
            string where = (J.Str(o["destination"]) ?? "") switch
            {
                "session" => "for this session",
                "localSettings" => "in this project (local settings)",
                "projectSettings" => "in this project",
                "userSettings" => "everywhere (user settings)",
                var d => d,
            };
            switch (J.Str(o["type"]))
            {
                case "addRules":
                    var rules = (o["rules"] as JsonArray)?.OfType<JsonObject>()
                        .Select(r => J.Str(r["ruleContent"]) is { Length: > 0 } rc ? $"{J.Str(r["toolName"])}({rc})" : J.Str(r["toolName"]) ?? "?")
                        .ToList() ?? new List<string>();
                    parts.Add($"Always allow {string.Join(", ", rules)} {where}");
                    break;
                case "setMode":
                    parts.Add($"Switch to {J.Str(o["mode"])} mode {where}");
                    break;
                case "addDirectories":
                    var dirs = (o["directories"] as JsonArray)?.Select(d => J.Str(d)).Where(d => d != null) ?? Enumerable.Empty<string?>();
                    parts.Add($"Allow access to {string.Join(", ", dirs)} {where}");
                    break;
                default:
                    parts.Add($"{J.Str(o["type"])} {where}");
                    break;
            }
        }
        return string.Join("\n", parts);
    }

    private static string FriendlyError(string? code) => code switch
    {
        "rate_limit" => "Rate limit hit",
        "authentication_failed" or "oauth_org_not_allowed" => "Login problem",
        "billing_error" or "account_on_hold" => "Billing problem",
        "server_error" => "Anthropic server error",
        "max_output_tokens" => "Hit the output limit",
        "model_not_found" => "Model not found",
        _ => "Claude hit an error",
    };

    private static string Clean(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var t = Regex.Replace(text, @"[`*#>_]+", "");
        t = Regex.Replace(t, @"\s+", " ").Trim();
        return Trunc(t, max);
    }

    private static string Trunc(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
