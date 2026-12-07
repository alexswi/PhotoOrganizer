using PhotoOrganizer.Core;
using PhotoOrganizer.Core.Sessions;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>Naming a Session with F2 in the Session list. The name becomes part of its output subfolder.</summary>
public class RenameSessionTests : IDisposable
{
    readonly TempLibrary t = new();

    public void Dispose() => t.Dispose();

    SessionSummary OneDay()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        t.Photo("card/b.CR3", "2025-08-12 18:00:00");
        t.Library.Scan(t.PhotosRoot);
        return Assert.Single(t.Library.ListSessions());
    }

    string?[] Names() => t.Library.ListSessions().Select(s => s.Name).ToArray();

    [Fact]
    public void A_new_session_has_no_name()
    {
        Assert.Null(OneDay().Name);
    }

    [Fact]
    public void The_list_shows_the_new_name_also_after_the_app_is_opened_again()
    {
        var day = OneDay();

        var renamed = t.Library.RenameSession(day.Id, "Free Trail");

        Assert.Equal("Free Trail", renamed.Name);
        Assert.Equal(day.Id, renamed.Id);
        t.Reopen();
        Assert.Equal("Free Trail", Assert.Single(Names()));
    }

    [Fact]
    public void Spaces_around_the_name_are_dropped()
    {
        var day = OneDay();

        Assert.Equal("Free Trail", t.Library.RenameSession(day.Id, "  Free Trail ").Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Coast/Cliffs")]
    [InlineData("Coast\\Cliffs")]
    [InlineData("What?")]
    [InlineData("A: B")]
    [InlineData("\"Quoted\"")]
    [InlineData("<tag>")]
    [InlineData("a|b")]
    [InlineData("star*")]
    [InlineData("tab\there")]
    [InlineData("Trip.")]
    public void A_name_that_cannot_be_part_of_a_windows_folder_name_is_refused(string name)
    {
        var day = OneDay();

        Assert.NotNull(SessionName.Problem(name));
        var refused = Assert.Throws<ArgumentException>(() => t.Library.RenameSession(day.Id, name));
        Assert.Equal(SessionName.Problem(name), refused.Message);
        Assert.Null(Assert.Single(Names()));
    }

    [Theory]
    [InlineData("Free Trail")]
    [InlineData("Mountain hut, day 2 (rain) & fog")]
    [InlineData("Café à Évora")]
    [InlineData("CON")]
    [InlineData("v1.5 test")]
    public void A_name_any_windows_folder_can_carry_is_accepted(string name)
    {
        Assert.Null(SessionName.Problem(name));
    }

    [Fact]
    public void A_name_too_long_for_a_folder_is_refused()
    {
        Assert.NotNull(SessionName.Problem(new string('a', 300)));
        Assert.Null(SessionName.Problem(new string('a', 100)));
    }

    [Fact]
    public void A_later_scan_keeps_the_name()
    {
        var day = OneDay();
        t.Library.RenameSession(day.Id, "Free Trail");

        t.Library.Scan(t.PhotosRoot);
        t.Reopen().RecheckSources();

        var session = Assert.Single(t.Library.ListSessions());
        Assert.Equal("Free Trail", session.Name);
        Assert.Equal(2, session.PhotoCount);
    }

    [Fact]
    public void New_photos_of_a_renamed_day_arrive_as_a_session_of_their_own()
    {
        var day = OneDay();
        t.Library.RenameSession(day.Id, "Free Trail");

        t.Photo("card/c.CR3", "2025-08-12 12:00:00");
        t.Library.RecheckSources();

        var sessions = t.Library.ListSessions();
        Assert.Equal(2, sessions.Count);
        Assert.Equal(2, sessions.Single(s => s.Name == "Free Trail").PhotoCount);
        var newOne = sessions.Single(s => s.Name == null);
        Assert.Equal(1, newOne.PhotoCount);
        Assert.Equal(new DateTime(2025, 8, 12, 12, 0, 0), newOne.FirstCapture);
    }

    [Fact]
    public void An_unknown_session_cannot_be_renamed()
    {
        OneDay();

        Assert.Throws<KeyNotFoundException>(() => t.Library.RenameSession(9999, "Anything"));
    }
}
