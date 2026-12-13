using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace MiniClaude;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; public int Width => Right - Left; public int Height => Bottom - Top; }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_APPWINDOW = 0x00040000;
    public const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public static readonly IntPtr HWND_NOTOPMOST = new(-2);
    public const uint MONITOR_DEFAULTTONULL = 0, MONITOR_DEFAULTTOPRIMARY = 1, MONITOR_DEFAULTTONEAREST = 2;
    public const int SW_RESTORE = 9;
    public const uint GW_OWNER = 4;

    [DllImport("user32.dll", SetLastError = true)] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromRect(ref RECT rc, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFO mi);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

    public static bool TryGetWorkArea(IntPtr hMon, out RECT work, out RECT monitor)
    {
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (hMon != IntPtr.Zero && GetMonitorInfo(hMon, ref mi)) { work = mi.rcWork; monitor = mi.rcMonitor; return true; }
        work = default; monitor = default; return false;
    }

    public static RECT WorkAreaNearest(RECT r)
    {
        var mon = MonitorFromRect(ref r, MONITOR_DEFAULTTONEAREST);
        return TryGetWorkArea(mon, out var w, out _) ? w : new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1040 };
    }

    public static RECT PrimaryWorkArea()
    {
        var mon = MonitorFromPoint(new POINT { X = 0, Y = 0 }, MONITOR_DEFAULTTOPRIMARY);
        return TryGetWorkArea(mon, out var w, out _) ? w : new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1040 };
    }

    public static bool IsOnAnyMonitor(RECT r)
    {
        var center = new POINT { X = (r.Left + r.Right) / 2, Y = (r.Top + r.Bottom) / 2 };
        return MonitorFromPoint(center, MONITOR_DEFAULTTONULL) != IntPtr.Zero;
    }

    /// <summary>Bring another app's window to the front. Works because we only call it right after the user clicked us.</summary>
    public static void FocusWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero || !IsWindow(hWnd)) return;
        if (IsIconic(hWnd)) ShowWindow(hWnd, SW_RESTORE);
        if (SetForegroundWindow(hWnd)) return;
        // Foreground lock workaround: a synthetic ALT press lets SetForegroundWindow succeed.
        const byte VK_MENU = 0x12; const uint KEYUP = 0x0002;
        keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
        keybd_event(VK_MENU, 0, KEYUP, UIntPtr.Zero);
        SetForegroundWindow(hWnd);
    }

    // ---- process / socket lookups (used to find which window a Claude session lives in) ----

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize, cntUsage, th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32W pe);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32W pe);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int af, int tableClass, uint reserved);

    public static Dictionary<int, (int Parent, string Name)> ProcessTable()
    {
        var map = new Dictionary<int, (int, string)>();
        IntPtr snap = CreateToolhelp32Snapshot(0x2 /*TH32CS_SNAPPROCESS*/, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return map;
        try
        {
            var pe = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            if (!Process32FirstW(snap, ref pe)) return map;
            do { map[(int)pe.th32ProcessID] = ((int)pe.th32ParentProcessID, pe.szExeFile ?? ""); }
            while (Process32NextW(snap, ref pe));
        }
        finally { CloseHandle(snap); }
        return map;
    }

    /// <summary>PID that owns the loopback TCP connection from clientPort to serverPort.</summary>
    public static int PidForLoopbackClient(int clientPort, int serverPort)
    {
        int size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2 /*AF_INET*/, 5 /*TCP_TABLE_OWNER_PID_ALL*/, 0);
        if (size <= 0) return 0;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                uint rc = GetExtendedTcpTable(buf, ref size, false, 2, 5, 0);
                if (rc == 122 /*ERROR_INSUFFICIENT_BUFFER*/) continue;
                if (rc != 0) return 0;
                int count = Marshal.ReadInt32(buf);
                const int rowSize = 24; // 6 DWORDs
                for (int i = 0; i < count; i++)
                {
                    IntPtr row = buf + 4 + i * rowSize;
                    int localPort = NetPort(Marshal.ReadInt32(row, 8));
                    int remotePort = NetPort(Marshal.ReadInt32(row, 16));
                    if (localPort == clientPort && remotePort == serverPort)
                        return Marshal.ReadInt32(row, 20);
                }
                return 0;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        return 0;
    }

    private static int NetPort(int raw) => ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF);

    public static Dictionary<int, IntPtr> VisibleTopWindowsByPid()
    {
        var map = new Dictionary<int, IntPtr>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            if (GetWindow(h, GW_OWNER) != IntPtr.Zero) return true;
            if (GetWindowTextLength(h) == 0) return true;
            long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            if ((ex & WS_EX_TOOLWINDOW) != 0) return true;
            GetWindowThreadProcessId(h, out uint pid);
            if (!map.ContainsKey((int)pid)) map[(int)pid] = h; // EnumWindows is z-ordered: first = frontmost
            return true;
        }, IntPtr.Zero);
        return map;
    }

    private static readonly HashSet<string> StopAt = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "svchost.exe", "services.exe", "wininit.exe", "winlogon.exe", "userinit.exe", "sihost.exe", "System", "smss.exe", "csrss.exe"
    };

    /// <summary>Walk up from the process that opened the hook connection to the first ancestor with a real window
    /// (Windows Terminal, the Claude desktop app, VS Code, ...).</summary>
    public static IntPtr FindOwnerWindow(int clientPort, int serverPort)
    {
        try
        {
            int pid = PidForLoopbackClient(clientPort, serverPort);
            if (pid <= 4) return IntPtr.Zero;
            var procs = ProcessTable();
            var wins = VisibleTopWindowsByPid();
            var seen = new HashSet<int>();
            int cur = pid;
            for (int i = 0; i < 16 && cur > 4 && seen.Add(cur); i++)
            {
                if (!procs.TryGetValue(cur, out var info)) break;
                if (StopAt.Contains(info.Name)) break;
                if (wins.TryGetValue(cur, out var h)) return h;
                cur = info.Parent;
            }
        }
        catch (Exception ex) { Log.Write("FindOwnerWindow: " + ex.Message); }
        return IntPtr.Zero;
    }
}
