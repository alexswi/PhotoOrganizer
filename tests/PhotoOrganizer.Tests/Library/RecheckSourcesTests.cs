using PhotoOrganizer.Core;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>
/// On start the app re-checks every known Source once, then lists the Sessions. Each test scans first,
/// restarts the library as the app does, re-checks, and looks at what the photographer would see.
/// </summary>
public class RecheckSourcesTests : IDisposable
{
    readonly TempLibrary t = new();

    public void Dispose() => t.Dispose();

    static (DateOnly Date, int Photos) Row(int y, int m, int d, int photos) => (new DateOnly(y, m, d), photos);

    (DateOnly Date, int Photos)[] ListedSessions() => t.Library.ListSessions().Select(s => (s.Date, s.PhotoCount)).ToArray();

    [Fact]
    public void A_new_photo_found_on_start_joins_the_session_of_its_day_or_gets_a_new_one()
    {
        t.Photo("card/1.CR3", "2025-08-12 10:00:00");
        t.Library.Scan(t.PathOf("card"));
        t.Photo("card/2.CR3", "2025-08-12 15:00:00");
        t.Photo("card/3.CR3", "2025-08-14 09:00:00");

        var check = t.Reopen().RecheckSources();

        Assert.Equal((2, 2), (check.NewCopies, check.NewPhotos));
        Assert.Equal(new[] { Row(2025, 8, 14, 1), Row(2025, 8, 12, 2) }, ListedSessions());
    }

    [Fact]
    public void A_file_that_is_gone_is_no_longer_a_copy_but_its_photo_stays_in_the_counts()
    {
        var twice = t.Photo("card/1.CR3", "2025-08-12 10:00:00");
        Directory.CreateDirectory(t.PathOf("card/backup"));
        File.Copy(twice, t.PathOf("card/backup/1.CR3"));
        var once = t.Photo("card/2.CR3", "2025-08-12 11:00:00");
        t.Library.Scan(t.PathOf("card"));
        Assert.Equal(3, t.Library.Totals().Copies);

        File.Delete(twice);
        File.Delete(once);
        var check = t.Reopen().RecheckSources();

        Assert.Equal((0, 2), (check.NewCopies, check.CopiesGone));
        Assert.Equal(1, t.Library.Totals().Copies);
        Assert.Equal(new[] { Row(2025, 8, 12, 2) }, ListedSessions());
    }

    [Fact]
    public void A_file_moved_within_a_source_is_one_file_gone_and_one_new_file_but_no_new_photo()
    {
        var file = t.Photo("card/1.CR3", "2025-08-12 10:00:00");
        t.Library.Scan(t.PathOf("card"));

        Directory.CreateDirectory(t.PathOf("card/sorted"));
        File.Move(file, t.PathOf("card/sorted/renamed.CR3"));
        var check = t.Reopen().RecheckSources();

        Assert.Equal((1, 0, 1), (check.NewCopies, check.NewPhotos, check.CopiesGone));
        Assert.Equal(1, t.Library.Totals().Copies);
        Assert.Equal(new[] { Row(2025, 8, 12, 1) }, ListedSessions());
    }

