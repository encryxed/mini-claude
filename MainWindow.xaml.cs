using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MiniClaude;

public partial class MainWindow : Window
{
    public Settings S { get; } = Settings.Load();
    private readonly Brain _brain;
    private readonly Animator _anim;
    private readonly HookServer _server = new();
    private Tray? _tray;
    private IntPtr _hwnd;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Random _rng = new();
    private double _lastT, _lastHalfSecond, _lastTopmost, _lastErrLog = -99;
    private bool _quitting;

    // physics (physical pixels)
    private double _x, _y, _vy;
    private bool _posInit, _dragging, _falling;
    private double _landedAt = -99;
    private double _walkLeft, _nextWalkAt = 8;
    private int _walkDir = 1;
    private bool _running;

    // interaction
    private Mood? _transient;
    private double _transientUntil;
    private int _lastDragX, _lastDragDir, _reversals;
    private double _shakeT0;

    private PendingPermission? _shownPerm;

    private static readonly MethodInfo? PopupReposition =
        typeof(Popup).GetMethod("Reposition", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null);

    public MainWindow()
    {
        InitializeComponent();
        _brain = new Brain(S, Dispatcher);
        _anim = new Animator(Pet.Particles);

        _brain.Changed += RefreshBubble;
        _brain.Sound += k => { if (S.Sounds) Sfx.Play(k); };
        _brain.WantShow += () => { if (!IsVisible && !_quitting) ShowPet(); };
        _brain.AutoAllowed += () => _anim.Burst(PKind.Sparkle, 8);

        Topmost = S.Topmost;
        Pet.Px = S.Scale;
        Bubble.CustomPopupPlacementCallback = PlaceBubble;

        Pet.MouseLeftButtonDown += OnPetDown;
        Pet.MouseRightButtonUp += (_, e) => { e.Handled = true; _tray?.ShowMenuAtCursor(); };
        Pet.MouseEnter += (_, _) => Pet.ToolTip = _brain.Summary();
        ToolTipService.SetInitialShowDelay(Pet, 600);

        AllowBtn.Click += (_, _) => Decide(Decision.Allow);
        AlwaysBtn.Click += (_, _) => Decide(Decision.AlwaysAllow);
        DenyBtn.Click += (_, _) => Decide(Decision.Deny);
        HandoffBtn.Click += (_, _) =>
        {
            var h = _shownPerm?.Hwnd ?? IntPtr.Zero;
            Decide(Decision.Handoff);
            Native.FocusWindow(h);
        };
        NoticeCard.MouseLeftButtonUp += (_, _) => ClickNotice();
        NoticeClose.Click += (_, _) => _brain.DismissNotice();

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        LocationChanged += (_, _) => { TrackShake(); RepositionBubble(); };
        SizeChanged += (_, _) => RepositionBubble();
        Closing += (_, e) => { if (!_quitting) { e.Cancel = true; Quit(); } };
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;

        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += OnTick;
    }

    // ------------------------------------------------------------------ startup

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        long ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
        ex = (ex | Native.WS_EX_TOOLWINDOW) & ~(long)Native.WS_EX_APPWINDOW;   // no Alt+Tab / taskbar entry
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
        Pet.Px = ComputePx(S.Scale, Dpi());
        PlaceInitial();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _tray = new Tray(this);
        _timer.Start();
        SetTransient(Mood.Wave, 2.2);
        if (S.Hidden) Hide();

