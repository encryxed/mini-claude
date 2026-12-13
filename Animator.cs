using System;
using System.Collections.Generic;

namespace MiniClaude;

public sealed class AnimContext
{
    public bool Walking;
    public bool Running;
    public int WalkDir;
    public double LandedAgo = 99;
    public bool HasLook;
    public int LookDx, LookDy;
    public int Badge;
}

/// <summary>Turns a mood + time into a Pose, and owns the particle effects.</summary>
public sealed class Animator
{
    private enum Trick { None, Hop, Dance, Stretch, Yawn, LookAround, Sneeze, Wiggle, Bounce }

    private static readonly uint[] ConfettiColors = { 0xFFD77757, 0xFFFFC857, 0xFF7BC47F, 0xFF9AD0FF, 0xFFFF7AA8, 0xFFF0EEE6 };

    private readonly Random _rng = new();
    private readonly List<Particle> _parts;
    private Mood? _mood;
    private double _moodStart, _nextSpawn, _nextBlink = 2.0, _blinkUntil = -1, _lookUntil;
    private int _lookDx;
    private int _tearSide;
    private Trick _trick;
    private double _trickStart, _trickLen, _nextTrick = 6;

    public Animator(List<Particle> particles) => _parts = particles;

    /// <summary>True while an idle trick is playing (the window shouldn't start a walk mid-trick).</summary>
    public bool DoingTrick => _trick != Trick.None;

    private static bool Every(double t, double period) => ((long)Math.Floor(t / period) & 1) == 0;
    private static double Hop(double m, double period, double height) => -Math.Abs(Math.Sin(m / period * Math.PI)) * height;

