using PhotoOrganizer.Core;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>The first run: choose the Output folder once, choose where to look, scan with progress and Cancel.</summary>
public class FirstRunTests : IDisposable
{
    readonly TempLibrary t = new();

    public void Dispose() => t.Dispose();

    [Fact]
    public void The_output_folder_is_chosen_once_and_remembered()
    {
        Assert.Null(t.Library.OutputFolder);

        t.Library.SetOutputFolder(t.PathOf("To develop") + Path.DirectorySeparatorChar);

        Assert.Equal(t.PathOf("To develop"), t.Reopen().OutputFolder);
    }

    (DateOnly Date, int Photos)[] ListedSessions() => t.Library.ListSessions().Select(s => (s.Date, s.PhotoCount)).ToArray();

    static (DateOnly Date, int Photos) Row(int y, int m, int d, int photos) => (new DateOnly(y, m, d), photos);

    /// <summary>A drive holding one Photo in each folder the scan skips by default, and two it does not.</summary>
    string DriveWithSystemFolders()
    {
        var disk = t.Drive("disk");
        t.Photo("disk/$RECYCLE.BIN/S-1-5-21/$R1.CR3", "2025-08-01 10:00:00");
        t.Photo("disk/Windows/Temp/a.CR3", "2025-08-02 10:00:00");
        t.Photo("disk/Program Files/App/b.CR3", "2025-08-03 10:00:00");
        t.Photo("disk/Program Files (x86)/App/c.CR3", "2025-08-04 10:00:00");
        t.Photo("disk/Users/alex/AppData/Local/Temp/d.CR3", "2025-08-05 10:00:00");
        t.Photo("disk/Photos/IMG_0001.CR3", "2025-08-12 10:00:00");
        t.Photo("disk/Photos/Windows/IMG_0002.CR3", "2025-08-13 10:00:00");   // photos of windows, not the Windows folder
        t.Library.AddSource(disk);
        return disk;
    }

    [Fact]
    public void A_scan_skips_the_recycle_bin_windows_program_files_and_appdata_by_default()
    {
        DriveWithSystemFolders();

        var result = t.Library.RecheckSources();

        Assert.Equal(2, result.NewPhotos);
        Assert.Equal(new[] { Row(2025, 8, 13, 1), Row(2025, 8, 12, 1) }, ListedSessions());
        Assert.All(Enum.GetValues<SkippedFolder>(), f => Assert.True(t.Library.IsSkipped(f)));
    }

    [Fact]
    public void Each_skipped_folder_can_be_turned_off_and_that_is_remembered()
    {
        DriveWithSystemFolders();

        t.Library.SetSkipped(SkippedFolder.RecycleBin, false);
        t.Library.SetSkipped(SkippedFolder.AppData, false);
        t.Reopen().RecheckSources();

        Assert.False(t.Library.IsSkipped(SkippedFolder.RecycleBin));
        Assert.True(t.Library.IsSkipped(SkippedFolder.Windows));
        Assert.Equal(new[] { Row(2025, 8, 13, 1), Row(2025, 8, 12, 1), Row(2025, 8, 5, 1), Row(2025, 8, 1, 1) }, ListedSessions());
    }

    [Fact]
    public void A_skipped_folder_chosen_as_a_source_itself_is_scanned()
    {
        DriveWithSystemFolders();
        t.Library.AddSource(t.PathOf("disk/Program Files/App"));
        t.Library.RemoveSource(t.PathOf("disk"));

        t.Library.RecheckSources();

        Assert.Equal(new[] { Row(2025, 8, 3, 1) }, ListedSessions());
    }

    [Fact]
    public void A_photo_first_met_in_the_output_folder_is_not_offered_for_review()
    {
        t.Library.SetOutputFolder(t.PathOf("disk/To develop"));
        t.Photo("disk/To develop/2025-08-12 Free Trail/IMG_0001.CR3", "2025-08-12 10:00:00");
        var both = t.Photo("disk/To develop/2025-08-12 Free Trail/IMG_0002.CR3", "2025-08-12 10:00:01");
        Directory.CreateDirectory(t.PathOf("disk/Card"));
        File.Copy(both, t.PathOf("disk/Card/IMG_0002.CR3"));                       // met in the same scan elsewhere too
        t.Photo("disk/To develop 2/IMG_0003.CR3", "2025-08-13 10:00:00");          // a sibling folder, not the Output folder
        t.Library.AddSource(t.PathOf("disk"));

        t.Library.RecheckSources();

        Assert.Equal(new[] { Row(2025, 8, 13, 1) }, ListedSessions());
    }

    [Fact]
    public void A_photo_first_met_in_the_output_folder_stays_out_of_review_when_found_elsewhere_later()
    {
        t.Library.SetOutputFolder(t.PathOf("out"));
        var kept = t.Photo("out/IMG_0001.CR3", "2025-08-12 10:00:00");
        t.Library.Scan(t.PathOf("out"));

        Directory.CreateDirectory(t.PathOf("card"));
        File.Copy(kept, t.PathOf("card/IMG_0001.CR3"));
        t.Library.Scan(t.PathOf("card"));

        Assert.Empty(ListedSessions());
    }

