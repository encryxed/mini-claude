using System;
using System.IO;

namespace MiniClaude;

internal static class Log
{
    private static readonly object Gate = new();

    private static readonly Lazy<string> DirLazy = new(PickDir);

    /// <summary>Portable: settings + log live in a "data" folder next to the exe (D:), falling back to %APPDATA%.</summary>
    public static string Dir => DirLazy.Value;

    private static string PickDir()
    {
        try
        {
            var portable = Path.Combine(AppContext.BaseDirectory, "data");
            Directory.CreateDirectory(portable);
            var probe = Path.Combine(portable, ".write-test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return portable;
        }
        catch { /* read-only location, use the roaming profile */ }
        var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MiniClaude");
        Directory.CreateDirectory(d);
        return d;
    }

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var path = Path.Combine(Dir, "log.txt");
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 1_000_000) File.Move(path, path + ".old", true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch { /* logging must never crash the pet */ }
    }
}
