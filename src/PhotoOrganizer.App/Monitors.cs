using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using PhotoOrganizer.Core.Display;

namespace PhotoOrganizer.App;

/// <summary>Places a borderless window over a whole monitor, in physical pixels.</summary>
static class Monitors
{
    /// <summary>
    /// Fills the monitor named <paramref name="lastMonitor"/> if it is still there, else the widest one
    /// (see <see cref="MonitorChoice"/>). Returns the device name of the monitor filled, or null if there is none.
    /// </summary>
    public static string? Fill(Window window, string? lastMonitor)
    {
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        if (MonitorChoice.Choose(All(), lastMonitor) is not { } monitor) return null;
        SetWindowPos(hwnd, IntPtr.Zero, monitor.Left, monitor.Top, monitor.Width, monitor.Height, SwpNoZOrder);
        return monitor.DeviceName;
    }

    /// <summary>The device name of the monitor the window is on now, or null if Windows cannot say.</summary>
    public static string? Current(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return null;
        var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
        return GetMonitorInfo(MonitorFromWindow(hwnd, MonitorDefaultToNearest), ref info) ? info.Device : null;
    }

    /// <summary>The monitor the window is on now, in physical pixels, or null if Windows cannot say.</summary>
    public static MonitorArea? Area(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return null;
        var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
        if (!GetMonitorInfo(MonitorFromWindow(hwnd, MonitorDefaultToNearest), ref info)) return null;
        var r = info.Monitor;
        return new MonitorArea(info.Device, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    static List<MonitorArea> All()
    {
        var list = new List<MonitorArea>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr _, ref Rect32 _, IntPtr _) =>
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                var r = info.Monitor;
                list.Add(new MonitorArea(info.Device, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    const uint SwpNoZOrder = 0x0004;
    const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct Rect32 { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfoEx
    {
        public int Size;
        public Rect32 Monitor, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref Rect32 rect, IntPtr data);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
