using System;
using System.Collections.Generic;
using System.IO;
using System.Media;

namespace MiniClaude;

public enum SoundKind { Done, Alert, Error, Boop }

/// <summary>Tiny 8-bit blips synthesized in memory - no audio files to ship.</summary>
internal static class Sfx
{
    private static readonly Dictionary<SoundKind, SoundPlayer> Players = new();

    public static void Play(SoundKind kind)
    {
        try
        {
            if (!Players.TryGetValue(kind, out var p))
            {
                var wav = kind switch
                {
                    SoundKind.Done => Tones((1046.5, 70), (1318.5, 70), (1568.0, 140)),
                    SoundKind.Alert => Tones((1760.0, 60), (0, 40), (1760.0, 60), (0, 40), (2093.0, 110)),
                    SoundKind.Error => Tones((523.3, 110), (392.0, 110), (261.6, 200)),
                    _ => Tones((1318.5, 40), (1975.5, 60)),
                };
                p = new SoundPlayer(new MemoryStream(wav));
                p.Load();
                Players[kind] = p; // keep a reference: SoundPlayer plays from this buffer asynchronously
            }
            p.Play();
        }
        catch (Exception ex) { Log.Write("sound failed: " + ex.Message); }
    }

    private static byte[] Tones(params (double Hz, int Ms)[] notes)
    {
        const int rate = 22050;
        var samples = new List<short>();
        foreach (var (hz, ms) in notes)
        {
            int n = rate * ms / 1000;
            for (int i = 0; i < n; i++)
            {
                if (hz <= 0) { samples.Add(0); continue; }
                double t = (double)i / rate;
                double env = Math.Min(1.0, i / (rate * 0.004)) * Math.Exp(-3.0 * i / n); // click-free attack, soft decay
                double square = Math.Sin(2 * Math.PI * hz * t) >= 0 ? 1 : -1;
                samples.Add((short)(square * env * 0.09 * short.MaxValue));
            }
        }
        using var ms2 = new MemoryStream();
        using var w = new BinaryWriter(ms2);
        int dataBytes = samples.Count * 2;
        w.Write("RIFF"u8.ToArray()); w.Write(36 + dataBytes); w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8.ToArray()); w.Write(dataBytes);
        foreach (var s in samples) w.Write(s);
        w.Flush();
        return ms2.ToArray();
    }
}