    public Pose Update(Mood mood, double t, double dt, AnimContext c)
    {
        if (_mood != mood) { _mood = mood; _moodStart = t; _nextSpawn = t; Enter(mood); }
        if (mood != Mood.Idle || c.Walking) _trick = Trick.None;
        double m = t - _moodStart;
        const int ox = PetView.OX, oy = PetView.OY;
        var p = new Pose();

        switch (mood)
        {
            case Mood.Idle:
                if (c.Walking) Walk(p, t, c);
                else IdleTricks(p, t, c);
                break;

            case Mood.Bored:
                p.Eyes = EyeShape.Half;
                p.BodyDy = 2;                                   // sitting down
                p.LiftLegs = Every(t, 0.6) ? 1 : 2;             // kicking legs
                p.EyeDx = Every(t, 3.1) ? -1 : 1;
                p.Mouth = (t % 6) < 0.8 ? MouthShape.Wavy : MouthShape.None; // sigh
                if (t >= _nextSpawn) { Spawn(PKind.Smoke, ox + 17, oy + 9, 6, -3, 0.9); _nextSpawn = t + 6; }
                break;

            case Mood.Sleepy:
                p.Eyes = EyeShape.Closed;
                p.BodyDy = Every(t, 1.6) ? 1 : 2;
                p.Mouth = (t % 9) < 1.2 ? MouthShape.Open : MouthShape.None; // little snore
                if (t >= _nextSpawn) { Spawn(PKind.Zed, ox + 29, oy - 3, 5, -7, 2.4); _nextSpawn = t + 1.3; }
                break;

            case Mood.Thinking:
                p.EyeDy = -1;
                p.ThinkingDots = 1 + (int)(t * 2.5) % 3;
                p.ArmR = -2;
                if (c.Walking)
                {   // pacing back and forth while thinking
                    p.LiftLegs = Every(t, 0.22) ? 1 : 2;
                    p.EyeDx = c.WalkDir;
                }
                else
                {
                    p.EyeDx = Every(t, 1.3) ? -1 : 1;
                    p.BodyDy = Every(t, 0.9) ? 0 : 1;
                    p.BodyDx = (t % 4) < 2 ? 0 : (Every(t, 0.5) ? 1 : 0); // slight sway
                }
                break;

            case Mood.Working:
                p.Eyes = EyeShape.Squint;
                p.LiftLegs = Every(t, 0.11) ? 1 : 2;
                p.ArmL = Every(t, 0.09) ? -1 : 0;
                p.ArmR = Every(t, 0.09) ? 0 : -1;
                p.BodyDy = Every(t, 0.35) ? 0 : 1;
                if ((t % 7) < 0.6) p.EyeDx = Every(t, 0.15) ? -1 : 1;   // quick glance around
                if (m > 30 && t >= _nextSpawn) { Spawn(PKind.Drop, ox + 31, oy + 1, 3, 3, 0.9); _nextSpawn = t + 5; } // long task: sweaty
                break;

            case Mood.Alert:
                p.Eyes = EyeShape.Surprised;
                p.Above = Every(t, 0.25) ? Glyph.Bang : Glyph.None;
                p.BodyDy = Hop(m, 0.35, 3);
                p.BodyDx = Every(t, 0.35) ? -1 : 1;
                p.ArmL = Every(t, 0.15) ? -5 : -2;
                p.ArmR = Every(t, 0.15) ? -2 : -5;
                break;

            case Mood.Question:
                p.EyeDy = -1;
                p.EyeDx = Every(t, 1.2) ? -1 : 1;
                p.Above = Glyph.Question;
                p.BodyDy = Hop(m, 0.5, 2);
                p.ArmR = Every(t, 0.3) ? -4 : -5;
                break;

            case Mood.Happy:
                p.Eyes = EyeShape.Happy;
                p.Mouth = MouthShape.Smile;
                p.ArmL = p.ArmR = Every(t, 0.2) ? -5 : -4;
                p.BodyDy = m < 1.0 ? Hop(m, 0.5, 7) : (Every(t, 0.4) ? 0 : -1);   // double jump, then bounce
                p.BodyDx = m < 1.0 ? 0 : (Every(t, 0.4) ? -1 : 1);                 // happy wiggle
                if (t >= _nextSpawn) { Spawn(PKind.Sparkle, ox + 2 + _rng.Next(30), oy - 4 - _rng.Next(6), 0, -6, 0.7); _nextSpawn = t + 0.45; }
                break;

            case Mood.Excited:
                p.Eyes = EyeShape.Happy;
                p.Mouth = MouthShape.Open;
                p.BodyDy = Hop(m, 0.28, 3);
                p.ArmL = Every(t, 0.14) ? -5 : -2;
                p.ArmR = Every(t, 0.14) ? -2 : -5;
                p.LiftLegs = Every(t, 0.14) ? 1 : 2;
                if (t >= _nextSpawn) { Spawn(PKind.Sparkle, ox + 4 + _rng.Next(26), oy - 3, _rng.Next(-4, 5), -9, 0.6); _nextSpawn = t + 0.35; }
                break;

            case Mood.Angry:
                p.Eyes = EyeShape.Angry;
                p.Mouth = MouthShape.Frown;
                p.BodyDx = Every(t, 0.06) ? -1 : 1;             // shaking with rage
                p.ArmL = p.ArmR = Every(t, 0.2) ? -3 : -1;       // fists up
                p.LiftLegs = Every(t, 0.18) ? 1 : 0;             // stomping
                if (t >= _nextSpawn)
                {
                    Spawn(PKind.Smoke, ox + 3, oy - 2, -4, -9, 0.8);
                    Spawn(PKind.Smoke, ox + 29, oy - 2, 4, -9, 0.8);
                    _nextSpawn = t + 0.35;
                }
                break;

            case Mood.Sad:
                p.Eyes = EyeShape.Sad;
                p.Mouth = MouthShape.Frown;
                p.ArmL = p.ArmR = 1;
                p.BodyDy = 1;
                p.EyeDy = 1;
                if (t >= _nextSpawn)
                {
                    _tearSide ^= 1;
                    Spawn(PKind.Drop, ox + (_tearSide == 0 ? 8 : 25), oy + 9, 0, 6, 1.1);
                    _nextSpawn = t + 0.7;
                }
                break;

            case Mood.Oops:
                p.Eyes = EyeShape.Oops;
                p.Mouth = MouthShape.Open;
                p.BodyDy = m < 0.2 ? 1 : 0;
                p.BodyDx = m < 0.5 ? (Every(t, 0.05) ? -1 : 1) : 0;
                break;

            case Mood.Love:
                p.Eyes = EyeShape.Heart;
                p.Mouth = MouthShape.Smile;
                p.ArmL = p.ArmR = -2;
                p.BodyDy = Every(t, 0.25) ? 0 : -1;
                p.BodyDx = Every(t, 0.5) ? -1 : 1;
                if (t >= _nextSpawn) { Spawn(PKind.Heart, ox + 6 + _rng.Next(20), oy - 5, _rng.Next(-3, 4), -11, 1.4); _nextSpawn = t + 0.3; }
                break;

            case Mood.Dizzy:
                p.Eyes = EyeShape.Cross;
                p.Mouth = MouthShape.Wavy;
                p.Orbit = t;
                p.BodyDx = (int)Math.Round(Math.Sin(t * 6) * 1.4);   // wobbling
                p.EyeDx = Every(t, 0.3) ? -1 : 0;
                break;

            case Mood.Dragged:
                p.Eyes = EyeShape.Surprised;
                p.Mouth = MouthShape.Open;
                p.ArmL = Every(t, 0.12) ? -5 : -1;
                p.ArmR = Every(t, 0.12) ? -1 : -5;
                p.LiftLegs = Every(t, 0.1) ? 1 : 2;
                p.BodyDx = Every(t, 0.24) ? -1 : 1;
                break;

            case Mood.Falling:
                p.Eyes = EyeShape.Surprised;
                p.Mouth = MouthShape.Yawn;   // screaming
                p.ArmL = p.ArmR = Every(t, 0.1) ? -6 : -5;
                p.LiftLegs = Every(t, 0.08) ? 1 : 2;
                break;

            case Mood.Wave:
                p.Eyes = EyeShape.Happy;
                p.Mouth = MouthShape.Smile;
                p.ArmR = Every(t, 0.18) ? -6 : -3;
                p.BodyDx = Every(t, 0.36) ? 0 : 1;
                break;
        }

        // Blinking for the calm eye shapes.
        if (t >= _nextBlink)
        {
            _blinkUntil = t + 0.12;
            _nextBlink = _rng.NextDouble() < 0.2 ? t + 0.3 : t + 2.5 + _rng.NextDouble() * 3.5; // sometimes a double blink
        }
        if (t < _blinkUntil && p.Eyes is EyeShape.Normal or EyeShape.Squint or EyeShape.Sad or EyeShape.Half) p.Eyes = EyeShape.Closed;

        // Landing squash.
        if (c.LandedAgo < 0.15) p.BodyDy = 2;
        else if (c.LandedAgo < 0.3) p.BodyDy = -1;   // little rebound

        p.Badge = c.Badge;
        Step(dt);
        return p;
    }

