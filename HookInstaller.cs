using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MiniClaude;

/// <summary>Adds/removes our http hooks in ~/.claude/settings.json without touching anything else in it.</summary>
public static class HookInstaller
{
    // Only events that exist on Claude Code 2.1.317 (verified). Interrupt needs 2.1.335+, don't add it.
    private static readonly (string Event, string? Matcher, int Timeout)[] Spec =
    {
        ("UserPromptSubmit", null, 5),
        ("PreToolUse", "*", 5),
        ("PermissionRequest", "*", 3600),   // the pet itself decides when to hand back to Claude
        ("PostToolUse", "*", 5),
        ("PostToolUseFailure", "*", 5),
        ("Notification", null, 5),
        ("Stop", null, 5),
        ("StopFailure", null, 5),
        ("SessionEnd", null, 2),
    };

    public static string ClaudeDir =>
        Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } d
            ? d
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");

    public static string SettingsPath => Path.Combine(ClaudeDir, "settings.json");

    private static readonly JsonDocumentOptions ReadOpts = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly JsonSerializerOptions WriteOpts = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static bool IsOurs(JsonNode? h) =>
        h is JsonObject o && J.Str(o["type"]) == "http" &&
        (J.Str(o["url"]) ?? "").Contains(HookServer.HookPath, StringComparison.OrdinalIgnoreCase);

    public static bool IsInstalled()
    {
        try
        {
            var root = Load(out _);
            if (root["hooks"] is not JsonObject hooks) return false;
            foreach (var (ev, _, _) in Spec)
            {
                if (hooks[ev] is not JsonArray groups) return false;
                bool found = groups.OfType<JsonObject>().Any(g => g["hooks"] is JsonArray hs &&
                    hs.Any(h => IsOurs(h) && J.Str(h!["url"]) == HookServer.Url));
                if (!found) return false;
            }
            return true;
        }
        catch { return false; }
    }

    public static string Install()
    {
        var root = Load(out bool existed);
        Backup(existed);
        if (root["hooks"] is null) root["hooks"] = new JsonObject();
        if (root["hooks"] is not JsonObject hooks) throw new InvalidDataException("\"hooks\" in settings.json is not an object; not touching it.");

        RemoveOurs(hooks);
        foreach (var (ev, matcher, timeout) in Spec)
        {
            if (hooks[ev] is null) hooks[ev] = new JsonArray();
            if (hooks[ev] is not JsonArray groups) throw new InvalidDataException($"hooks.{ev} is not an array; not touching it.");
            var group = new JsonObject();
            if (matcher != null) group["matcher"] = matcher;
            group["hooks"] = new JsonArray(new JsonObject
            {
                ["type"] = "http",
                ["url"] = HookServer.Url,
                ["timeout"] = timeout,
            });
            groups.Add(group);
        }
        Save(root);
        return $"Hooks installed in {SettingsPath}";
    }

    public static string Uninstall()
    {
        if (!File.Exists(SettingsPath)) return "No Claude settings file, nothing to remove.";
        var root = Load(out bool existed);
        if (root["hooks"] is not JsonObject hooks || !RemoveOurs(hooks)) return "Mini Claude hooks were not installed.";
        Backup(existed);
        if (hooks.Count == 0) root.Remove("hooks");
        Save(root);
        return $"Hooks removed from {SettingsPath}";
    }

    /// <summary>Removes only handlers that point at /miniclaude/hook. Returns true if anything changed.</summary>
    private static bool RemoveOurs(JsonObject hooks)
    {
        bool changed = false;
        foreach (var key in hooks.Select(kv => kv.Key).ToList())
        {
            if (hooks[key] is not JsonArray groups) continue;
            bool touchedThis = false;
            for (int i = groups.Count - 1; i >= 0; i--)
            {
                if (groups[i] is not JsonObject g || g["hooks"] is not JsonArray hs) continue;
                int before = hs.Count;
                for (int j = hs.Count - 1; j >= 0; j--) if (IsOurs(hs[j])) hs.RemoveAt(j);
                if (hs.Count != before)
                {
                    changed = touchedThis = true;
                    if (hs.Count == 0) groups.RemoveAt(i);
                }
            }
            if (touchedThis && groups.Count == 0) hooks.Remove(key);
        }
        return changed;
    }

    private static JsonObject Load(out bool existed)
    {
        existed = File.Exists(SettingsPath);
        if (!existed) return new JsonObject();
        var text = File.ReadAllText(SettingsPath);
        if (string.IsNullOrWhiteSpace(text)) return new JsonObject();
        return JsonNode.Parse(text, documentOptions: ReadOpts) as JsonObject
               ?? throw new InvalidDataException("settings.json is not a JSON object; not touching it.");
    }

    private static void Backup(bool existed)
    {
        if (!existed) return;
        var original = SettingsPath + ".miniclaude-original";
        if (!File.Exists(original)) File.Copy(SettingsPath, original);          // first-ever state, kept forever
        File.Copy(SettingsPath, SettingsPath + ".miniclaude-prev", true);        // state right before this write
    }

    private static void Save(JsonObject root)
    {
        Directory.CreateDirectory(ClaudeDir);
        var tmp = SettingsPath + ".miniclaude.tmp";
        File.WriteAllText(tmp, root.ToJsonString(WriteOpts) + "\n", new UTF8Encoding(false));
        // Validate what we are about to write before swapping it in.
        JsonNode.Parse(File.ReadAllText(tmp));
        File.Move(tmp, SettingsPath, true);
        Log.Write("wrote " + SettingsPath);
    }
}
