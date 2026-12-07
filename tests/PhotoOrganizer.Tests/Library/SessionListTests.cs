using PhotoOrganizer.Core;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>What a row of the Session list shows: its counts and its thumbnails.</summary>
public class SessionListTests : IDisposable
{
    readonly TempLibrary t = new();

    public void Dispose() => t.Dispose();

    SessionSummary TheSession() => Assert.Single(t.Library.ListSessions());

    [Fact]
    public void A_row_counts_the_kept_rejected_and_undecided_photos()
    {
        for (int i = 0; i < 5; i++) t.Photo($"card/{i}.CR3", $"2025-08-12 09:0{i}:00");
        t.Library.Scan(t.PhotosRoot);
        var review = t.Library.OpenReview(TheSession().Id);
        review.Keep();
        review.Reject();
        review.Keep();

        var session = TheSession();

        Assert.Equal(5, session.PhotoCount);
        Assert.Equal(new DecisionCounts(Kept: 2, Rejected: 1, Undecided: 2), session.Counts);
    }

    [Fact]
    public void A_later_scan_leaves_the_counts_as_they_are()
    {
        for (int i = 0; i < 3; i++) t.Photo($"card/{i}.CR3", $"2025-08-12 09:0{i}:00");
        t.Library.Scan(t.PhotosRoot);
        var review = t.Library.OpenReview(TheSession().Id);
        review.Keep();
        review.Reject();

        t.Library.Scan(t.PhotosRoot);
        t.Reopen().RecheckSources();

        Assert.Equal(new DecisionCounts(Kept: 1, Rejected: 1, Undecided: 1), TheSession().Counts);
    }

    [Fact]
    public void A_developed_photo_is_not_counted_in_its_row()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        t.Photo("card/b.CR3", "2025-08-12 09:01:00");
        t.Photo("developed/c.CR3", "2025-08-12 09:02:00");
        t.Library.Scan(t.PhotosRoot);
        t.Library.OpenReview(TheSession().Id).Keep();
        t.Library.SetDevelopedFolder(t.PathOf("developed"), true);

        Assert.Equal(new DecisionCounts(Kept: 1, Rejected: 0, Undecided: 1), TheSession().Counts);
    }

    string[] ThumbnailsOf(SessionSummary session, int perSession = 4) =>
        t.Library.ListThumbnails(perSession)[session.Id].Select(p => p.FileName!).ToArray();

    [Fact]
    public void A_row_shows_a_few_thumbnails_spread_over_the_whole_session()
    {
        for (int i = 0; i < 10; i++) t.Photo($"card/{i}.CR3", $"2025-08-12 09:0{i}:00");
        t.Library.Scan(t.PhotosRoot);

        Assert.Equal(["0.CR3", "3.CR3", "6.CR3", "9.CR3"], ThumbnailsOf(TheSession()));
    }

    [Fact]
    public void A_small_session_shows_every_photo()
    {
        t.Photo("card/b.CR3", "2025-08-12 10:00:00");
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        t.Library.Scan(t.PhotosRoot);

        Assert.Equal(["a.CR3", "b.CR3"], ThumbnailsOf(TheSession()));
    }

    [Fact]
    public void Rejected_and_developed_photos_are_not_shown_as_thumbnails()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        t.Photo("card/b.CR3", "2025-08-12 09:01:00");
        t.Photo("developed/c.CR3", "2025-08-12 09:02:00");
        t.Photo("card/d.CR3", "2025-08-12 09:03:00");
        t.Library.Scan(t.PhotosRoot);
        t.Library.OpenReview(TheSession().Id).Reject();
        t.Library.SetDevelopedFolder(t.PathOf("developed"), true);

        Assert.Equal(["b.CR3", "d.CR3"], ThumbnailsOf(TheSession()));
    }

    [Fact]
    public void A_session_where_every_photo_is_rejected_still_shows_thumbnails()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        t.Photo("card/b.CR3", "2025-08-12 09:01:00");
        t.Library.Scan(t.PhotosRoot);
        var review = t.Library.OpenReview(TheSession().Id);
        review.Reject();
        review.Reject();

        Assert.Equal(["a.CR3", "b.CR3"], ThumbnailsOf(TheSession()));
    }

    [Fact]
    public void Every_listed_session_has_its_own_thumbnails()
    {
        t.Photo("card/sat.CR3", "2025-08-03 10:00:00");
        t.Photo("card/sun.CR3", "2025-08-04 10:00:00");
        t.Library.Scan(t.PhotosRoot);
        var sessions = t.Library.ListSessions();

        Assert.Equal(["sun.CR3"], ThumbnailsOf(sessions[0]));
        Assert.Equal(["sat.CR3"], ThumbnailsOf(sessions[1]));
    }

    [Fact]
    public void A_thumbnail_carries_every_copy_of_its_photo_so_another_can_be_read_when_one_cannot()
    {
        var first = t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        Directory.CreateDirectory(t.PathOf("backup"));
        File.Copy(first, t.PathOf("backup/a-copy.CR3"));
        t.Library.Scan(t.PhotosRoot);

        var photo = Assert.Single(t.Library.ListThumbnails(4)[TheSession().Id]);

        Assert.Equal(2, photo.Copies.Count);
        Assert.Equal(SyntheticCr3.ThumbnailSize.Width, PhotoImages.Read(photo, EmbeddedImage.Thumbnail).Width);
    }
}