    private void Walk(Pose p, double t, AnimContext c)
    {
        double legPeriod = c.Running ? 0.07 : 0.14;
        p.LiftLegs = Every(t, legPeriod) ? 1 : 2;
        p.BodyDy = c.Running ? (Every(t, legPeriod) ? 0 : -1) : 0;
        p.EyeDx = c.WalkDir;
        p.ArmL = Every(t, legPeriod * 2) ? -1 : 0;     // arms swing while walking
        p.ArmR = Every(t, legPeriod * 2) ? 0 : -1;
        if (c.Running) { p.Mouth = MouthShape.Open; p.Eyes = EyeShape.Happy; }
    }

    private void IdleTricks(Pose p, double t, AnimContext c)
    {
        const int ox = PetView.OX, oy = PetView.OY;

        if (_trick == Trick.None && t >= _nextTrick)
        {
            _trick = (Trick)(1 + _rng.Next(8));
            _trickStart = t;
            _trickLen = _trick switch
            {
                Trick.Hop => 1.0,
                Trick.Dance => 3.2,
                Trick.Stretch => 2.0,
                Trick.Yawn => 1.8,
                Trick.LookAround => 2.4,
                Trick.Sneeze => 1.4,
                Trick.Wiggle => 1.0,
                _ => 1.6,
            };
        }
        double a = t - _trickStart;
        if (_trick != Trick.None && a > _trickLen) { _trick = Trick.None; _nextTrick = t + 4 + _rng.NextDouble() * 8; }

        switch (_trick)
        {
            case Trick.None:
                p.BodyDy = Every(t, 0.9) ? 0 : 1;   // breathing
                if (c.HasLook) { p.EyeDx = c.LookDx; p.EyeDy = c.LookDy; }
                else
                {
                    if (t > _lookUntil) { _lookDx = _rng.Next(5) switch { 0 => -1, 1 => 1, _ => 0 }; _lookUntil = t + 1.5 + _rng.NextDouble() * 3; }
                    p.EyeDx = _lookDx;
                }
                break;

            case Trick.Hop:
                p.BodyDy = Hop(a, 0.5, 5);
                p.Eyes = a > 0.05 && a < 0.95 ? EyeShape.Happy : EyeShape.Normal;
                p.ArmL = p.ArmR = a < 0.9 ? -3 : 0;
                break;

            case Trick.Dance:
                p.Eyes = EyeShape.Happy;
                p.Mouth = MouthShape.Smile;
                p.BodyDy = Every(t, 0.2) ? 0 : -1;
                p.BodyDx = Every(t, 0.4) ? -1 : 1;
                p.ArmL = Every(t, 0.2) ? -5 : 0;
                p.ArmR = Every(t, 0.2) ? 0 : -5;
                p.LiftLegs = Every(t, 0.2) ? 1 : 2;
                if (t >= _nextSpawn) { Spawn(PKind.Note, ox + (_rng.Next(2) == 0 ? 0 : 30), oy - 2, _rng.Next(-4, 5), -8, 1.3); _nextSpawn = t + 0.55; }
                break;

            case Trick.Stretch:
                int up = (int)Math.Min(6, a * 9);
                if (a > _trickLen - 0.5) up = (int)Math.Max(0, (_trickLen - a) * 12);
                p.ArmL = p.ArmR = -up;
                p.Eyes = EyeShape.Closed;
                p.Mouth = up >= 6 ? MouthShape.Open : MouthShape.None;
                p.BodyDy = up >= 4 ? -1 : 0;
                break;

            case Trick.Yawn:
                p.Eyes = EyeShape.Closed;
                p.Mouth = a < 1.3 ? MouthShape.Yawn : MouthShape.None;
                p.BodyDy = a < 1.3 ? -1 : 0;
                p.ArmL = a < 1.3 ? -2 : 0;
                break;

            case Trick.LookAround:
                int phase = (int)(a / 0.4) % 4;
                p.EyeDx = phase switch { 0 => -1, 1 => 0, 2 => 1, _ => 0 };
                p.EyeDy = phase == 3 ? -1 : 0;
                if (phase == 3) p.Above = Glyph.Question;
                break;

            case Trick.Sneeze:
                if (a < 0.7) { p.Eyes = EyeShape.Squint; p.Mouth = MouthShape.Open; p.BodyDy = -1; p.ArmL = p.ArmR = -1; }
                else if (a < 0.9)
                {
                    p.Eyes = EyeShape.Closed; p.BodyDy = 2; p.BodyDx = 1;
                    if (t >= _nextSpawn) { for (int i = 0; i < 4; i++) Spawn(PKind.Drop, ox + 18, oy + 11, 10 + _rng.Next(10), _rng.Next(-6, 3), 0.6); _nextSpawn = t + 5; }
                }
                else { p.Eyes = EyeShape.Happy; p.Mouth = MouthShape.Smile; }
                break;

            case Trick.Wiggle:
                p.BodyDx = Every(t, 0.08) ? -1 : 1;
                p.ArmL = Every(t, 0.08) ? -1 : 0;
                p.ArmR = Every(t, 0.08) ? 0 : -1;
                break;

            case Trick.Bounce:
                p.BodyDy = Hop(a, 0.3, 2);
                p.LiftLegs = Every(t, 0.15) ? 1 : 2;
                break;
        }
    }

