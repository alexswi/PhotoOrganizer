using PhotoOrganizer.Core.Grouping;

namespace PhotoOrganizer.Tests.Grouping;

public class SessionProposalTests
{
    static DateTime At(string s) => DateTime.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void Photos_of_one_day_make_one_session()
    {
        var sessions = SessionProposal.ByShootingDay(
            new[] { At("2025-08-12 06:14:00"), At("2025-08-12 19:02:00.5"), At("2025-08-12 12:00:00") }, t => t);

        var session = Assert.Single(sessions);
        Assert.Equal(new DateOnly(2025, 8, 12), session.Day);
        Assert.Equal(3, session.Photos.Count);
    }

    [Fact]
    public void Midnight_separates_two_sessions_even_a_fraction_of_a_second_apart()
    {
        var sessions = SessionProposal.ByShootingDay(
            new[] { At("2025-08-12 23:59:59.95"), At("2025-08-13 00:00:00.02") }, t => t);

        Assert.Equal(new[] { new DateOnly(2025, 8, 13), new DateOnly(2025, 8, 12) }, sessions.Select(s => s.Day));
    }

    [Fact]
    public void Sessions_are_newest_first_and_their_photos_in_capture_order()
    {
        var sessions = SessionProposal.ByShootingDay(
            new[] { At("2025-06-28 10:00:01"), At("2025-08-03 09:00"), At("2025-06-28 10:00:00"), At("2025-07-19 08:00") }, t => t);

        Assert.Equal(new[] { new DateOnly(2025, 8, 3), new DateOnly(2025, 7, 19), new DateOnly(2025, 6, 28) }, sessions.Select(s => s.Day));
        Assert.Equal(new[] { At("2025-06-28 10:00:00"), At("2025-06-28 10:00:01") }, sessions[2].Photos);
    }

    [Fact]
    public void A_wrong_clock_date_gets_a_session_under_the_date_it_carries()
    {
        // A camera whose clock was reset writes 2019-01-01 in the middle of a 2025 outing.
        var sessions = SessionProposal.ByShootingDay(
            new[] { At("2025-08-12 10:00:00"), At("2019-01-01 00:00:12"), At("2025-08-12 10:00:01") }, t => t);

        Assert.Equal(new[] { new DateOnly(2025, 8, 12), new DateOnly(2019, 1, 1) }, sessions.Select(s => s.Day));
        Assert.Equal(new[] { At("2019-01-01 00:00:12") }, sessions[1].Photos);
    }

    [Fact]
    public void No_photos_propose_no_sessions()
    {
        Assert.Empty(SessionProposal.ByShootingDay(Array.Empty<DateTime>(), t => t));
    }
}
