using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Teleprompter;

public sealed record Display(string Id, string Name, bool Primary, int X, int Y, int Width, int Height, double Scale, int Number = 0)
{
    public double LogicalWidth => Width / Scale;
    public double LogicalHeight => Height / Scale;
    public string Description => $"{Number} · {Name}{(Primary ? " · 主屏" : " · 副屏")}   {Width} × {Height}   {Scale:P0}";
}

internal static class Displays
{
    internal static List<Display> List()
    {
        var displays = new List<Display>();
        EnumDisplayMonitors(0, 0, (nint p, nint dc, ref RECT bounds, nint data) =>
        {
            var monitor = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(p, ref monitor)) return true;
            var device = new DISPLAY_DEVICE { Size = Marshal.SizeOf<DISPLAY_DEVICE>() };
            EnumDisplayDevices(monitor.Device, 0, ref device, 1);
            var dpi = GetDpiForMonitor(p, 0, out var x, out _) == 0 ? x : 96;
            var r = monitor.Monitor;
            var id = string.IsNullOrWhiteSpace(device.DeviceId) ? monitor.Device : device.DeviceId;
            var name = string.IsNullOrWhiteSpace(device.Description) ? monitor.Device.Replace("\\\\.\\DISPLAY", "显示器 ") : device.Description;
            displays.Add(new(id, name, (monitor.Flags & 1) != 0, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, dpi / 96d));
            return true;
        }, 0);
        return displays.OrderByDescending(d => d.Primary).ThenBy(d => d.X).ThenBy(d => d.Y)
            .Select((display, index) => display with { Number = index + 1 }).ToList();
    }

    internal static bool IsClone()
    {
        const uint readDatabase = 4;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (GetDisplayConfigBufferSizes(readDatabase, out var paths, out var modes) != 0 || paths == 0 || modes == 0) return false;
            // Native DISPLAYCONFIG_PATH_INFO and DISPLAYCONFIG_MODE_INFO layouts contain no pointers.
            var pathBuffer = Marshal.AllocHGlobal(checked((int)paths * 72));
            var modeBuffer = Marshal.AllocHGlobal(checked((int)modes * 64));
            try
            {
                var result = QueryDisplayConfig(readDatabase, ref paths, pathBuffer, ref modes, modeBuffer, out var topology);
                if (result != 122) return result == 0 && topology == 2;
            }
            finally { Marshal.FreeHGlobal(modeBuffer); Marshal.FreeHGlobal(pathBuffer); }
        }
        return false;
    }

    internal static void Place(Window window, Display display, bool topmost)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        SetWindowPos(handle, topmost ? new nint(-1) : new nint(0), display.X, display.Y, display.Width, display.Height, 0x0010);
    }

    internal static bool IsOn(Window window, Display display)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        var monitor = MonitorFromWindow(handle, 2);
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        return !GetMonitorInfo(monitor, ref info) || (info.Monitor.Left == display.X && info.Monitor.Top == display.Y);
    }

    internal static void NoActivate(Window window)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        var current = GetWindowLongPtr(handle, -20).ToInt64();
        SetWindowLongPtr(handle, -20, new nint(current | 0x08000000 | 0x00000080));
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct MONITORINFO
    {
        public int Size;
        public RECT Monitor, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct DISPLAY_DEVICE
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }
    private delegate bool MonitorCallback(nint monitor, nint dc, ref RECT rect, nint data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint rect, MonitorCallback callback, nint data);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MONITORINFO info);
    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string device, uint index, ref DISPLAY_DEVICE data, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint paths, nint pathBuffer, ref uint modes, nint modeBuffer, out uint topology);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