    private void Enter(Mood mood)
    {
        const int ox = PetView.OX, oy = PetView.OY;
        switch (mood)
        {
            case Mood.Happy:
                for (int i = 0; i < 10; i++)
                {
                    double a = i * Math.PI * 2 / 10, s = 16 + _rng.NextDouble() * 10;
                    Spawn(PKind.Sparkle, ox + 16, oy + 2, Math.Cos(a) * s, Math.Sin(a) * s - 6, 0.8);
                }
                Confetti(18);
                break;
            case Mood.Excited:
                Confetti(8);
                break;
            case Mood.Love:
                for (int i = 0; i < 3; i++) Spawn(PKind.Heart, ox + 6 + i * 9, oy - 3, _rng.Next(-3, 4), -12, 1.3);
                break;
            case Mood.Oops:
                Spawn(PKind.Drop, ox + 31, oy + 1, 3, 4, 1.0);
                Spawn(PKind.Drop, ox + 1, oy + 2, -3, 4, 1.0);
                break;
            case Mood.Sad:
                Spawn(PKind.Smoke, ox + 15, oy - 2, 0, -5, 1.2);
                break;
            case Mood.Angry:
                for (int i = 0; i < 3; i++) Spawn(PKind.Smoke, ox + 8 + i * 9, oy - 2, _rng.Next(-5, 6), -10, 0.9);
                break;
        }
    }

