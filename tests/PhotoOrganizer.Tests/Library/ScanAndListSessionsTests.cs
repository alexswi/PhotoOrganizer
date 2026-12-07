using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>Scan a folder, then list its Sessions: the first thin path through the library.</summary>
public class ScanAndListSessionsTests : IDisposable
{
    readonly TempLibrary t = new();

    public void Dispose() => t.Dispose();

    static (DateOnly Date, int Photos) Row(int y, int m, int d, int photos) => (new DateOnly(y, m, d), photos);

    (DateOnly Date, int Photos)[] ListedSessions() => t.Library.ListSessions().Select(s => (s.Date, s.PhotoCount)).ToArray();

    [Fact]
    public void A_scanned_photo_is_listed_in_a_session_for_its_day()
    {
        t.Photo("IMG_0001.CR3", "2025-08-12 06:14:00.25");

        t.Library.Scan(t.PhotosRoot);

        Assert.Equal(new[] { Row(2025, 8, 12, 1) }, ListedSessions());
    }

    [Fact]
    public void Only_cr3_files_are_picked_up_whatever_the_case_of_the_extension()
    {
        t.Photo("a.CR3", "2025-08-12 10:00:00");
        t.Photo("b.cr3", "2025-08-12 10:00:01");
        t.Photo("c.Cr3", "2025-08-12 10:00:02");
        t.OtherFile("d.JPG");
        t.OtherFile("e.MP4");
        t.OtherFile("a.dop");

        var result = t.Library.Scan(t.PhotosRoot);

        Assert.Equal(3, result.FilesFound);
        Assert.Equal(new[] { Row(2025, 8, 12, 3) }, ListedSessions());
    }

    [Fact]
    public void Subfolders_are_scanned()
    {
        t.Photo("DCIM/100EOSR5/IMG_0001.CR3", "2025-08-12 10:00:00");
        t.Photo("2025/08/13/IMG_0002.CR3", "2025-08-13 10:00:00");

        t.Library.Scan(t.PhotosRoot);

        Assert.Equal(new[] { Row(2025, 8, 13, 1), Row(2025, 8, 12, 1) }, ListedSessions());
    }

    [Fact]
    public void One_session_per_shooting_day_newest_first_split_at_midnight()
    {
        t.Photo("1.CR3", "2025-06-28 10:00:00");
        t.Photo("2.CR3", "2025-08-12 23:59:59.95");
        t.Photo("3.CR3", "2025-08-13 00:00:00.02");
        t.Photo("4.CR3", "2025-08-13 07:30:00");
        t.Photo("5.CR3", "2025-06-28 18:00:00");

        t.Library.Scan(t.PhotosRoot);

        Assert.Equal(new[] { Row(2025, 8, 13, 2), Row(2025, 8, 12, 1), Row(2025, 6, 28, 2) }, ListedSessions());
    }

    [Fact]
    public void A_photo_with_an_implausible_date_gets_a_session_under_that_date()
    {
        t.Photo("1.CR3", "2025-08-12 10:00:00");
        t.Photo("2.CR3", "2000-01-01 00:00:05");   // camera clock reset

        t.Library.Scan(t.PhotosRoot);

        Assert.Equal(new[] { Row(2025, 8, 12, 1), Row(2000, 1, 1, 1) }, ListedSessions());
    }

    [Fact]
    public void A_photo_in_several_folders_and_under_another_name_is_listed_once()
    {
        var original = t.Photo("card/IMG_0001.CR3", "2025-08-12 10:00:00");
        Directory.CreateDirectory(t.PathOf("backup"));
        File.Copy(original, t.PathOf("backup/IMG_0001.CR3"));
        File.Copy(original, t.PathOf("backup/IMG_0001-2.CR3"));

        var result = t.Library.Scan(t.PhotosRoot);

        Assert.Equal((3, 3, 1), (result.FilesFound, result.NewCopies, result.NewPhotos));
        Assert.Equal(new[] { Row(2025, 8, 12, 1) }, ListedSessions());
    }

    [Fact]
    public void Two_different_photos_that_share_a_file_name_stay_separate()
    {
        t.Photo("card1/IMG_0001.CR3", "2025-08-12 10:00:00");
        t.Photo("card2/IMG_0001.CR3", "2025-08-12 11:00:00");

        t.Library.Scan(t.PhotosRoot);

        Assert.Equal(new[] { Row(2025, 8, 12, 2) }, ListedSessions());
    }

