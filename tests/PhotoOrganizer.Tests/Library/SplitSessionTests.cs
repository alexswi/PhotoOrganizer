using System.Globalization;
using PhotoOrganizer.Core;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>Split a Session in the review: what the library lists afterwards, and that no later scan undoes it.</summary>
public class SplitSessionTests : IDisposable
{
    readonly TempLibrary t = new();

    public void Dispose() => t.Dispose();

    /// <summary>A morning outing and an evening outing on the same day, scanned into one Session.</summary>
    SessionSummary TwoOutings()
    {
        t.Photo("card/m1.CR3", "2025-08-12 09:00:00.00");
        t.Photo("card/m2.CR3", "2025-08-12 09:00:00.20");
        t.Photo("card/e1.CR3", "2025-08-12 19:00:00.00");
        t.Photo("card/e2.CR3", "2025-08-12 19:00:00.20");
        t.Library.Scan(t.PhotosRoot);
        return Assert.Single(t.Library.ListSessions());
    }

    long PhotoAt(SessionSummary session, int position) => t.Library.OpenReview(session.Id).Photos[position].Id;

    string[] FileNamesOf(long sessionId) => t.Library.OpenReview(sessionId).Photos.Select(p => p.FileName!).ToArray();

    /// <summary>Each listed Session as "date: file names", newest first, for readable assertions.</summary>
    string[] Listed() => t.Library.ListSessions()
        .Select(s => s.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ": " + string.Join(" ", FileNamesOf(s.Id)))
        .ToArray();

    [Fact]
    public void Both_sessions_are_listed_and_the_original_keeps_the_earlier_photos()
    {
        var day = TwoOutings();

        var newSession = t.Library.SplitSession(day.Id, PhotoAt(day, 2));

        Assert.NotNull(newSession);
        Assert.Equal(["2025-08-12: e1.CR3 e2.CR3", "2025-08-12: m1.CR3 m2.CR3"], Listed());
        Assert.Equal(new DateTime(2025, 8, 12, 19, 0, 0), newSession.FirstCapture);
        Assert.Equal(2, newSession.PhotoCount);
        var original = t.Library.ListSessions().Single(s => s.Id == day.Id);
        Assert.Equal(new DateTime(2025, 8, 12, 9, 0, 0), original.FirstCapture);
        Assert.Equal(new DateTime(2025, 8, 12, 9, 0, 0, 200), original.LastCapture);
    }

    [Fact]
    public void A_scan_that_finds_nothing_new_leaves_both_sessions_as_they_are()
    {
        var day = TwoOutings();
        t.Library.SplitSession(day.Id, PhotoAt(day, 2));

        t.Library.Scan(t.PhotosRoot);
        t.Reopen().RecheckSources();

        Assert.Equal(["2025-08-12: e1.CR3 e2.CR3", "2025-08-12: m1.CR3 m2.CR3"], Listed());
    }

    [Fact]
    public void New_photos_of_that_day_arrive_as_a_session_of_their_own()
    {
        var day = TwoOutings();
        t.Library.SplitSession(day.Id, PhotoAt(day, 2));

        t.Photo("card/noon.CR3", "2025-08-12 12:00:00.00");
        t.Library.Scan(t.PhotosRoot);
        t.Photo("card/late.CR3", "2025-08-12 23:00:00.00");
        t.Library.RecheckSources();

        Assert.Equal(["2025-08-12: e1.CR3 e2.CR3", "2025-08-12: noon.CR3 late.CR3", "2025-08-12: m1.CR3 m2.CR3"], Listed());
    }

    [Fact]
    public void On_the_first_photo_the_split_does_nothing()
    {
        var day = TwoOutings();

        Assert.Null(t.Library.SplitSession(day.Id, PhotoAt(day, 0)));

        Assert.Equal(["2025-08-12: m1.CR3 m2.CR3 e1.CR3 e2.CR3"], Listed());
    }

    [Fact]
    public void The_cut_follows_the_order_of_the_review_when_two_cameras_shoot_at_the_same_instant()
    {
        t.Photo("r5/a.CR3", "2025-08-12 09:00:00.00", camera: "Canon EOS R5");
        t.Photo("r6/b.CR3", "2025-08-12 09:00:00.00", camera: "Canon EOS R6");
        t.Photo("r5/c.CR3", "2025-08-12 09:00:00.00", camera: "Canon EOS R5", contentSeed: 2);
        t.Library.Scan(t.PhotosRoot);
        var day = Assert.Single(t.Library.ListSessions());
        var review = t.Library.OpenReview(day.Id);
        Assert.Equal(3, review.Photos.Count);

        var newSession = t.Library.SplitSession(day.Id, review.Photos[1].Id);

        Assert.NotNull(newSession);
        Assert.Equal(review.Photos.Skip(1).Select(p => p.FileName), FileNamesOf(newSession.Id));
        Assert.Equal([review.Photos[0].FileName!], FileNamesOf(day.Id));
    }

    [Fact]
    public void A_photo_of_another_session_cannot_be_the_cut()
    {
        var day = TwoOutings();
        t.Photo("card/next-day.CR3", "2025-08-13 09:00:00.00");
        t.Library.Scan(t.PhotosRoot);
        var nextDay = t.Library.ListSessions().Single(s => s.Id != day.Id);

        Assert.Throws<KeyNotFoundException>(() => t.Library.SplitSession(day.Id, PhotoAt(nextDay, 0)));
    }
}