    [Fact]
    public void A_file_that_is_there_but_cannot_be_read_is_not_gone()
    {
        var file = t.Photo("card/1.CR3", "2025-08-12 10:00:00");
        t.Library.Scan(t.PathOf("card"));
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-1));   // changed, so it has to be read again

        SourceCheck check;
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))   // locked by another program
            check = t.Reopen().RecheckSources();

        Assert.Equal((0, 1), (check.CopiesGone, check.UnreadableFiles));
        Assert.Equal(1, t.Library.Totals().Copies);
    }

    [Fact]
    public void A_source_that_is_not_connected_is_reported_and_its_copies_are_kept()
    {
        t.Photo("card/1.CR3", "2025-08-12 10:00:00");
        t.Photo("card_2/1.CR3", "2025-08-13 10:00:00");
        t.Photo("card_2/2.CR3", "2025-08-13 10:00:01");
        t.Library.Scan(t.PathOf("card"));
        t.Library.Scan(t.PathOf("card_2"));
        var sessionsBefore = ListedSessions();

        Directory.Move(t.PathOf("card_2"), t.PathOf("drawer"));   // the card is taken out of the reader
        var check = t.Reopen().RecheckSources();

        Assert.Equal(new[] { t.PathOf("card_2") }, check.NotConnected.Select(s => s.Path));
        Assert.Equal((0, 0), (check.NewCopies, check.CopiesGone));
        Assert.Equal(3, t.Library.Totals().Copies);
        Assert.Equal(sessionsBefore, ListedSessions());

        Directory.Move(t.PathOf("drawer"), t.PathOf("card_2"));   // and put back
        var again = t.Library.RecheckSources();

        Assert.Empty(again.NotConnected);
        Assert.Equal((0, 0), (again.NewCopies, again.CopiesGone));
        Assert.Equal(3, t.Library.Totals().Copies);
    }

    [Fact]
    public void A_source_folder_deleted_from_a_drive_that_is_connected_is_gone_not_not_connected()
    {
        t.Drive("disk");
        t.Photo("disk/1.CR3", "2025-08-12 10:00:00");
        t.Photo("disk/sorted/2.CR3", "2025-08-12 11:00:00");
        t.Photo("disk/sorted/3.CR3", "2025-08-12 12:00:00");
        t.Library.Scan(t.PathOf("disk"));
        t.Library.Scan(t.PathOf("disk/sorted"));

        Directory.Delete(t.PathOf("disk/sorted"), recursive: true);
        var check = t.Reopen().RecheckSources();

        Assert.Empty(check.NotConnected);
        Assert.Equal(2, check.CopiesGone);
        Assert.Equal(1, t.Library.Totals().Copies);
        Assert.Equal(new[] { Row(2025, 8, 12, 3) }, ListedSessions());   // the Photos stay
    }

    [Fact]
    public void A_source_on_a_drive_that_is_not_there_or_not_ready_is_not_connected()
    {
        t.Drive("usb");
        t.Drive("card", memoryCard: true);
        t.Photo("usb/photos/1.CR3", "2025-08-12 10:00:00");
        t.Photo("card/DCIM/2.CR3", "2025-08-12 11:00:00");
        t.Library.Scan(t.PathOf("usb/photos"));
        t.Library.Scan(t.PathOf("card/DCIM"));

        Directory.Move(t.PathOf("usb"), t.PathOf("drawer"));   // the disk is unplugged
        t.Drives.Undeclare(t.PathOf("usb"));
        Directory.Delete(t.PathOf("card/DCIM"), recursive: true);   // another card is in the reader
        var check = t.Reopen().RecheckSources();

        Assert.Equal(new[] { t.PathOf("usb/photos"), t.PathOf("card/DCIM") }, check.NotConnected.Select(s => s.Path));
        Assert.Equal(0, check.CopiesGone);
        Assert.Equal(2, t.Library.Totals().Copies);
    }

    [Fact]
    public void A_photo_whose_files_are_all_gone_still_counts_but_hides_no_duplicate()
    {
        var a = t.Photo("card/1.CR3", "2025-08-12 10:00:00");
        File.Copy(a, t.PathOf("card/1-copy.CR3"));
        var b = t.Photo("card/2.CR3", "2025-08-12 11:00:00");
        File.Copy(b, t.PathOf("card/2-copy.CR3"));
        t.Photo("card/3.CR3", "2025-08-13 09:00:00");
        t.Library.Scan(t.PathOf("card"));
        Assert.Equal(new LibraryTotals(Photos: 3, Sessions: 2, Copies: 5, DuplicatesHidden: 2), t.Library.Totals());

        File.Delete(b);
        File.Delete(t.PathOf("card/2-copy.CR3"));
        t.Reopen().RecheckSources();

        Assert.Equal(new LibraryTotals(Photos: 3, Sessions: 2, Copies: 3, DuplicatesHidden: 1), t.Library.Totals());
    }

    [Fact]
    public void A_cancelled_check_drops_no_copy()
    {
        t.Photo("card/1.CR3", "2025-08-12 10:00:00");
        t.Photo("card/2.CR3", "2025-08-12 11:00:00");
        t.Library.Scan(t.PathOf("card"));
        File.Delete(t.PathOf("card/1.CR3"));

        Assert.ThrowsAny<OperationCanceledException>(() => t.Reopen().RecheckSources(new CancellationToken(canceled: true)));

        Assert.Equal(2, t.Library.Totals().Copies);
        Assert.Null(t.Library.LastSourceCheck());
    }

    [Fact]
    public void Nothing_watches_the_disk_after_the_check_on_start()
    {
        t.Photo("card/1.CR3", "2025-08-12 10:00:00");
        t.Library.Scan(t.PathOf("card"));
        t.Reopen().RecheckSources();

        t.Photo("card/2.CR3", "2025-08-12 11:00:00");
        File.Delete(t.PathOf("card/1.CR3"));

        Assert.Equal(new[] { Row(2025, 8, 12, 1) }, ListedSessions());
        Assert.Equal(1, t.Library.Totals().Copies);
        var next = t.Reopen().RecheckSources();
        Assert.Equal((1, 1), (next.NewCopies, next.CopiesGone));
        Assert.Equal(new[] { Row(2025, 8, 12, 2) }, ListedSessions());
    }

    [Fact]
    public void When_the_sources_were_last_checked_and_what_was_found_is_remembered()
    {
        Assert.Null(t.Library.LastSourceCheck());
        t.Photo("card/1.CR3", "2025-08-12 10:00:00");
        t.Photo("other/1.CR3", "2025-08-12 11:00:00");
        t.Library.Scan(t.PathOf("card"));
        t.Library.Scan(t.PathOf("other"));
        t.Photo("card/2.CR3", "2025-08-12 12:00:00");
        Directory.Move(t.PathOf("other"), t.PathOf("drawer"));
        var before = DateTime.UtcNow;

        var check = t.Reopen().RecheckSources();
        var remembered = t.Reopen().LastSourceCheck();

        Assert.NotNull(remembered);
        Assert.InRange(check.CheckedAtUtc, before, DateTime.UtcNow);
        Assert.Equal(DateTimeKind.Utc, remembered.CheckedAtUtc.Kind);
        Assert.Equal(
            (check.CheckedAtUtc, 1, 1, 0, 0),
            (remembered.CheckedAtUtc, remembered.NewCopies, remembered.NewPhotos, remembered.CopiesGone, remembered.UnreadableFiles));
        Assert.Equal(new[] { t.PathOf("other") }, remembered.NotConnected.Select(s => s.Path));
    }

    [Fact]
    public void Copies_in_several_sources_are_one_photo_and_the_rest_are_duplicates_hidden()
    {
        var original = t.Photo("card/IMG_0001.CR3", "2025-08-12 10:00:00");
        Directory.CreateDirectory(t.PathOf("backup"));
        File.Copy(original, t.PathOf("backup/2025-08-12 trail.CR3"));
        t.Library.Scan(t.PathOf("card"));
        t.Library.Scan(t.PathOf("backup"));

        Assert.Equal(new[] { Row(2025, 8, 12, 1) }, ListedSessions());
        Assert.Equal(new LibraryTotals(Photos: 1, Sessions: 1, Copies: 2, DuplicatesHidden: 1), t.Library.Totals());
    }
}
