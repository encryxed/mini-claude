using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MiniClaude;

/// <summary>Headless commands: --install-hooks, --uninstall-hooks, --status, --render-preview DIR.</summary>
internal static class Cli
{
    public static int Run(string[] args)
    {
        try
        {
            switch (args[0].ToLowerInvariant())
            {
                case "--install-hooks":
                    Out(HookInstaller.Install());
                    return 0;
                case "--uninstall-hooks":
                    Out(HookInstaller.Uninstall());
                    return 0;
                case "--status":
                    Out($"hooks installed: {HookInstaller.IsInstalled()} ({HookInstaller.SettingsPath})");
                    return HookInstaller.IsInstalled() ? 0 : 1;
                case "--render-preview":
                    RenderPreview(args.Length > 1 ? args[1] : Path.Combine(Log.Dir, "preview"));
                    return 0;
                default:
                    Out("unknown option " + args[0]);
                    return 2;
            }
        }
        catch (Exception ex)
        {
            Out("error: " + ex.Message);
            Log.Write("cli failed: " + ex);
            return 1;
        }
    }

    private static void Out(string s)
    {
        Log.Write("cli: " + s);
        try { Console.Out.WriteLine(s); Console.Out.Flush(); } catch { /* no console attached */ }
    }

    /// <summary>Renders every mood with the real renderer so the art can be checked without running the pet.</summary>
    private static void RenderPreview(string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (Mood mood in Enum.GetValues<Mood>())
        {
            var view = new PetView { Px = 6 };
            var anim = new Animator(view.Particles);
            var ctx = new AnimContext { Badge = mood == Mood.Working ? 2 : 0 };
            Pose pose = new();
            for (double t = 0; t < 0.95; t += 1.0 / 30) pose = anim.Update(mood, 10 + t, 1.0 / 30, ctx);
            view.Pose = pose;
            var host = new Border { Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)), Child = view };
            host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            host.Arrange(new Rect(host.DesiredSize));
            host.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)host.ActualWidth, (int)host.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(host);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(Path.Combine(dir, $"{mood}.png"));
            enc.Save(fs);
        }
        Out("preview written to " + dir);
    }
}
