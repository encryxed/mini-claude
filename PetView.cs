using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace MiniClaude;

/// <summary>Draws the mascot from the current Pose with crisp, aliased pixel blocks.</summary>
public sealed class PetView : FrameworkElement
{
    // Canvas in art pixels: 34x20 sprite + room for jumps/particles above and at the sides.
    public const int CanvasW = 46, CanvasH = 36, OX = 6, OY = 16;

    private double _px = 3;
    public double Px
    {
        get => _px;
        set { if (Math.Abs(_px - value) > 0.0001) { _px = value; InvalidateMeasure(); InvalidateVisual(); } }
    }

    public Pose Pose { get; set; } = new();
    public List<Particle> Particles { get; } = new();

    private static SolidColorBrush B(uint argb)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        b.Freeze();
        return b;
    }

    public static readonly SolidColorBrush BodyBrush = B(0xFFD77757); // sampled from the reference screenshot
    private static readonly SolidColorBrush Ink = B(0xFF06010B);
    private static readonly SolidColorBrush HeartInk = B(0xFF9B1B3A);
    private static readonly SolidColorBrush White = B(0xFFFFFFFF);
    private static readonly SolidColorBrush HitPad = B(0x01000000);   // alpha 1: invisible but grabbable
    private static readonly SolidColorBrush Yellow = B(0xFFFFC857);
    private static readonly SolidColorBrush Pink = B(0xFFFF7AA8);
    private static readonly SolidColorBrush ZedBrush = B(0xFFE8E2D8);
    private static readonly SolidColorBrush SparkBrush = B(0xFFFFE08A);
    private static readonly SolidColorBrush TearBrush = B(0xFF7EC8F0);
    private static readonly SolidColorBrush SmokeBrush = B(0xFF8A8580);
    private static readonly SolidColorBrush BadgeBg = B(0xFF262624);
    private static readonly SolidColorBrush DotBrush = B(0xFFF0EEE6);
    private static readonly Pen BadgePen = MakePen();

    private static readonly SolidColorBrush NoteBrush = B(0xFF9AD0FF);
    private static readonly Dictionary<uint, SolidColorBrush> ConfettiBrushes = new();

    private static SolidColorBrush ConfettiBrush(uint argb)
    {
        if (!ConfettiBrushes.TryGetValue(argb, out var b)) { b = B(argb); ConfettiBrushes[argb] = b; }
        return b;
    }

    private static Pen MakePen() { var p = new Pen(BodyBrush, 1); p.Freeze(); return p; }

    public PetView()
    {
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
        SnapsToDevicePixels = true;
    }

    protected override Size MeasureOverride(Size availableSize) => new(CanvasW * _px, CanvasH * _px);

    protected override void OnRender(DrawingContext dc)
    {
        var p = Pose;
        int dy = (int)Math.Round(p.BodyDy);
        int ox = OX + p.BodyDx, oy = OY + dy;

        // Invisible pad so the whole mascot (including gaps between legs) can be grabbed.
        int padTop = Math.Min(OY, oy) - 2;
        Rect(dc, HitPad, OX - 1, padTop, 36, CanvasH - padTop);

        // Legs: feet stay planted when squashing; legs travel with the body when jumping.
        int[] legX = { 4, 8, 24, 28 };
        for (int i = 0; i < 4; i++)
        {
            bool lifted = (p.LiftLegs == 1 && (i == 0 || i == 2)) || (p.LiftLegs == 2 && (i == 1 || i == 3));
            int top = oy + 16;
            int bottom = dy >= 0 ? OY + 20 : top + 4;
            if (lifted) bottom -= 1;
            Rect(dc, BodyBrush, ox + legX[i], top, 2, Math.Max(1, bottom - top));
        }

        // Body and arms (exact block layout of the reference mascot).
        Rect(dc, BodyBrush, ox + 4, oy, 26, 16);
        Rect(dc, BodyBrush, ox, oy + 8 + p.ArmL, 4, 4);
        Rect(dc, BodyBrush, ox + 30, oy + 8 + p.ArmR, 4, 4);

        // Eyes
        var eyeArt = Art.Eyes[p.Eyes];
        bool wide = eyeArt[0].Length == 6;
        var eyeInk = p.Eyes == EyeShape.Heart ? HeartInk : Ink;
        Pattern(dc, eyeInk, eyeArt, ox + (wide ? 6 : 7) + p.EyeDx, oy + 3 + p.EyeDy, false);
        Pattern(dc, eyeInk, eyeArt, ox + (wide ? 22 : 23) + p.EyeDx, oy + 3 + p.EyeDy, true);

        // Mouth
        if (p.Mouth != MouthShape.None) Pattern(dc, Ink, Art.Mouths[p.Mouth], ox + 15, oy + 10, false);

        // Above-head glyphs
        if (p.Above == Glyph.Bang) Pattern(dc, Yellow, Art.Bang, ox + 16, oy - 9, false);
        else if (p.Above == Glyph.Question) Pattern(dc, Yellow, Art.Question, ox + 15, oy - 9, false);

        for (int i = 0; i < Math.Min(3, p.ThinkingDots); i++) Rect(dc, DotBrush, ox + 11 + i * 5, oy - 5, 2, 2);

        if (!double.IsNaN(p.Orbit))
        {
            for (int k = 0; k < 3; k++)
            {
                double a = p.Orbit * 4 + k * Math.PI * 2 / 3;
                Pattern(dc, SparkBrush, Art.Sparkle, (int)Math.Round(ox + 16 + Math.Cos(a) * 13), (int)Math.Round(oy - 5 + Math.Sin(a) * 3), false);
            }
        }

        if (p.Badge >= 2) DrawBadge(dc, p.Badge, ox + 33, oy - 1);

        foreach (var part in Particles)
        {
            double alpha = Math.Clamp(part.Life / part.MaxLife * 1.6, 0, 1);
            dc.PushOpacity(alpha);
            var (art, brush) = part.Kind switch
            {
                PKind.Heart => (Art.Heart, Pink),
                PKind.Zed => (Art.Zed, ZedBrush),
                PKind.Sparkle => (Art.Sparkle, SparkBrush),
                PKind.Drop => (Art.DropSmall, TearBrush),
                PKind.Note => (Art.Note, NoteBrush),
                PKind.Confetti => (Art.Bit, ConfettiBrush(part.Color)),
                _ => (Art.Sparkle, SmokeBrush),
            };
            Pattern(dc, brush, art, (int)Math.Round(part.X), (int)Math.Round(part.Y), false);
            dc.Pop();
        }
    }

    private void DrawBadge(DrawingContext dc, int n, double cx, double cy)
    {
        var center = new Point(cx * _px, cy * _px);
        double r = 4 * _px;
        dc.DrawEllipse(BadgeBg, BadgePen, center, r, r);
        var ft = new FormattedText(n > 9 ? "9+" : n.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            4.8 * _px, White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(ft, new Point(center.X - ft.Width / 2, center.Y - ft.Height / 2));
    }

    private void Rect(DrawingContext dc, Brush b, double x, double y, double w, double h)
        => dc.DrawRectangle(b, null, new Rect(x * _px, y * _px, w * _px, h * _px));

    private void Pattern(DrawingContext dc, Brush ink, string[] rows, int x, int y, bool mirror)
    {
        for (int r = 0; r < rows.Length; r++)
        {
            var row = rows[r];
            int w = row.Length;
            for (int c = 0; c < w; c++)
            {
                char ch = mirror ? row[w - 1 - c] : row[c];
                if (ch == '#') Rect(dc, ink, x + c, y + r, 1, 1);
                else if (ch == 'w') Rect(dc, White, x + c, y + r, 1, 1);
            }
        }
    }
}