    [Fact]
    public void Two_frames_with_the_same_capture_time_and_camera_are_two_photos()
    {
        t.Photo("IMG_0001.CR3", "2025-08-12 10:00:00.05");
        t.Photo("IMG_0002.CR3", "2025-08-12 10:00:00.05");

        t.Library.Scan(t.PhotosRoot);

        Assert.Equal(new[] { Row(2025, 8, 12, 2) }, ListedSessions());
    }

    [Fact]
    public void Scanning_the_same_folder_twice_changes_nothing()
    {
        t.Photo("1.CR3", "2025-08-12 10:00:00");
        t.Photo("2.CR3", "2025-08-13 10:00:00");
        t.Library.Scan(t.PhotosRoot);
        var sessionsBefore = t.Library.ListSessions();

        var again = t.Library.Scan(t.PhotosRoot);

        Assert.Equal((2, 0, 0), (again.FilesFound, again.NewCopies, again.NewPhotos));
        Assert.Equal(sessionsBefore, t.Library.ListSessions());
        Assert.Single(t.Library.ListSources());
    }

    [Fact]
    public void New_photos_of_a_day_already_listed_join_its_session()
    {
        t.Photo("1.CR3", "2025-08-12 10:00:00");
        t.Library.Scan(t.PhotosRoot);
        var session = Assert.Single(t.Library.ListSessions());

        t.Photo("2.CR3", "2025-08-12 15:00:00");
        t.Library.Scan(t.PhotosRoot);

        var after = Assert.Single(t.Library.ListSessions());
        Assert.Equal((session.Id, 2), (after.Id, after.PhotoCount));
    }

    [Fact]
    public void The_scanned_folder_is_remembered_as_a_source()
    {
        Assert.True(t.Library.IsEmpty);
        t.Photo("card/1.CR3", "2025-08-12 10:00:00");

        t.Library.Scan(t.PathOf("card") + Path.DirectorySeparatorChar);

        Assert.False(t.Library.IsEmpty);
        Assert.Equal(new[] { t.PathOf("card") }, t.Library.ListSources().Select(s => s.Path));
    }

    [Fact]
    public void Reopening_the_library_shows_the_same_list_without_scanning()
    {
        t.Photo("1.CR3", "2025-08-12 10:00:00");
        t.Photo("2.CR3", "2025-08-13 10:00:00");
        t.Library.Scan(t.PhotosRoot);
        var before = t.Library.ListSessions();
        Directory.Delete(t.PhotosRoot, recursive: true);   // proves the list comes from the database

        var reopened = t.Reopen();

        Assert.Equal(before, reopened.ListSessions());
        Assert.Equal(new[] { t.PhotosRoot }, reopened.ListSources().Select(s => s.Path));
    }

    [Fact]
    public void Scanning_writes_nothing_into_the_scanned_folder_and_changes_no_file()
    {
        t.Photo("card/1.CR3", "2025-08-12 10:00:00");
        t.Photo("card/sub/2.cr3", "2025-08-13 10:00:00");
        t.OtherFile("card/1.dop", "sidecar");
        var before = Snapshot(t.PhotosRoot);

        t.Library.Scan(t.PhotosRoot);

        Assert.Equal(before, Snapshot(t.PhotosRoot));
    }

    [Fact]
    public void A_cr3_file_that_cannot_be_read_is_reported_and_not_listed()
    {
        t.Photo("good.CR3", "2025-08-12 10:00:00");
        var broken = t.OtherFile("broken.CR3", "this is not a raw file");

        var result = t.Library.Scan(t.PhotosRoot);

        Assert.Equal(broken, Assert.Single(result.Unreadable).Path);
        Assert.Equal(new[] { Row(2025, 8, 12, 1) }, ListedSessions());
    }

    static string[] Snapshot(string root) =>
        Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(p => File.Exists(p)
                ? $"{p} {new FileInfo(p).Length} {File.GetLastWriteTimeUtc(p):O} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p)))}"
                : $"{p}/ {Directory.GetLastWriteTimeUtc(p):O}")
            .ToArray();
}
