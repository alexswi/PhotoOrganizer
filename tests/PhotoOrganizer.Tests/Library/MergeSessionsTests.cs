using System.Globalization;
using PhotoOrganizer.Core;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>M in the Session list: merging the selected Session with the one below it, so a trip is one Session.</summary>
public class MergeSessionsTests : IDisposable
{
    readonly TempLibrary t = new();

    public void Dispose() => t.Dispose();

    /// <summary>A two-day trip, scanned into one Session per day. Returns the Sessions as listed: newest (08-04) first.</summary>
    (SessionSummary Upper, SessionSummary Lower) TwoDays()
    {
        t.Photo("card/sat1.CR3", "2025-08-03 10:00:00");
        t.Photo("card/sat2.CR3", "2025-08-03 16:00:00");
        t.Photo("card/sun1.CR3", "2025-08-04 08:00:00");
        t.Photo("card/sun2.CR3", "2025-08-04 09:00:00");
        t.Library.Scan(t.PhotosRoot);
        var listed = t.Library.ListSessions();
        Assert.Equal(2, listed.Count);
        return (listed[0], listed[1]);
    }

    string[] FileNamesOf(long sessionId) => t.Library.OpenReview(sessionId).Photos.Select(p => p.FileName!).ToArray();

    /// <summary>Each listed Session as "date: file names", newest first.</summary>
    string[] Listed() => t.Library.ListSessions()
        .Select(s => s.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ": " + string.Join(" ", FileNamesOf(s.Id)))
        .ToArray();

    [Fact]
    public void The_merged_session_holds_the_photos_of_both_in_capture_order_and_starts_on_the_earlier_date()
    {
        var (upper, _) = TwoDays();

        var merged = t.Library.MergeWithSessionBelow(upper.Id);

        Assert.NotNull(merged);
        Assert.Equal(["2025-08-03: sat1.CR3 sat2.CR3 sun1.CR3 sun2.CR3"], Listed());
        Assert.Equal(new DateOnly(2025, 8, 3), merged.Date);
        Assert.Equal(new DateOnly(2025, 8, 4), merged.LastDate);
        Assert.Equal(4, merged.PhotoCount);
        Assert.Equal(upper.Id, merged.Id);
    }

    [Fact]
    public void Decisions_on_the_photos_of_both_sessions_are_unchanged()
    {
        var (upper, lower) = TwoDays();
        var sunday = t.Library.OpenReview(upper.Id);
        sunday.Reject();
        var saturday = t.Library.OpenReview(lower.Id);
        saturday.NextPhoto();
        saturday.Keep();

        var merged = t.Library.MergeWithSessionBelow(upper.Id)!;

        var review = t.Library.OpenReview(merged.Id);
        Assert.Equal([Decision.Undecided, Decision.Kept, Decision.Rejected, Decision.Undecided],
            Enumerable.Range(0, review.Photos.Count).Select(review.DecisionOf));
        Assert.Equal(new DecisionCounts(Kept: 1, Rejected: 1, Undecided: 2), merged.Counts);
    }

    [Fact]
    public void The_last_session_in_the_list_has_nothing_below_to_merge_with()
    {
        var (_, lower) = TwoDays();

        Assert.Null(t.Library.MergeWithSessionBelow(lower.Id));

        Assert.Equal(["2025-08-04: sun1.CR3 sun2.CR3", "2025-08-03: sat1.CR3 sat2.CR3"], Listed());
    }

    [Fact]
    public void The_merged_session_keeps_the_name_of_the_selected_one()
    {
        var (upper, lower) = TwoDays();
        t.Library.RenameSession(upper.Id, "Coast, day 2");
        t.Library.RenameSession(lower.Id, "Coast, day 1");

        Assert.Equal("Coast, day 2", t.Library.MergeWithSessionBelow(upper.Id)!.Name);
    }

    [Fact]
    public void The_merged_session_takes_the_name_of_the_one_below_when_the_selected_one_has_none()
    {
        var (upper, lower) = TwoDays();
        t.Library.RenameSession(lower.Id, "Weekend at the coast");

        Assert.Equal("Weekend at the coast", t.Library.MergeWithSessionBelow(upper.Id)!.Name);
    }

    [Fact]
    public void The_merged_session_opens_where_the_review_of_the_selected_one_was_left()
    {
        var (upper, lower) = TwoDays();
        t.Library.OpenReview(lower.Id).NextPhoto();       // left on sat2
        t.Library.OpenReview(upper.Id).NextPhoto();       // left on sun2

        var merged = t.Library.MergeWithSessionBelow(upper.Id)!;

        Assert.Equal("sun2.CR3", t.Library.OpenReview(merged.Id).CurrentPhoto.FileName);
    }

    [Fact]
    public void The_merged_session_opens_where_the_review_of_the_one_below_was_left_when_the_selected_one_was_never_reviewed()
    {
        var (upper, lower) = TwoDays();
        t.Library.OpenReview(lower.Id).NextPhoto();       // left on sat2

        var merged = t.Library.MergeWithSessionBelow(upper.Id)!;

        Assert.Equal("sat2.CR3", t.Library.OpenReview(merged.Id).CurrentPhoto.FileName);
    }

    [Fact]
    public void A_later_scan_leaves_the_merge_as_it_is()
    {
        var (upper, _) = TwoDays();
        t.Library.MergeWithSessionBelow(upper.Id);

        t.Library.Scan(t.PhotosRoot);
        t.Reopen().RecheckSources();

        Assert.Equal(["2025-08-03: sat1.CR3 sat2.CR3 sun1.CR3 sun2.CR3"], Listed());
    }

    [Fact]
    public void New_photos_of_either_merged_day_arrive_as_sessions_of_their_own()
    {
        var (upper, _) = TwoDays();
        t.Library.MergeWithSessionBelow(upper.Id);

        t.Photo("phone/sat-late.CR3", "2025-08-03 22:00:00");
        t.Photo("phone/sun-late.CR3", "2025-08-04 22:00:00");
        t.Library.RecheckSources();

        // Newest first by first Photo: the late Saturday Photo starts after the merged Session does.
        Assert.Equal(["2025-08-04: sun-late.CR3", "2025-08-03: sat-late.CR3", "2025-08-03: sat1.CR3 sat2.CR3 sun1.CR3 sun2.CR3"], Listed());
    }

    [Fact]
    public void A_session_whose_photos_are_all_developed_is_passed_over()
    {
        t.Photo("card/a.CR3", "2025-08-05 09:00:00");
        t.Photo("developed/b.CR3", "2025-08-04 09:00:00");
        t.Photo("card/c.CR3", "2025-08-03 09:00:00");
        t.Library.Scan(t.PhotosRoot);
        t.Library.SetDevelopedFolder(t.PathOf("developed"), true);
        var upper = t.Library.ListSessions()[0];

        t.Library.MergeWithSessionBelow(upper.Id);

        Assert.Equal(["2025-08-03: c.CR3 a.CR3"], Listed());
    }

    [Fact]
    public void An_unknown_session_cannot_be_merged()
    {
        TwoDays();

        Assert.Throws<KeyNotFoundException>(() => t.Library.MergeWithSessionBelow(9999));
    }
}
