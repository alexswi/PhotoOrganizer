using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PhotoOrganizer.App;

/// <summary>Places a borderless window over a whole monitor, in physical pixels.</summary>
static class Monitors
{
    /// <summary>
    /// Fills the widest monitor (the first time the app opens; remembering the last monitor comes later).
    /// Widest means widest in shape: a 21:9 monitor wins over a 16:9 one with more pixels, such as a 4K monitor
    /// at 150% scaling. Equal shapes go to the one with more pixels across.
    /// </summary>
    public static void FillWidest(Window window)
    {
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        var widest = All()
            .Where(r => r.Bottom > r.Top)
            .OrderByDescending(r => Math.Round((double)(r.Right - r.Left) / (r.Bottom - r.Top), 2))
            .ThenByDescending(r => r.Right - r.Left)
            .FirstOrDefault();
        if (widest.Right == widest.Left) return;
        SetWindowPos(hwnd, IntPtr.Zero, widest.Left, widest.Top, widest.Right - widest.Left, widest.Bottom - widest.Top, SwpNoZOrder);
    }

    static List<Rect32> All()
    {
        var list = new List<Rect32>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr _, ref Rect32 _, IntPtr _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info)) list.Add(info.Monitor);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    const uint SwpNoZOrder = 0x0004;

    [StructLayout(LayoutKind.Sequential)]
    struct Rect32 { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public Rect32 Monitor, Work; public uint Flags; }

    delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref Rect32 rect, IntPtr data);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