    private void Confetti(int count)
    {
        for (int i = 0; i < count; i++)
        {
            var q = Spawn(PKind.Confetti, PetView.OX + 6 + _rng.Next(22), PetView.OY - 2, _rng.Next(-22, 23), -14 - _rng.Next(16), 1.4);
            q.Color = ConfettiColors[_rng.Next(ConfettiColors.Length)];
        }
    }

    public Particle Spawn(PKind kind, double x, double y, double vx, double vy, double life)
    {
        if (_parts.Count > 80) _parts.RemoveAt(0);
        var q = new Particle { Kind = kind, X = x, Y = y, Vx = vx, Vy = vy, Life = life, MaxLife = life };
        _parts.Add(q);
        return q;
    }

    public void Burst(PKind kind, int count)
    {
        for (int i = 0; i < count; i++)
        {
            double a = i * Math.PI * 2 / count;
            Spawn(kind, PetView.OX + 16, PetView.OY - 2, Math.Cos(a) * 18, Math.Sin(a) * 10 - 8, 0.7);
        }
    }

    private void Step(double dt)
    {
        for (int i = _parts.Count - 1; i >= 0; i--)
        {
            var q = _parts[i];
            q.X += q.Vx * dt;
            q.Y += q.Vy * dt;
            if (q.Kind is PKind.Drop or PKind.Confetti) q.Vy += 30 * dt;
            if (q.Kind == PKind.Zed) q.Vx = 5 + Math.Sin(q.Life * 4) * 4;
            if (q.Kind == PKind.Note) q.Vx = Math.Sin(q.Life * 6) * 6;
            q.Life -= dt;
            if (q.Life <= 0) _parts.RemoveAt(i);
        }
    }
}
