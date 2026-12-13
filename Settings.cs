using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiniClaude;

public enum PermissionMode
{
    Ask,      // every permission request pops up on the pet
    AutoMcp,  // MCP tools are approved automatically, everything else pops up
    AutoAll,  // everything is approved automatically (deny rules in Claude settings still win)
    Off       // pet stays out of it, Claude asks in its own UI
}

public sealed class Settings
{
    public PermissionMode Mode { get; set; } = PermissionMode.Ask;
    /// <summary>Seconds the pet waits for a click before handing the question back to Claude's own prompt. 0 = never.</summary>
    public int HandoffSeconds { get; set; } = 45;
    public int Scale { get; set; } = 3;
    public bool Topmost { get; set; } = true;
    public bool Walk { get; set; } = true;
    public bool Gravity { get; set; } = true;
    public bool Sounds { get; set; } = true;
    public bool Hidden { get; set; }
    public int? PosX { get; set; }
    public int? PosY { get; set; }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static string FilePath => Path.Combine(Log.Dir, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new Settings();
                s.Scale = Math.Clamp(s.Scale, 2, 6);
                s.HandoffSeconds = Math.Clamp(s.HandoffSeconds, 0, 3000);
                if (!Enum.IsDefined(s.Mode)) s.Mode = PermissionMode.Ask;
                return s;
            }
        }
        catch (Exception ex) { Log.Write("settings load failed, using defaults: " + ex.Message); }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception ex) { Log.Write("settings save failed: " + ex.Message); }
    }
}