    [Fact]
    public void A_known_photo_stays_offered_when_a_copy_turns_up_in_the_output_folder()
    {
        t.Library.SetOutputFolder(t.PathOf("out"));
        var photo = t.Photo("card/IMG_0001.CR3", "2025-08-12 10:00:00");
        t.Library.Scan(t.PathOf("card"));

        Directory.CreateDirectory(t.PathOf("out"));
        File.Copy(photo, t.PathOf("out/IMG_0001.CR3"));
        t.Library.Scan(t.PathOf("out"));

        Assert.Equal(new[] { Row(2025, 8, 12, 1) }, ListedSessions());
    }

    /// <summary>Records progress as it is reported, on the scanning thread (unlike <see cref="Progress{T}"/>, which posts it later).</summary>
    sealed class RecordedProgress(Action<ScanProgress>? onReport = null) : IProgress<ScanProgress>
    {
        public List<ScanProgress> Reports { get; } = [];

        public void Report(ScanProgress value)
        {
            Reports.Add(value);
            onReport?.Invoke(value);
        }
    }

    [Fact]
    public void A_running_scan_tells_the_files_found_and_the_folder_being_read()
    {
        t.Photo("disk/A/1.CR3", "2025-08-10 10:00:00");
        t.Photo("disk/B/2.CR3", "2025-08-11 10:00:00");
        t.Photo("disk/B/3.CR3", "2025-08-11 10:00:01");
        t.Library.AddSource(t.PathOf("disk"));
        var progress = new RecordedProgress();

        t.Library.RecheckSources(progress);

        Assert.Contains(progress.Reports, r => r.Folder == t.PathOf("disk/A"));
        Assert.Contains(progress.Reports, r => r.Folder == t.PathOf("disk/B"));
        Assert.Equal(3, progress.Reports[^1].FilesFound);
    }

    [Fact]
    public void A_cancelled_scan_keeps_what_it_found_and_a_later_scan_finds_the_rest()
    {
        t.Photo("disk/A/1.CR3", "2025-08-10 10:00:00");
        t.Photo("disk/B/2.CR3", "2025-08-11 10:00:00");
        t.Photo("disk/C/3.CR3", "2025-08-12 10:00:00");
        t.Library.AddSource(t.PathOf("disk"));
        using var cancel = new CancellationTokenSource();
        var cancelOnB = new RecordedProgress(r => { if (r.Folder == t.PathOf("disk/B")) cancel.Cancel(); });

        Assert.ThrowsAny<OperationCanceledException>(() => t.Library.RecheckSources(cancelOnB, cancel.Token));

        Assert.Equal(new[] { Row(2025, 8, 10, 1) }, ListedSessions());
        var full = t.Reopen().RecheckSources();
        Assert.Equal(2, full.NewPhotos);
        Assert.Equal(new[] { Row(2025, 8, 12, 1), Row(2025, 8, 11, 1), Row(2025, 8, 10, 1) }, ListedSessions());
    }

    [Fact]
    public void A_folder_chosen_inside_a_chosen_drive_is_read_once()
    {
        var disk = t.Drive("disk");
        t.Photo("disk/Photos/1.CR3", "2025-08-12 10:00:00");
        t.Library.AddSource(disk);
        t.Library.AddSource(t.PathOf("disk/Photos"));
        t.Library.AddSource(t.PathOf("disk/Photos"));
        var progress = new RecordedProgress();

        t.Library.RecheckSources(progress);

        Assert.Equal(1, progress.Reports[^1].FilesFound);
        Assert.Equal(new[] { disk, t.PathOf("disk/Photos") }, t.Library.ListSources().Select(s => s.Path));
    }

    [Fact]
    public void A_source_inside_a_skipped_folder_keeps_its_files_when_its_drive_is_scanned_again()
    {
        DriveWithSystemFolders();
        t.Library.AddSource(t.PathOf("disk/Program Files/App"));

        t.Library.RecheckSources();
        var again = t.Library.RecheckSources();

        Assert.Equal(0, again.CopiesGone);
        Assert.Equal(new[] { Row(2025, 8, 13, 1), Row(2025, 8, 12, 1), Row(2025, 8, 3, 1) }, ListedSessions());
    }

    [Fact]
    public void A_memory_card_is_scanned_like_any_other_source()
    {
        var card = t.Drive("card", memoryCard: true);
        var disk = t.Drive("disk");
        t.Photo("card/DCIM/100EOSR5/IMG_0001.CR3", "2025-08-13 10:00:00");
        t.Photo("disk/Photos/IMG_0002.CR3", "2025-08-12 10:00:00");
        t.Library.AddSource(card);
        t.Library.AddSource(disk);

        t.Library.RecheckSources();

        Assert.Equal(new[] { Row(2025, 8, 13, 1), Row(2025, 8, 12, 1) }, ListedSessions());
        Assert.Equal(new[] { (card, true), (disk, false) }, t.Reopen().ListSources().Select(s => (s.Path, s.IsMemoryCard)));
    }
}
