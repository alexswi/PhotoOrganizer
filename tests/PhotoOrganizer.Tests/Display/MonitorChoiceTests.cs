using PhotoOrganizer.Core.Display;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Display;

/// <summary>Which monitor the window opens on: the one it was last on, the first time the widest one.</summary>
public class MonitorChoiceTests
{
    static readonly MonitorArea UltraWide = new(@"\\.\DISPLAY1", 0, 0, 3440, 1440);
    static readonly MonitorArea FourK = new(@"\\.\DISPLAY2", 3440, -360, 3840, 2160);
    static readonly MonitorArea Laptop = new(@"\\.\DISPLAY3", -1920, 0, 1920, 1080);

    [Fact]
    public void The_first_time_the_widest_monitor_in_shape_is_chosen_over_one_with_more_pixels()
    {
        Assert.Equal(UltraWide, MonitorChoice.Choose([FourK, UltraWide, Laptop], lastMonitor: null));
    }

    [Fact]
    public void Of_two_monitors_of_the_same_shape_the_one_with_more_pixels_across_is_chosen()
    {
        Assert.Equal(FourK, MonitorChoice.Choose([Laptop, FourK], lastMonitor: null));
    }

    [Fact]
    public void The_monitor_the_window_was_last_on_is_chosen()
    {
        Assert.Equal(FourK, MonitorChoice.Choose([UltraWide, FourK, Laptop], lastMonitor: FourK.DeviceName));
    }

    [Fact]
    public void When_the_last_monitor_is_no_longer_there_the_widest_is_chosen()
    {
        Assert.Equal(UltraWide, MonitorChoice.Choose([UltraWide, Laptop], lastMonitor: FourK.DeviceName));
    }

    [Fact]
    public void With_no_monitor_known_there_is_no_choice()
    {
        Assert.Null(MonitorChoice.Choose([], lastMonitor: null));
    }

    [Fact]
    public void The_library_remembers_the_last_monitor_across_restarts()
    {
        using var t = new TempLibrary();
        Assert.Null(t.Library.LastMonitor);

        t.Library.LastMonitor = FourK.DeviceName;
        t.Reopen();

        Assert.Equal(FourK.DeviceName, t.Library.LastMonitor);
    }
}
