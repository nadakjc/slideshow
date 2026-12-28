using System.Runtime.InteropServices;

namespace SlideShow;

sealed record MonitorInfo(string Device, int Left, int Top, int Width, int Height, bool Primary)
{
    public string Label { get; init; } = "";
    public bool Contains(int x, int y) => x >= Left && y >= Top && x < Left + Width && y < Top + Height;
}

static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    delegate bool MonitorProc(nint monitor, nint dc, nint rect, nint data);

    [DllImport("user32")] static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc proc, nint data);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(nint monitor, ref MonitorInfoEx info);
    [DllImport("user32")] public static extern bool GetCursorPos(out Point p);
    [DllImport("user32")] public static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] public static extern bool EnableWindow(nint hwnd, bool enable);
    [DllImport("user32")] public static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern nint CreateWindowEx(int ex, string cls, string? name, int style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32", EntryPoint = "LoadCursorW")] static extern nint LoadCursor(nint instance, nint id);
    [DllImport("user32", EntryPoint = "SetCursor")] static extern nint SetCursorHandle(nint cursor);
    [DllImport("kernel32")] static extern uint SetThreadExecutionState(uint flags);

    public const uint NoZOrder = 0x4, NoActivate = 0x10, NoSize = 0x1, FrameChanged = 0x20;

    public static List<MonitorInfo> Monitors()
    {
        var list = new List<MonitorInfo>();
        EnumDisplayMonitors(0, 0, (m, _, _, _) =>
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfo(m, ref info))
            {
                var r = info.Monitor;
                list.Add(new MonitorInfo(info.Device, r.L, r.T, r.R - r.L, r.B - r.T, (info.Flags & 1) != 0));
            }
            return true;
        }, 0);
        return list.OrderByDescending(m => m.Primary).ThenBy(m => m.Left)
            .Select((m, i) => m with { Label = $"모니터 {i + 1} ({m.Width}×{m.Height}{(m.Primary ? ", 주 모니터" : "")})" })
            .ToList();
    }

    public static void ShowArrow(bool visible) => SetCursorHandle(visible ? LoadCursor(0, 32512) : 0);

    /// <summary>Clicks on the window must not take keyboard focus away from the show.</summary>
    public static void MakeNonActivating(nint hwnd) =>
        SetWindowLongPtr(hwnd, -20, GetWindowLongPtr(hwnd, -20) | 0x08000000 | 0x00000080);

    public static void KeepDisplayOn(bool on) => SetThreadExecutionState(on ? 0x80000003 : 0x80000000);
}
