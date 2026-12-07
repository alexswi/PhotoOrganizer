using PhotoOrganizer.Core;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>Developed folders: a Photo with a Copy in one is Developed, and is not offered for review or counted.</summary>
public class DevelopedFoldersTests : IDisposable
{
    readonly TempLibrary t = new();

    public void Dispose() => t.Dispose();

    (DateOnly Date, int Photos)[] ListedSessions() => t.Library.ListSessions().Select(s => (s.Date, s.PhotoCount)).ToArray();

    static (DateOnly Date, int Photos) Row(int y, int m, int d, int photos) => (new DateOnly(y, m, d), photos);

    [Fact]
    public void A_photo_only_in_a_developed_folder_is_not_offered_for_review()
    {
        t.Photo("disk/Processed/IMG_0001.CR3", "2025-08-12 10:00:00");
        t.Photo("disk/ToProcess/IMG_0002.CR3", "2025-08-12 11:00:00");
        t.Library.SetDevelopedFolder(t.PathOf("disk/Processed"), true);

        t.Library.Scan(t.PathOf("disk"));

        Assert.Equal(new[] { Row(2025, 8, 12, 1) }, ListedSessions());
    }

    public enum ScanOrder { DevelopedFolderFirst, OtherFolderFirst, SameScan }

    [Theory]
    [InlineData(ScanOrder.DevelopedFolderFirst)]
    [InlineData(ScanOrder.OtherFolderFirst)]
    [InlineData(ScanOrder.SameScan)]
    public void A_copy_elsewhere_of_a_developed_photo_does_not_bring_it_back_whichever_copy_was_met_first(ScanOrder order)
    {
        var developed = t.Photo("disk/Processed/IMG_0001.CR3", "2025-08-12 10:00:00");
        Directory.CreateDirectory(t.PathOf("disk/Card"));
        File.Copy(developed, t.PathOf("disk/Card/IMG_0001.CR3"));
        t.Photo("disk/Card/IMG_0002.CR3", "2025-08-12 10:00:01");
        t.Library.SetDevelopedFolder(t.PathOf("disk/Processed"), true);

        switch (order)
        {
            case ScanOrder.DevelopedFolderFirst:
                t.Library.Scan(t.PathOf("disk/Processed"));
                t.Library.Scan(t.PathOf("disk/Card"));
                break;
            case ScanOrder.OtherFolderFirst:
                t.Library.Scan(t.PathOf("disk/Card"));
                t.Library.Scan(t.PathOf("disk/Processed"));
                break;
            case ScanOrder.SameScan:
                t.Library.Scan(t.PathOf("disk"));
                break;
        }

        Assert.Equal(new[] { Row(2025, 8, 12, 1) }, ListedSessions());
        var review = t.Library.OpenReview(t.Library.ListSessions().Single().Id);
        Assert.Equal(new[] { "IMG_0002.CR3" }, review.Photos.Select(p => p.FileName).ToArray());
    }

    [Fact]
    public void Marking_and_unmarking_a_folder_changes_the_list_without_a_new_scan()
    {
        t.Photo("disk/Processed/IMG_0001.CR3", "2025-08-12 10:00:00");
        t.Photo("disk/Processed/IMG_0002.CR3", "2025-08-12 10:00:01");
        t.Photo("disk/ToProcess/IMG_0003.CR3", "2025-08-12 11:00:00");
        t.Photo("disk/Processed/2025-08-10/IMG_0004.CR3", "2025-08-10 09:00:00");   // in a subfolder of the Developed folder
        t.Library.Scan(t.PathOf("disk"));
        Assert.Equal(new[] { Row(2025, 8, 12, 3), Row(2025, 8, 10, 1) }, ListedSessions());

        t.Library.SetDevelopedFolder(t.PathOf("disk/Processed"), true);
        Assert.Equal(new[] { Row(2025, 8, 12, 1) }, ListedSessions());

        t.Library.SetDevelopedFolder(t.PathOf("disk/Processed"), false);
        Assert.Equal(new[] { Row(2025, 8, 12, 3), Row(2025, 8, 10, 1) }, ListedSessions());
    }

    [Fact]
    public void The_marks_are_remembered()
    {
        t.Photo("disk/Processed/IMG_0001.CR3", "2025-08-12 10:00:00");
        t.Photo("disk/ToProcess/IMG_0002.CR3", "2025-08-12 11:00:00");
        t.Library.Scan(t.PathOf("disk"));
        t.Library.SetDevelopedFolder(t.PathOf("disk/Processed") + Path.DirectorySeparatorChar, true);
        t.Library.SetDevelopedFolder(t.PathOf("disk/Old"), true);
        t.Library.SetDevelopedFolder(t.PathOf("disk/Old"), false);

        var reopened = t.Reopen();

        Assert.Equal(new[] { t.PathOf("disk/Processed") }, reopened.ListDevelopedFolders());
        Assert.Equal(new[] { Row(2025, 8, 12, 1) }, ListedSessions());
    }

