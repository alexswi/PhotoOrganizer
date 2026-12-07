namespace PhotoOrganizer.Core.Display;

/// <summary>A monitor as Windows reports it: its device name and its bounds in physical pixels.</summary>
public sealed record MonitorArea(string DeviceName, int Left, int Top, int Width, int Height);

/// <summary>Which monitor the one window fills. Pure logic: the screen code lists the monitors and places the window.</summary>
public static class MonitorChoice
{
    /// <summary>
    /// The monitor named <paramref name="lastMonitor"/> if it is still there; otherwise the widest one.
    /// Widest means widest in shape: a 21:9 monitor wins over a 16:9 one with more pixels, such as a 4K monitor
    /// at 150% scaling. Equal shapes go to the one with more pixels across. Null when no monitor is listed.
    /// </summary>
    public static MonitorArea? Choose(IReadOnlyList<MonitorArea> monitors, string? lastMonitor) =>
        monitors.FirstOrDefault(m => lastMonitor != null && string.Equals(m.DeviceName, lastMonitor, StringComparison.OrdinalIgnoreCase))
        ?? monitors
            .Where(m => m.Width > 0 && m.Height > 0)
            .OrderByDescending(m => Math.Round((double)m.Width / m.Height, 2))
            .ThenByDescending(m => m.Width)
            .FirstOrDefault();
}