        bool ok = await _server.StartAsync((ev, hwnd, ct) =>
            Dispatcher.InvokeAsync(() => _brain.Handle(ev, hwnd, ct)).Task.Unwrap());
        if (!ok)
        {
            _brain.ShowNotice(NoticeKind.Error, "Can't listen for Claude",
                $"Port {HookServer.Port} is busy (is another Mini Claude running?). Hooks won't reach me.", null, 120);
        }
        else if (!HookInstaller.IsInstalled())
        {
            _brain.ShowNotice(NoticeKind.Info, "Not connected to Claude Code yet",
                "Click here and I'll add my hooks to ~/.claude/settings.json (it gets backed up first).", null, 900, InstallHooks);
        }
        RefreshBubble();
    }

    private void PlaceInitial()
    {
        double dpi = Dpi();
        int w = (int)Math.Round(PetView.CanvasW * Pet.Px * dpi), h = (int)Math.Round(PetView.CanvasH * Pet.Px * dpi);
        if (S.PosX is int sx && S.PosY is int sy)
        {
            var saved = new Native.RECT { Left = sx, Top = sy, Right = sx + w, Bottom = sy + h };
            if (Native.IsOnAnyMonitor(saved)) { MoveTo(sx, sy); return; }
        }
        var work = Native.PrimaryWorkArea();
        MoveTo(work.Right - w - (int)(90 * dpi), S.Gravity ? work.Top + (work.Bottom - work.Top) / 3 : work.Bottom - h);
    }

    private void MoveTo(int x, int y)
    {
        _x = x; _y = y; _posInit = true;
        Native.SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (_hwnd == IntPtr.Zero || !Native.GetWindowRect(_hwnd, out var r)) return;
        if (!Native.IsOnAnyMonitor(r)) { S.PosX = S.PosY = null; PlaceInitial(); }
    });

    private double Dpi() => _hwnd != IntPtr.Zero ? Math.Max(1, Native.GetDpiForWindow(_hwnd)) / 96.0 : VisualTreeHelper.GetDpi(this).DpiScaleX;

    /// <summary>DIPs per art pixel, rounded so every art pixel is a whole number of screen pixels (crisp edges).</summary>
    private static double ComputePx(int scale, double dpi) => Math.Max(1, Math.Round(scale * dpi)) / dpi;

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Pet.Px = ComputePx(S.Scale, newDpi.DpiScaleX);
    }

    // ------------------------------------------------------------------ frame loop

    private void OnTick(object? sender, EventArgs e)
    {
        double t = _clock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(t - _lastT, 0, 0.1);
        _lastT = t;
        try
        {
            _brain.PauseExpiry = Bubble.IsOpen && Bubble.Child is UIElement el && el.IsMouseOver;
            _brain.Tick();
            if (t - _lastHalfSecond >= 0.5) { _lastHalfSecond = t; UpdateCountdown(); }
            if (!IsVisible) return;

            var mood = ResolveMood(t);
            Physics(dt, t, mood);
            Pet.Pose = _anim.Update(mood, t, dt, BuildContext(t, mood));
            Pet.InvalidateVisual();

            if (S.Topmost && t - _lastTopmost > 3 && !(_tray?.MenuOpen ?? false))
            {
                _lastTopmost = t;
                Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
        }
        catch (Exception ex)
        {
            if (t - _lastErrLog > 5) { _lastErrLog = t; Log.Write("tick failed: " + ex); }
        }
    }

    private Mood ResolveMood(double t)
    {
        if (_dragging) return _reversals >= 4 ? Mood.Dizzy : Mood.Dragged;
        if (_falling) return Mood.Falling;
        var b = _brain.CurrentMood();
        if (b is Mood.Alert or Mood.Question) return b;
        if (_transient is Mood tm && t < _transientUntil) return tm;
        // Hovering over a calm pet makes it perk up (and wakes it from bored/sleepy).
        if (Pet.IsMouseOver && b is Mood.Idle or Mood.Bored or Mood.Sleepy)
        {
            _brain.NoteInteraction();
            return Mood.Excited;
        }
        return b;
    }

    private void SetTransient(Mood m, double seconds)
    {
        _transient = m;
        _transientUntil = _clock.Elapsed.TotalSeconds + seconds;
    }

    private AnimContext BuildContext(double t, Mood mood)
    {
        var c = new AnimContext
        {
            Walking = _walkLeft > 0 && mood is Mood.Idle or Mood.Thinking,
            Running = _running && mood == Mood.Idle,
            WalkDir = _walkDir,
            LandedAgo = t - _landedAt,
            Badge = _brain.BusyCount,
        };
        if (Native.GetCursorPos(out var cur) && Native.GetWindowRect(_hwnd, out var r))
        {
            double dpi = Dpi();
            double cx = (r.Left + r.Right) / 2.0, cy = r.Bottom - r.Height * 0.35;
            double dx = cur.X - cx, dy = cur.Y - cy;
            if (Math.Abs(dx) < 450 * dpi && Math.Abs(dy) < 450 * dpi)
            {
                c.HasLook = true;
                c.LookDx = dx < -30 * dpi ? -1 : dx > 30 * dpi ? 1 : 0;
                c.LookDy = dy < -r.Height * 0.4 ? -1 : 0;
            }
        }
        return c;
    }

    // ------------------------------------------------------------------ physics

    private void Physics(double dt, double t, Mood mood)
    {
        if (_dragging || _hwnd == IntPtr.Zero) return;
        if (!Native.GetWindowRect(_hwnd, out var r) || r.Width <= 0 || r.Height <= 0) return;
        if (!_posInit || Math.Abs(r.Left - _x) > 1.5 || Math.Abs(r.Top - _y) > 1.5) { _x = r.Left; _y = r.Top; _posInit = true; }

        double dpi = Dpi();
        double nx = _x, ny = _y;
        if (S.Gravity)
        {
            var work = Native.WorkAreaNearest(r);
            double floor = work.Bottom - r.Height;    // feet are the bottom edge of the window
            if (ny < floor - 0.5)
            {
                _falling = true;
                _vy += 3200 * dpi * dt;
                ny += _vy * dt;
                if (ny >= floor)
                {
                    ny = floor;
                    if (_vy > 700 * dpi) _landedAt = t;
                    _vy = 0;
                    _falling = false;
                }
            }
            else { ny = floor; _vy = 0; _falling = false; }

            if (_falling) _walkLeft = 0; else Walk(dt, t, mood, ref nx, r.Width, work, dpi);
            nx = Math.Clamp(nx, work.Left, Math.Max(work.Left, work.Right - r.Width));
        }
        else { _falling = false; _vy = 0; _walkLeft = 0; }

        _x = nx; _y = ny;
        int ix = (int)Math.Round(nx), iy = (int)Math.Round(ny);
        if (ix != r.Left || iy != r.Top)
            Native.SetWindowPos(_hwnd, IntPtr.Zero, ix, iy, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    private void Walk(double dt, double t, Mood mood, ref double nx, int w, Native.RECT work, double dpi)
    {
        // Wanders when idle; paces slowly back and forth while Claude is thinking.
        bool thinking = mood == Mood.Thinking;
        bool allowed = S.Walk && (mood == Mood.Idle || thinking) && !_anim.DoingTrick && !Pet.IsMouseOver && !Bubble.IsOpen;
        if (!allowed) { _walkLeft = 0; _nextWalkAt = Math.Max(_nextWalkAt, t + 2.5); return; }
        if (_walkLeft <= 0)
        {
            if (t >= _nextWalkAt)
            {
                if (_rng.NextDouble() < (thinking ? 0.8 : 0.7))
                {
                    _walkDir = _rng.Next(2) == 0 ? -1 : 1;
                    _running = !thinking && _rng.NextDouble() < 0.25;
                    _walkLeft = (thinking ? 25 + _rng.NextDouble() * 45 : 50 + _rng.NextDouble() * 220) * dpi;
                }
                _nextWalkAt = t + (thinking ? 1.5 + _rng.NextDouble() * 2.5 : 4 + _rng.NextDouble() * 7);
            }
            return;
        }
        double speed = thinking ? 16 : _running ? 85 : 32;
        double step = speed * dpi * dt;
        if (_walkDir < 0 && nx - step < work.Left) _walkDir = 1;
        else if (_walkDir > 0 && nx + w + step > work.Right) _walkDir = -1;
        nx += _walkDir * step;
        _walkLeft -= step;
    }

    // ------------------------------------------------------------------ mouse

    private void OnPetDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        e.Handled = true;
        Native.GetCursorPos(out var start);
        _dragging = true;
        _walkLeft = 0; _vy = 0; _reversals = 0; _lastDragDir = 0; _lastDragX = start.X;
        _shakeT0 = _clock.Elapsed.TotalSeconds;
        _brain.NoteInteraction();
        try { DragMove(); } catch (InvalidOperationException) { /* button already released */ }
        _dragging = false;

        Native.GetCursorPos(out var end);
        bool click = Math.Abs(end.X - start.X) <= 4 && Math.Abs(end.Y - start.Y) <= 4;
        if (click)
        {
            SetTransient(Mood.Love, 2.4);
            if (S.Sounds) Sfx.Play(SoundKind.Boop);
        }
        else if (_reversals >= 4) SetTransient(Mood.Dizzy, 2.6);
        else _transient = null;

        if (Native.GetWindowRect(_hwnd, out var r)) { _x = r.Left; _y = r.Top; _posInit = true; }
        SavePos();
    }

    private void TrackShake()
    {
        if (!_dragging || !Native.GetCursorPos(out var c)) return;
        int dx = c.X - _lastDragX;
        if (Math.Abs(dx) < 14 * Dpi()) return;
        int dir = Math.Sign(dx);
        double now = _clock.Elapsed.TotalSeconds;
        if (_lastDragDir != 0 && dir != _lastDragDir)
        {
            if (now - _shakeT0 > 1.6) { _reversals = 0; _shakeT0 = now; }
            _reversals++;
        }
        _lastDragDir = dir;
        _lastDragX = c.X;
    }

    private void SavePos()
    {
        if (_hwnd != IntPtr.Zero && Native.GetWindowRect(_hwnd, out var r)) { S.PosX = r.Left; S.PosY = r.Top; }
        S.Save();
    }

    // ------------------------------------------------------------------ bubble

    private CustomPopupPlacement[] PlaceBubble(Size popupSize, Size targetSize, Point offset)
    {
        // Sizes may arrive in device pixels; derive the factor instead of guessing.
        double k = Pet.ActualWidth > 0 ? targetSize.Width / Pet.ActualWidth : 1;
        double headroom = (PetView.OY - 10) * Pet.Px * k;
        double x = (targetSize.Width - popupSize.Width) / 2;
        return new[]
        {
            new CustomPopupPlacement(new Point(x, headroom - popupSize.Height), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(x, targetSize.Height), PopupPrimaryAxis.Horizontal),
        };
    }

    private void RepositionBubble()
    {
        if (!Bubble.IsOpen) return;
        try
        {
            if (PopupReposition != null) { PopupReposition.Invoke(Bubble, null); return; }
        }
        catch { /* fall through to the offset nudge */ }
        double o = Bubble.HorizontalOffset;
        Bubble.HorizontalOffset = o + 0.01;
        Bubble.HorizontalOffset = o;
    }

    private void RefreshBubble()
    {
        var p = _brain.Pending.FirstOrDefault();
        _shownPerm = p;
        if (p != null)
        {
            PermCard.Visibility = Visibility.Visible;
            PermProject.Text = p.Project;
            PermTool.Text = p.ToolLabel;
            PermTitle.Text = "Claude " + p.Title;
            PermSub.Text = p.Subtitle;
            PermSub.Visibility = p.Subtitle.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            PermDetail.Text = p.Detail.Length > 0 ? p.Detail : "(no details)";
            PermCount.Text = _brain.Pending.Count > 1 ? $"1 of {_brain.Pending.Count}" : "";
            AlwaysBtn.Visibility = p.Suggestions != null ? Visibility.Visible : Visibility.Collapsed;
            AlwaysBtn.ToolTip = p.SuggestionText.Length > 0 ? p.SuggestionText : null;
            UpdateCountdown();
        }
        else PermCard.Visibility = Visibility.Collapsed;

        var n = _brain.Notice;
        if (n != null)
        {
            NoticeCard.Visibility = Visibility.Visible;
            NoticeTitle.Text = n.Title;
            NoticeBody.Text = n.Body;
            NoticeBody.Visibility = n.Body.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            NoticeDot.Fill = new SolidColorBrush(n.Kind switch
            {
                NoticeKind.Done => Color.FromRgb(0x7B, 0xC4, 0x7F),
                NoticeKind.Error => Color.FromRgb(0xE5, 0x73, 0x5F),
                NoticeKind.Attention => Color.FromRgb(0xFF, 0xC8, 0x57),
                _ => Color.FromRgb(0xD7, 0x77, 0x57),
            });
            NoticeHint.Text = n.OnClick != null ? "Click to do it" : n.Hwnd != IntPtr.Zero ? "Click to jump to that Claude" : "Click to dismiss";
        }
        else NoticeCard.Visibility = Visibility.Collapsed;

        CardDivider.Visibility = p != null && n != null ? Visibility.Visible : Visibility.Collapsed;
        bool open = IsVisible && !_quitting && (p != null || n != null);
        if (Bubble.IsOpen != open) Bubble.IsOpen = open;
        if (open) Dispatcher.BeginInvoke(RepositionBubble, DispatcherPriority.Loaded);
        _tray?.SetText("Mini Claude · " + StatusLine());
    }

    private void UpdateCountdown()
    {
        var p = _shownPerm;
        if (p == null) return;
        if (S.HandoffSeconds <= 0) { PermCountdown.Text = "Waiting for you"; return; }
        int left = Math.Max(0, (int)Math.Ceiling((p.Deadline - DateTime.Now).TotalSeconds));
        PermCountdown.Text = $"Claude asks you itself in {left}s";
    }

    private void Decide(Decision d)
    {
        _brain.NoteInteraction();
        if (_shownPerm is { } p) _brain.Resolve(p, d);
    }

    private void ClickNotice()
    {
        var n = _brain.Notice;
        if (n == null) return;
        _brain.DismissNotice();
        if (n.OnClick != null) n.OnClick();
        else if (n.Hwnd != IntPtr.Zero) Native.FocusWindow(n.Hwnd);
    }

    // ------------------------------------------------------------------ menu actions

    public string StatusLine()
    {
        int pending = _brain.Pending.Count, busy = _brain.BusyCount;
        if (pending > 0) return pending == 1 ? "1 request waiting" : $"{pending} requests waiting";
        if (busy > 0) return busy == 1 ? "Claude is working" : $"{busy} sessions working";
        return S.Mode switch
        {
            PermissionMode.AutoAll => "idle · auto-accepting everything",
            PermissionMode.AutoMcp => "idle · auto-accepting MCP",
            _ => "idle",
        };
    }

    public void SetMode(PermissionMode mode)
    {
        if (mode == PermissionMode.AutoAll && S.Mode != PermissionMode.AutoAll)
        {
            var answer = MessageBox.Show(this,
                "Auto-accept EVERYTHING?\n\nClaude will be allowed to run any command, edit any file and use any tool " +
                "without asking you. Deny rules in your Claude settings still apply, and questions/plan approvals still come to you.\n\nTurn it on?",
                "Mini Claude", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
        }
        S.Mode = mode;
        S.Save();
        // Apply the new mode to whatever is already waiting.
        foreach (var p in _brain.Pending.ToList())
        {
            if (mode == PermissionMode.Off) _brain.Resolve(p, Decision.Handoff);
            else if (mode == PermissionMode.AutoAll || (mode == PermissionMode.AutoMcp && p.Tool.StartsWith("mcp__", StringComparison.Ordinal)))
                _brain.Resolve(p, Decision.Allow);
        }
        RefreshBubble();
    }

    public void SetScale(int scale)
    {
        S.Scale = scale;
        S.Save();
        Pet.Px = ComputePx(scale, Dpi());
    }

    public void SetTopmost(bool on)
    {
        S.Topmost = on;
        S.Save();
        Topmost = on;
        if (!on) Native.SetWindowPos(_hwnd, Native.HWND_NOTOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    public void ToggleVisible()
    {
        if (IsVisible) { Bubble.IsOpen = false; Hide(); S.Hidden = true; S.Save(); }
        else ShowPet();
    }

    private void ShowPet()
    {
        Show();
        S.Hidden = false;
        S.Save();
        RefreshBubble();
    }

    public void InstallHooks()
    {
        try
        {
            HookInstaller.Install();
            _brain.ShowNotice(NoticeKind.Info, "Connected to Claude Code ✓",
                "New Claude sessions (CLI, desktop app, VS Code) will talk to me. Restart sessions that were already open.", null, 15);
        }
        catch (Exception ex)
        {
            Log.Write("install hooks failed: " + ex);
            _brain.ShowNotice(NoticeKind.Error, "Couldn't install hooks", ex.Message, null, 40);
        }
    }

    public void UninstallHooks()
    {
        try
        {
            var msg = HookInstaller.Uninstall();
            _brain.ShowNotice(NoticeKind.Info, "Disconnected from Claude Code", msg, null, 12);
        }
        catch (Exception ex)
        {
            Log.Write("uninstall hooks failed: " + ex);
            _brain.ShowNotice(NoticeKind.Error, "Couldn't remove hooks", ex.Message, null, 40);
        }
    }

    public async void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        try
        {
            SavePos();
            foreach (var p in _brain.Pending.ToList()) _brain.Resolve(p, Decision.Handoff); // let Claude ask itself
            _timer.Stop();
            Bubble.IsOpen = false;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            _tray?.Dispose();
            _tray = null;
            await _server.StopAsync();
        }
        catch (Exception ex) { Log.Write("quit: " + ex); }
        Application.Current.Shutdown();
    }
}