    [Fact]
    public void Only_the_folder_and_its_subfolders_are_developed_not_a_folder_whose_name_starts_the_same()
    {
        t.Photo("disk/Pro_cessed/IMG_0001.CR3", "2025-08-12 10:00:00");
        t.Photo("disk/Pro_cessed 2/IMG_0002.CR3", "2025-08-12 10:00:01");   // a sibling whose name starts the same
        t.Photo("disk/ProXcessed/IMG_0003.CR3", "2025-08-12 10:00:02");     // what SQL LIKE 'Pro_cessed' would also match
        t.Library.SetDevelopedFolder(t.PathOf("disk/Pro_cessed"), true);

        t.Library.Scan(t.PathOf("disk"));

        Assert.Equal(new[] { Row(2025, 8, 12, 2) }, ListedSessions());
        Assert.True(t.Library.IsInDevelopedFolder(t.PathOf("disk/PRO_CESSED/sub/IMG_0001.CR3")));
        Assert.False(t.Library.IsInDevelopedFolder(t.PathOf("disk/Pro_cessed 2/IMG_0002.CR3")));
        Assert.False(t.Library.IsInDevelopedFolder(t.PathOf("disk/ProXcessed/IMG_0003.CR3")));
    }

    [Fact]
    public void A_photo_is_developed_through_any_of_its_copies()
    {
        var developed = t.Photo("disk/Processed/IMG_0001.CR3", "2025-08-12 10:00:00");
        Directory.CreateDirectory(t.PathOf("disk/Card"));
        File.Copy(developed, t.PathOf("disk/Card/IMG_0001.CR3"));
        t.Photo("disk/Card/IMG_0002.CR3", "2025-08-12 10:00:01");
        t.Library.Scan(t.PathOf("disk"));
        var photos = t.Library.OpenReview(t.Library.ListSessions().Single().Id).Photos;
        t.Library.SetDevelopedFolder(t.PathOf("disk/Processed"), true);

        Assert.True(t.Library.IsDeveloped(photos.Single(p => p.Copies.Count == 2).Id));
        Assert.False(t.Library.IsDeveloped(photos.Single(p => p.Copies.Count == 1).Id));
    }

    [Fact]
    public void Developed_photos_are_not_counted_in_the_header_and_a_session_of_only_developed_photos_is_not_listed()
    {
        var developed = t.Photo("disk/Processed/IMG_0001.CR3", "2025-08-10 10:00:00");
        Directory.CreateDirectory(t.PathOf("disk/Card"));
        File.Copy(developed, t.PathOf("disk/Card/IMG_0001.CR3"));
        t.Photo("disk/Card/IMG_0002.CR3", "2025-08-12 10:00:00");
        t.Library.Scan(t.PathOf("disk"));
        var allDeveloped = t.Library.ListSessions().Single(s => s.Date == new DateOnly(2025, 8, 10)).Id;

        t.Library.SetDevelopedFolder(t.PathOf("disk/Processed"), true);

        Assert.Equal(new[] { Row(2025, 8, 12, 1) }, ListedSessions());
        Assert.Equal(new LibraryTotals(Photos: 1, Sessions: 1, Copies: 3, DuplicatesHidden: 0), t.Library.Totals());   // the second Copy is of the Developed Photo
        Assert.Throws<KeyNotFoundException>(() => t.Library.OpenReview(allDeveloped));
    }

    [Fact]
    public void Splitting_on_the_first_photo_offered_does_nothing_when_a_developed_photo_was_taken_earlier()
    {
        t.Photo("disk/Processed/IMG_0001.CR3", "2025-08-12 08:00:00");
        t.Photo("disk/Card/IMG_0002.CR3", "2025-08-12 09:00:00");
        t.Photo("disk/Card/IMG_0003.CR3", "2025-08-12 19:00:00");
        t.Library.SetDevelopedFolder(t.PathOf("disk/Processed"), true);
        t.Library.Scan(t.PathOf("disk"));
        var day = t.Library.ListSessions().Single();
        var firstOffered = t.Library.OpenReview(day.Id).Photos[0].Id;

        Assert.Null(t.Library.SplitSession(day.Id, firstOffered));

        Assert.Equal(new[] { Row(2025, 8, 12, 2) }, ListedSessions());
    }

    [Fact]
    public void A_split_cuts_developed_photos_by_capture_time_like_the_others()
    {
        t.Photo("disk/Card/IMG_0001.CR3", "2025-08-12 09:00:00");
        t.Photo("disk/Processed/IMG_0002.CR3", "2025-08-12 18:00:00");
        t.Photo("disk/Card/IMG_0003.CR3", "2025-08-12 19:00:00");
        t.Library.SetDevelopedFolder(t.PathOf("disk/Processed"), true);
        t.Library.Scan(t.PathOf("disk"));
        var day = t.Library.ListSessions().Single();

        t.Library.SplitSession(day.Id, t.Library.OpenReview(day.Id).Photos[1].Id);
        t.Library.SetDevelopedFolder(t.PathOf("disk/Processed"), false);

        // Newest first: the evening Photo alone, then the morning one with the Developed Photo taken before the cut.
        Assert.Equal(new[] { 1, 2 }, t.Library.ListSessions().Select(s => s.PhotoCount).ToArray());
    }
}
