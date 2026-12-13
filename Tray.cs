using System;
using System.Diagnostics;
using Microsoft.Win32;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace MiniClaude;

/// <summary>Tray icon + the one menu used both by the tray and by right-clicking the pet.</summary>
public sealed class Tray : IDisposable
{
    private readonly WF.NotifyIcon _icon;
    private readonly WF.ContextMenuStrip _menu;
    private readonly MainWindow _w;

    public Tray(MainWindow w)
    {
        _w = w;
        WF.ToolStripManager.Renderer = new DarkRenderer();
        _menu = new WF.ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
        _menu.Items.Add("…");                       // placeholder; rebuilt every time it opens
        _menu.Opening += (_, e) => { Rebuild(); e.Cancel = false; };

        _icon = new WF.NotifyIcon
        {
            Icon = MakeIcon(),
            Text = "Mini Claude",
            Visible = true,
            ContextMenuStrip = _menu,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == WF.MouseButtons.Left) _w.ToggleVisible(); };
    }

    public bool MenuOpen => _menu.Visible;

    public void SetText(string text) => _icon.Text = text.Length > 120 ? text[..120] : text;

    public void ShowMenuAtCursor() => _menu.Show(WF.Cursor.Position);

    private void Rebuild()
    {
        var s = _w.S;
        _menu.Items.Clear();

        var head = new WF.ToolStripMenuItem("Mini Claude  ·  " + _w.StatusLine()) { Enabled = false };
        _menu.Items.Add(head);
        _menu.Items.Add(new WF.ToolStripSeparator());

        var perm = new WF.ToolStripMenuItem("When Claude asks permission");
        perm.DropDownItems.Add(Radio("Ask me on the pet", s.Mode == PermissionMode.Ask, () => _w.SetMode(PermissionMode.Ask)));
        perm.DropDownItems.Add(Radio("Auto-accept MCP tools, ask for the rest", s.Mode == PermissionMode.AutoMcp, () => _w.SetMode(PermissionMode.AutoMcp)));
        perm.DropDownItems.Add(Radio("Auto-accept EVERYTHING", s.Mode == PermissionMode.AutoAll, () => _w.SetMode(PermissionMode.AutoAll)));
        perm.DropDownItems.Add(Radio("Off (answer in Claude only)", s.Mode == PermissionMode.Off, () => _w.SetMode(PermissionMode.Off)));
        _menu.Items.Add(perm);

        var hand = new WF.ToolStripMenuItem("If I don't answer, hand back to Claude after");
        foreach (var (label, secs) in new[] { ("15 seconds", 15), ("30 seconds", 30), ("45 seconds", 45), ("1 minute", 60), ("2 minutes", 120), ("Never (wait for me)", 0) })
            hand.DropDownItems.Add(Radio(label, s.HandoffSeconds == secs, () => { s.HandoffSeconds = secs; s.Save(); }));
        _menu.Items.Add(hand);

        var size = new WF.ToolStripMenuItem("Size");
        foreach (var (label, sc) in new[] { ("Small", 2), ("Medium", 3), ("Large", 4), ("Huge", 6) })
            size.DropDownItems.Add(Radio(label, s.Scale == sc, () => _w.SetScale(sc)));
        _menu.Items.Add(size);

        _menu.Items.Add(new WF.ToolStripSeparator());
        _menu.Items.Add(Check("Always on top", s.Topmost, v => _w.SetTopmost(v)));
        _menu.Items.Add(Check("Sit on the taskbar (gravity)", s.Gravity, v => { s.Gravity = v; s.Save(); }));
        var walk = Check("Walk around", s.Walk, v => { s.Walk = v; s.Save(); });
        walk.Enabled = s.Gravity;
        _menu.Items.Add(walk);
        _menu.Items.Add(Check("Sounds", s.Sounds, v => { s.Sounds = v; s.Save(); }));
        _menu.Items.Add(Check("Start with Windows", Autostart.IsOn, v => Autostart.Set(v)));

        _menu.Items.Add(new WF.ToolStripSeparator());
        bool installed = HookInstaller.IsInstalled();
        if (installed)
        {
            _menu.Items.Add(new WF.ToolStripMenuItem("Claude Code hooks: connected ✓") { Enabled = false });
            _menu.Items.Add(Item("Disconnect from Claude Code (remove hooks)", () => _w.UninstallHooks()));
        }
        else
        {
            _menu.Items.Add(Item("Connect to Claude Code (install hooks)", () => _w.InstallHooks()));
        }
        _menu.Items.Add(Item("Open log folder", () => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Log.Dir}\"") { UseShellExecute = true })));

        _menu.Items.Add(new WF.ToolStripSeparator());
        _menu.Items.Add(Item(_w.IsVisible ? "Hide pet" : "Show pet", () => _w.ToggleVisible()));
        _menu.Items.Add(Item("Quit", () => _w.Quit()));
    }

    private static WF.ToolStripMenuItem Item(string text, Action a)
    {
        var i = new WF.ToolStripMenuItem(text);
        i.Click += (_, _) => Safe(a);
        return i;
    }

    private static WF.ToolStripMenuItem Radio(string text, bool on, Action a)
    {
        var i = Item(text, a);
        i.Checked = on;
        return i;
    }

    private static WF.ToolStripMenuItem Check(string text, bool on, Action<bool> a)
    {
        var i = new WF.ToolStripMenuItem(text) { Checked = on };
        i.Click += (_, _) => Safe(() => a(!on));
        return i;
    }

    private static void Safe(Action a)
    {
        try { a(); } catch (Exception ex) { Log.Write("menu action failed: " + ex); }
    }

    /// <summary>16x16-ish mascot drawn with plain rectangles (same block layout as the pet).</summary>
    private static SD.Icon MakeIcon()
    {
        using var bmp = new SD.Bitmap(32, 32);
        using (var g = SD.Graphics.FromImage(bmp))
        {
            g.Clear(SD.Color.Transparent);
            using var body = new SD.SolidBrush(SD.Color.FromArgb(0xD7, 0x77, 0x57));
            using var ink = new SD.SolidBrush(SD.Color.FromArgb(0x06, 0x01, 0x0B));
            g.FillRectangle(body, 3, 7, 26, 16);   // body
            g.FillRectangle(body, 0, 15, 3, 4);    // left arm
            g.FillRectangle(body, 29, 15, 3, 4);   // right arm
            foreach (int x in new[] { 3, 7, 23, 27 }) g.FillRectangle(body, x, 23, 2, 5); // legs
            g.FillRectangle(ink, 7, 11, 2, 4);     // eyes
            g.FillRectangle(ink, 23, 11, 2, 4);
        }
        return SD.Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }

    private sealed class DarkColors : WF.ProfessionalColorTable
    {
        private static readonly SD.Color Bg = SD.Color.FromArgb(38, 38, 36);
        private static readonly SD.Color Hover = SD.Color.FromArgb(62, 60, 56);
        private static readonly SD.Color Edge = SD.Color.FromArgb(74, 72, 68);
        private static readonly SD.Color Accent = SD.Color.FromArgb(215, 119, 87);
        public override SD.Color ToolStripDropDownBackground => Bg;
        public override SD.Color ImageMarginGradientBegin => Bg;
        public override SD.Color ImageMarginGradientMiddle => Bg;
        public override SD.Color ImageMarginGradientEnd => Bg;
        public override SD.Color MenuItemSelected => Hover;
        public override SD.Color MenuItemSelectedGradientBegin => Hover;
        public override SD.Color MenuItemSelectedGradientEnd => Hover;
        public override SD.Color MenuItemPressedGradientBegin => Hover;
        public override SD.Color MenuItemPressedGradientEnd => Hover;
        public override SD.Color MenuItemBorder => Hover;
        public override SD.Color MenuBorder => Edge;
        public override SD.Color SeparatorDark => Edge;
        public override SD.Color SeparatorLight => Bg;
        public override SD.Color CheckBackground => Accent;
        public override SD.Color CheckSelectedBackground => Accent;
        public override SD.Color CheckPressedBackground => Accent;
    }

    private sealed class DarkRenderer : WF.ToolStripProfessionalRenderer
    {
        public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(WF.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? SD.Color.FromArgb(236, 234, 228) : SD.Color.FromArgb(150, 146, 140);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(WF.ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = SD.Color.FromArgb(200, 196, 190);
            base.OnRenderArrow(e);
        }
    }
}

public static class Autostart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "MiniClaude";

    public static bool IsOn
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k?.GetValue(Name) is string v && v.Contains(Environment.ProcessPath ?? "\0", StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        if (on) k.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        else k.DeleteValue(Name, false);
    }
}
