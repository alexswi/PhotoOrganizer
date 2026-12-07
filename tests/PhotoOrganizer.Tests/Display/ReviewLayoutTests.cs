using PhotoOrganizer.Core.Display;

namespace PhotoOrganizer.Tests.Display;

/// <summary>
/// The review's layout follows the shape of the monitor the window is on: a wide one has room for the loupe pane beside
/// the whole Photo; on one that isn't wide, the strip and the whole Photo fill the screen.
/// </summary>
public class ReviewLayoutTests
{
    static MonitorArea Monitor(int width, int height) => new(@"\\.\DISPLAY1", 0, 0, width, height);

    [Theory]
    [InlineData(3440, 1440)]   // 21:9, the photographer's wide monitor
    [InlineData(2560, 1080)]   // 21:9 with fewer pixels
    [InlineData(5120, 1440)]   // 32:9
    public void A_wide_monitor_gets_the_loupe_pane(int width, int height)
    {
        Assert.Equal(ReviewLayout.LoupePane, ReviewLayouts.For(Monitor(width, height)));
    }

    [Theory]
    [InlineData(3840, 2160)]   // 16:9, the photographer's 4K monitor: more pixels than the wide one, but not wide
    [InlineData(2560, 1440)]   // 16:9
    [InlineData(1920, 1200)]   // 16:10
    [InlineData(1440, 3440)]   // a 21:9 monitor turned on its side
    public void A_monitor_that_isnt_wide_gets_no_loupe_pane(int width, int height)
    {
        Assert.Equal(ReviewLayout.NoLoupePane, ReviewLayouts.For(Monitor(width, height)));
    }

    [Fact]
    public void Twice_as_wide_as_tall_counts_as_wide()
    {
        Assert.Equal(ReviewLayout.LoupePane, ReviewLayouts.For(Monitor(2880, 1440)));
        Assert.Equal(ReviewLayout.NoLoupePane, ReviewLayouts.For(Monitor(2879, 1440)));
    }

    [Fact]
    public void A_monitor_with_no_size_gets_no_loupe_pane()
    {
        Assert.Equal(ReviewLayout.NoLoupePane, ReviewLayouts.For(Monitor(0, 0)));
    }
}
