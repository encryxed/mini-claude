using System.Collections.Generic;

namespace MiniClaude;

public enum Mood { Idle, Sleepy, Thinking, Working, Alert, Question, Happy, Sad, Oops, Love, Dizzy, Dragged, Falling, Wave, Angry, Excited, Bored }

public enum EyeShape { Normal, Closed, Happy, Sad, Surprised, Cross, Squint, Heart, Oops, Angry, Half }
public enum MouthShape { None, Smile, Open, Frown, Yawn, Wavy }
public enum Glyph { None, Bang, Question }
public enum PKind { Heart, Zed, Sparkle, Drop, Smoke, Note, Confetti }

/// <summary>One frame of the mascot. Units are "art pixels" (half a block of the original mascot).</summary>
public sealed class Pose
{
    public EyeShape Eyes = EyeShape.Normal;
    public MouthShape Mouth = MouthShape.None;
    public int EyeDx, EyeDy;
    public int ArmL, ArmR;          // vertical offset of each arm, negative = raised
    public double BodyDy;           // negative = up (jump), positive = squash / sit
    public int BodyDx;              // sideways sway / shake
    public int LiftLegs;            // 0 none, 1 = legs 0+2 lifted, 2 = legs 1+3 lifted
    public Glyph Above = Glyph.None;
    public int ThinkingDots;        // 0..3
    public double Orbit = double.NaN; // dizzy stars angle, NaN = none
    public int Badge;               // number of busy sessions (shown when >= 2)
}

public sealed class Particle
{
    public PKind Kind;
    public double X, Y, Vx, Vy, Life, MaxLife;
    public uint Color;              // used by confetti
}

/// <summary>Pixel art. '#' = ink, 'w' = white highlight, '.' = nothing.</summary>
public static class Art
{
    // Eyes are 4 wide x 5 tall, anchored one pixel left of the original 2-wide eye column (right eye is mirrored).
    public static readonly Dictionary<EyeShape, string[]> Eyes = new()
    {
        [EyeShape.Normal] = new[] { "....", ".##.", ".##.", ".##.", ".##." },
        [EyeShape.Closed] = new[] { "....", "....", "....", "####", "...." },
        [EyeShape.Happy] = new[] { "....", "....", ".##.", "#..#", "...." },
        [EyeShape.Sad] = new[] { "...#", "..#.", "....", ".##.", ".##." },
        [EyeShape.Angry] = new[] { "#...", ".#..", "..#.", ".##.", ".##." },
        [EyeShape.Half] = new[] { "....", "....", "####", ".##.", ".##." },
        [EyeShape.Surprised] = new[] { ".##.", "#w##", "####", "####", ".##." },
        [EyeShape.Cross] = new[] { "#..#", ".##.", ".##.", "#..#", "...." },
        [EyeShape.Squint] = new[] { "....", "....", "####", ".##.", "...." },
        [EyeShape.Oops] = new[] { "#...", ".#..", "..#.", ".#..", "#..." },
        // Heart is 6 wide (anchored one more pixel to the left).
        [EyeShape.Heart] = new[] { "##..##", "######", "######", ".####.", "..##.." },
    };

    public static readonly Dictionary<MouthShape, string[]> Mouths = new()
    {
        [MouthShape.Smile] = new[] { "#..#", ".##." },
        [MouthShape.Open] = new[] { ".##.", ".##." },
        [MouthShape.Frown] = new[] { ".##.", "#..#" },
        [MouthShape.Yawn] = new[] { ".##.", "#..#", "#..#", ".##." },
        [MouthShape.Wavy] = new[] { ".#.#", "#.#." },
    };

    public static readonly string[] Bang = { "##", "##", "##", "##", "..", "##" };
    public static readonly string[] Question = { ".##.", "#..#", "..#.", ".#..", "....", ".#.." };

    public static readonly string[] Heart = { "##.##", "#####", ".###.", "..#.." };
    public static readonly string[] Zed = { "####", "..#.", ".#..", "####" };
    public static readonly string[] Sparkle = { ".#.", "###", ".#." };
    public static readonly string[] DropSmall = { "#", "#" };
    public static readonly string[] Note = { "..##", "..#.", "..#.", "###.", "##.." };
    public static readonly string[] Bit = { "##" };
}
