using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>Open a Session for review: what the review gets from the library.</summary>
public class OpenReviewTests : IDisposable
{
    readonly TempLibrary t = new();

    public void Dispose() => t.Dispose();

    ReviewState OpenSessionOf(string day) =>
        t.Library.OpenReview(t.Library.ListSessions().Single(s => s.Date == DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture)).Id);

    [Fact]
    public void The_review_holds_the_photos_of_that_session_only_in_capture_order()
    {
        t.Photo("b.CR3", "2025-08-12 09:00:00.30");
        t.Photo("a.CR3", "2025-08-12 09:00:00.10");
        t.Photo("c.CR3", "2025-08-12 18:00:00");
        t.Photo("other-day.CR3", "2025-08-13 09:00:00");
        t.Library.Scan(t.PhotosRoot);

        var review = OpenSessionOf("2025-08-12");

        Assert.Equal(new[] { "a.CR3", "b.CR3", "c.CR3" }, review.Photos.Select(p => p.FileName));
        Assert.Equal(new[] { 2, 1 }, review.Sequences.Select(s => s.Count));
        Assert.Equal(0, review.Current);
    }

    [Fact]
    public void A_burst_from_two_cameras_at_once_is_two_sequences()
    {
        t.Photo("r5/1.CR3", "2025-08-12 09:00:00.00", camera: "Canon EOS R5");
        t.Photo("r6/1.CR3", "2025-08-12 09:00:00.05", camera: "Canon EOS R6");
        t.Photo("r5/2.CR3", "2025-08-12 09:00:00.10", camera: "Canon EOS R5");
        t.Photo("r5/3.CR3", "2025-08-12 09:00:00.20", camera: "Canon EOS R5");
        t.Library.Scan(t.PhotosRoot);

        var review = OpenSessionOf("2025-08-12");

        Assert.Equal(new[] { 1, 1, 2 }, review.Sequences.Select(s => s.Count));
    }

    [Fact]
    public void A_photo_carries_its_capture_time_orientation_and_every_copy()
    {
        var first = t.Photo("card/IMG_0001.CR3", "2025-08-12 09:02:49.18", orientation: 6);
        var second = t.PathOf("backup/renamed.CR3");
        Directory.CreateDirectory(Path.GetDirectoryName(second)!);
        File.Copy(first, second);
        t.Library.Scan(t.PhotosRoot);

        var photo = Assert.Single(OpenSessionOf("2025-08-12").Photos);

        Assert.Equal(new DateTime(2025, 8, 12, 9, 2, 49, 180), photo.CaptureTime);
        Assert.Equal(6, photo.Orientation);
        Assert.Equal(new[] { first, second }.Select(Path.GetFullPath).Order(), photo.Copies.Select(c => Path.GetFullPath(c.Path)).Order());
    }

    [Fact]
    public void An_unknown_session_cannot_be_opened()
    {
        Assert.Throws<KeyNotFoundException>(() => t.Library.OpenReview(12345));
    }
}
