namespace PhotoOrganizer.Core.Display;

/// <summary>How the review screen is laid out on the monitor the window is on.</summary>
public enum ReviewLayout
{
    /// <summary>A wide monitor: strip, whole Photo, and a permanent 100% loupe pane on the right. F6 zooms the loupe.</summary>
    LoupePane,
    /// <summary>A monitor that isn't wide: the strip and the whole Photo fill the screen. F6 switches the Photo between whole and 100%.</summary>
    NoLoupePane,
}

/// <summary>Which <see cref="ReviewLayout"/> a monitor gets. Pure logic: the screen code says which monitor the window is on.</summary>
public static class ReviewLayouts
{
    /// <summary>
    /// A monitor at least this many times as wide as it is tall gets the loupe pane. Halfway between the two monitors the
    /// review was designed for: 21:9 (about 2.4, loupe pane) and 16:9 (about 1.8, none). Beside a 16:9 Photo area, a
    /// loupe pane would leave both the whole Photo and the loupe too small to judge.
    /// </summary>
    public const double WideFrom = 2.0;

    /// <summary>The layout for <paramref name="monitor"/>, from its shape only (not its pixel count or display scaling).</summary>
    public static ReviewLayout For(MonitorArea monitor) =>
        monitor.Height > 0 && monitor.Width >= monitor.Height * WideFrom ? ReviewLayout.LoupePane : ReviewLayout.NoLoupePane;
}
