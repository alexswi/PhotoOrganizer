using PhotoOrganizer.Core;
using PhotoOrganizer.Core.Display;
using PhotoOrganizer.Core.Finish;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>
/// Recycle, Del in the review (ADR 0003): the Photo is Rejected and, at once, its files that Clean-up would remove go to
/// the Recycle Bin, by Clean-up's own rules. Driven through <see cref="PhotoLibrary.OpenReview"/>, as the screen does;
/// files go to the test's recording stand-in, never the real Recycle Bin.
/// </summary>
public class RecycleTests : IDisposable
{
    readonly TempLibrary t = new();

    public RecycleTests() => t.Library.SetOutputFolder(t.PathOf("out"));

    public void Dispose() => t.Dispose();

    ReviewState OpenTheSession(params string[] folders)
    {
        foreach (var folder in folders.DefaultIfEmpty("disk")) t.Library.Scan(t.PathOf(folder));
        return t.Library.OpenReview(t.Library.ListSessions().Single().Id);
    }

    string CopyOf(string original, string relative)
    {
        var path = t.PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(original, path);
        return path;
    }

    static string[] Sorted(IEnumerable<string> paths) => paths.Order(StringComparer.OrdinalIgnoreCase).ToArray();

    [Fact]
    public void Del_rejects_the_photo_sends_every_copy_and_its_sidecars_to_the_recycle_bin_and_moves_on()
    {
        var first = t.Photo("disk/a/065A0041.CR3", "2025-08-12 09:00:00");
        var second = CopyOf(first, "disk/b/065A0041.CR3");
        var xmp = t.OtherFile("disk/a/065A0041.xmp", "lightroom edits");
        var next = t.Photo("disk/a/065A0042.CR3", "2025-08-12 09:05:00");
        var review = OpenTheSession();

        var result = review.Recycle();

        Assert.NotNull(result);
        Assert.True(result.EveryFileWent);
        Assert.Equal(Sorted([first, second]), Sorted(result.Recycled));
        Assert.Equal(1, result.SidecarsRecycled);
        Assert.Equal(Sorted([first, second, xmp]), Sorted(t.RecycleBin.Sent));
        Assert.Equal(Decision.Rejected, review.DecisionOf(0));
        Assert.True(review.IsRecycled(0));
        Assert.Empty(review.Photos[0].Copies);
        Assert.Equal(1, review.Current);
        Assert.True(File.Exists(next));
    }

    [Fact]
    public void Afterwards_the_library_remembers_the_photo_as_rejected_and_knows_its_copies_are_gone()
    {
        t.Photo("disk/065A0041.CR3", "2025-08-12 09:00:00");
        t.Photo("disk/065A0042.CR3", "2025-08-12 09:05:00");
        OpenTheSession().Recycle();

        var again = t.Reopen().OpenReview(t.Library.ListSessions().Single().Id);

        Assert.Equal(Decision.Rejected, again.DecisionOf(0));
        Assert.Null(again.Photos[0].FileName);
        Assert.Equal(1, again.Current);
        Assert.Equal(new DecisionCounts(0, 1, 1), again.Counts);
    }

    [Fact]
    public void Nothing_is_recycled_from_a_memory_card_and_the_result_says_why()
    {
        t.Drive("card", memoryCard: true);
        var onCard = t.Photo("card/DCIM/065A0041.CR3", "2025-08-12 09:00:00");
        var onDisk = CopyOf(onCard, "disk/065A0041.CR3");
        var review = OpenTheSession("card", "disk");

        var result = review.Recycle()!;

        Assert.Equal([onDisk], t.RecycleBin.Sent);
        Assert.True(File.Exists(onCard));
        Assert.False(result.EveryFileWent);
        var left = Assert.Single(result.LeftAlone);
        Assert.Equal((onCard, LeftAloneReason.MemoryCard), (left.Path, left.Reason));
        Assert.Equal([onCard], review.Photos[0].Copies.Select(c => c.Path));
    }

    [Fact]
    public void A_del_that_sent_nothing_is_undone_as_a_reject()
    {
        t.Drive("card", memoryCard: true);
        var onCard = t.Photo("card/065A0041.CR3", "2025-08-12 09:00:00");
        var review = OpenTheSession("card");

        Assert.Empty(review.Recycle()!.Recycled);
        review.Undo();

        Assert.Equal(Decision.Undecided, review.DecisionOf(0));
        Assert.True(File.Exists(onCard));
        Assert.Equal(Decision.Undecided, t.Reopen().OpenReview(t.Library.ListSessions().Single().Id).DecisionOf(0));
    }

    [Fact]
    public void A_recycled_file_restored_from_the_recycle_bin_comes_back_with_the_next_scan_rejected_and_can_be_kept()
    {
        var path = t.Photo("disk/065A0041.CR3", "2025-08-12 09:00:00");
        OpenTheSession().Recycle();
        var inBin = Assert.Single(Directory.GetFiles(Path.Combine(Path.GetDirectoryName(t.PhotosRoot)!, "recycle-bin")));
        File.Move(inBin, path);   // restored by the photographer

        t.Library.Scan(t.PathOf("disk"));
        var review = t.Library.OpenReview(t.Library.ListSessions().Single().Id);

        Assert.Equal([path], review.Photos[0].Copies.Select(c => c.Path));
        Assert.Equal(Decision.Rejected, review.DecisionOf(0));
        review.Keep();
        Assert.Equal(Decision.Kept, review.DecisionOf(0));
    }

    [Fact]
    public void Nothing_is_recycled_from_the_output_folder_and_a_developed_photo_is_not_offered()
    {
        t.Library.SetOutputFolder(t.PathOf("disk/out"));
        var raw = t.Photo("disk/raw/065A0041.CR3", "2025-08-12 09:00:00");
        var other = t.Photo("disk/raw/065A0042.CR3", "2025-08-12 09:05:00");
        t.Library.Scan(t.PathOf("disk"));   // first met in the Sources, so the Photos get a Session
        var inOutput = CopyOf(raw, "disk/out/old/065A0041.CR3");
        CopyOf(other, "disk/developed/065A0042.CR3");
        t.Library.SetDevelopedFolder(t.PathOf("disk/developed"), true);
        var review = OpenTheSession();
        Assert.Single(review.Photos);   // the Developed Photo is not offered at all

        var result = review.Recycle()!;

        Assert.Equal([raw], t.RecycleBin.Sent);
        Assert.True(File.Exists(inOutput));
        Assert.Equal(LeftAloneReason.OutputFolder, Assert.Single(result.LeftAlone).Reason);
    }

    [Fact]
    public void Copies_that_differ_from_each_other_all_stay_and_the_photo_is_still_rejected()
    {
        var a = SyntheticCr3.Write(t.PathOf("disk/a/065A0041.CR3"), new DateTime(2025, 8, 12, 9, 0, 0), padding: 400_000);
        var bytes = File.ReadAllBytes(a);
        bytes[bytes.Length / 2] ^= 0xFF;   // same fingerprint (first and last 64 KB), different content
        var b = t.PathOf("disk/b/065A0041.CR3");
        Directory.CreateDirectory(Path.GetDirectoryName(b)!);
        File.WriteAllBytes(b, bytes);
        var review = OpenTheSession();

        var result = review.Recycle()!;

        Assert.Empty(t.RecycleBin.Sent);
        Assert.Empty(result.Recycled);
        Assert.Equal(Sorted([a, b]), Sorted(result.NotRemoved.Select(n => n.Path)));
        Assert.Equal(Decision.Rejected, review.DecisionOf(0));
        Assert.False(review.IsRecycled(0));   // nothing went, so the mark can still be undone or changed
    }

    [Fact]
    public void A_file_changed_since_the_scan_stays_with_its_sidecar()
    {
        var path = t.Photo("disk/065A0041.CR3", "2025-08-12 09:00:00");
        var xmp = t.OtherFile("disk/065A0041.xmp", "lightroom edits");
        var review = OpenTheSession();
        var bytes = File.ReadAllBytes(path);
        bytes[^1] ^= 0xFF;
        File.WriteAllBytes(path, bytes);

        var result = review.Recycle()!;

        Assert.Empty(t.RecycleBin.Sent);
        Assert.Contains("changed", Assert.Single(result.NotRemoved).Reason);
        Assert.True(File.Exists(path));
        Assert.True(File.Exists(xmp));
    }

    [Fact]
    public void A_copy_on_a_drive_that_is_not_connected_holds_back_the_others_and_del_again_takes_them_later()
    {
        var here = t.Photo("disk/065A0041.CR3", "2025-08-12 09:00:00");
        var away = CopyOf(here, "usb/065A0041.CR3");
        var review = OpenTheSession("disk", "usb");
        Directory.Move(t.PathOf("usb"), t.PathOf("usb-unplugged"));

        var result = review.Recycle()!;
        Assert.Empty(t.RecycleBin.Sent);
        Assert.Equal([away], result.OutOfReach.Select(c => c.Path));

        Directory.Move(t.PathOf("usb-unplugged"), t.PathOf("usb"));
        review.GoTo(0);
        result = review.Recycle()!;

        Assert.True(result.EveryFileWent);
        Assert.Equal(Sorted([here, away]), Sorted(t.RecycleBin.Sent));
    }

    [Fact]
    public void A_kept_photo_copied_to_the_output_folder_is_left_untouched()
    {
        var kept = t.Photo("disk/065A0041.CR3", "2025-08-12 09:00:00");
        var review = OpenTheSession();
        review.Keep();
        var session = t.Library.ListSessions().Single();
        t.Library.Finish(t.Library.PlanFinish(session.Id));
        review = t.Library.OpenReview(session.Id);
        review.GoTo(0);

        Assert.Null(review.Recycle());
        Assert.Throws<RecycleRefusedException>(() => t.Library.RecyclePhoto(review.CurrentPhoto.Id));

        Assert.Empty(t.RecycleBin.Sent);
        Assert.True(File.Exists(kept));
        Assert.Equal(Decision.Kept, review.DecisionOf(0));
    }

    [Fact]
    public void Once_its_files_are_gone_no_key_brings_the_photo_back_undo_included()
    {
        t.Photo("disk/065A0041.CR3", "2025-08-12 09:00:00");
        t.Photo("disk/065A0042.CR3", "2025-08-12 09:00:00.1");
        var review = OpenTheSession();
        review.Keep();   // an earlier decision on the Photo, still in the undo history
        review.GoTo(0);
        review.Recycle();

        review.Undo();
        Assert.Equal(Decision.Rejected, review.DecisionOf(0));
        review.GoTo(0);
        review.Keep();
        Assert.Equal((Decision.Rejected, 0), (review.DecisionOf(0), review.Current));   // locked: does nothing, not even move on
        review.KeepThisRejectRest();

        Assert.Equal(new[] { Decision.Rejected, Decision.Undecided }, new[] { review.DecisionOf(0), review.DecisionOf(1) });
        Assert.Equal(Decision.Rejected,
            t.Reopen().OpenReview(t.Library.ListSessions().Single().Id).DecisionOf(0));
    }

    [Fact]
    public void A_photo_with_no_file_left_stays_locked_in_the_reviews_opened_later()
    {
        t.Photo("disk/065A0041.CR3", "2025-08-12 09:00:00");
        t.Photo("disk/065A0042.CR3", "2025-08-12 09:00:00.1");
        OpenTheSession().Recycle();

        // A fresh review, as after a split, a Finish or leaving the review.
        var review = t.Library.OpenReview(t.Library.ListSessions().Single().Id);
        review.GoTo(0);
        Assert.True(review.HasNoFileLeft(0));
        Assert.False(review.IsRecycled(0));
        review.Keep();
        review.KeepThisRejectRest();

        Assert.Equal(new[] { Decision.Rejected, Decision.Undecided }, new[] { review.DecisionOf(0), review.DecisionOf(1) });
        Assert.Equal(0, review.Current);
    }

    [Fact]
    public void A_library_opened_without_a_recycle_bin_recycles_nothing_but_the_photo_is_rejected()
    {
        var path = t.Photo("disk/065A0041.CR3", "2025-08-12 09:00:00");
        t.Photo("disk/065A0042.CR3", "2025-08-12 09:00:00.1");
        t.Library.Scan(t.PathOf("disk"));
        t.Library.Dispose();
        using var library = PhotoLibrary.Open(t.DataDirectory, t.Drives);
        var review = library.OpenReview(library.ListSessions().Single().Id);

        var result = review.Recycle()!;

        Assert.Empty(result.Recycled);
        Assert.Contains("without a Recycle Bin", result.Failure);
        Assert.Contains("nothing was sent", RecycleNote.Of("065A0041.CR3", result));
        Assert.True(File.Exists(path));
        Assert.Equal(Decision.Rejected, review.DecisionOf(0));
        Assert.False(review.IsRecycled(0));
        Assert.Equal(1, review.Current);   // moves on, as F4 does
        Assert.Equal(Decision.Rejected, library.OpenReview(library.ListSessions().Single().Id).DecisionOf(0));
        review.Undo();   // nothing went, so it was only a reject
        Assert.Equal(Decision.Undecided, review.DecisionOf(0));
        t.Reopen();
    }

    [Fact]
    public void A_file_that_cannot_be_sent_to_the_recycle_bin_stays_known()
    {
        var path = t.Photo("disk/065A0041.CR3", "2025-08-12 09:00:00");
        var review = OpenTheSession();
        t.RecycleBin.FailOn = "065A0041.CR3";

        var result = review.Recycle()!;

        Assert.Equal(path, Assert.Single(result.NotRemoved).Path);
        Assert.True(File.Exists(path));
        Assert.Equal([path], review.Photos[0].Copies.Select(c => c.Path));
    }

    [Fact]
    public void A_copy_outside_the_sources_stays_and_the_others_go_once_they_match_it()
    {
        var a = t.Photo("disk/a/065A0041.CR3", "2025-08-12 09:00:00");
        var b = CopyOf(a, "disk/b/065A0041.CR3");
        var review = OpenTheSession("disk/a", "disk/b");
        t.Library.RemoveSource(t.PathOf("disk/b"));

        var result = review.Recycle()!;

        Assert.Equal([a], t.RecycleBin.Sent);
        Assert.True(File.Exists(b));
        var left = Assert.Single(result.LeftAlone);
        Assert.Equal((b, LeftAloneReason.OutsideSources), (left.Path, left.Reason));
        Assert.Contains("outside the Sources", RecycleNote.Of("065A0041.CR3", result));
    }

    [Fact]
    public void A_copy_outside_the_sources_that_differs_holds_back_the_others()
    {
        var a = SyntheticCr3.Write(t.PathOf("disk/a/065A0041.CR3"), new DateTime(2025, 8, 12, 9, 0, 0), padding: 400_000);
        var bytes = File.ReadAllBytes(a);
        bytes[bytes.Length / 2] ^= 0xFF;   // same fingerprint, different content
        var b = t.PathOf("disk/b/065A0041.CR3");
        Directory.CreateDirectory(Path.GetDirectoryName(b)!);
        File.WriteAllBytes(b, bytes);
        var review = OpenTheSession("disk/a", "disk/b");
        t.Library.RemoveSource(t.PathOf("disk/b"));

        var result = review.Recycle()!;

        Assert.Empty(t.RecycleBin.Sent);
        Assert.Equal(LeftAloneReason.OutsideSources, Assert.Single(result.LeftAlone).Reason);
        Assert.Equal([a], result.NotRemoved.Select(n => n.Path));
    }

    [Fact]
    public void A_photo_that_became_developed_while_the_review_was_open_is_refused_and_left_as_it_was()
    {
        var raw = t.Photo("disk/raw/065A0041.CR3", "2025-08-12 09:00:00");
        CopyOf(raw, "disk/developed/065A0041.CR3");
        var review = OpenTheSession();
        review.Keep();
        review.GoTo(0);
        t.Library.SetDevelopedFolder(t.PathOf("disk/developed"), true);

        Assert.Null(review.Recycle());
        Assert.Throws<RecycleRefusedException>(() => t.Library.RecyclePhoto(review.CurrentPhoto.Id));

        Assert.Empty(t.RecycleBin.Sent);
        Assert.Equal(Decision.Kept, review.DecisionOf(0));
        t.Library.SetDevelopedFolder(t.PathOf("disk/developed"), false);
        Assert.Equal(Decision.Kept, t.Library.OpenReview(t.Library.ListSessions().Single().Id).DecisionOf(0));
    }

    [Fact]
    public void When_only_some_files_go_the_photo_is_locked_with_the_rest_and_del_again_sends_them()
    {
        var first = t.Photo("disk/a/065A0041.CR3", "2025-08-12 09:00:00");
        var second = CopyOf(first, "disk/b/065A0041.CR3");
        var review = OpenTheSession("disk/a", "disk/b");   // in this order, so the Copy in a is tried first
        review.Keep();
        review.GoTo(0);
        t.RecycleBin.FailOn = @"b\065A0041.CR3";

        var result = review.Recycle()!;

        Assert.Equal([first], result.Recycled);
        Assert.Equal(second, Assert.Single(result.NotRemoved).Path);
        Assert.False(result.EveryFileWent);
        Assert.True(review.IsRecycled(0));
        Assert.Equal([second], review.Photos[0].Copies.Select(c => c.Path));
        review.Undo();   // the earlier Keep: the Photo is locked now
        Assert.Equal(Decision.Rejected, review.DecisionOf(0));

        t.RecycleBin.FailOn = null;
        review.GoTo(0);
        result = review.Recycle()!;

        Assert.Equal([second], result.Recycled);
        Assert.Empty(review.Photos[0].Copies);
        Assert.Equal(Sorted([first, second]), Sorted(t.RecycleBin.Sent));
    }

    [Fact]
    public void A_fault_after_a_file_went_still_reports_it_and_locks_the_photo()
    {
        var first = t.Photo("disk/a/065A0041.CR3", "2025-08-12 09:00:00");
        var second = CopyOf(first, "disk/b/065A0041.CR3");
        t.Photo("disk/a/065A0042.CR3", "2025-08-12 09:05:00");
        var review = OpenTheSession("disk/a", "disk/b");   // in this order, so the Copy in a is tried first
        t.RecycleBin.StopOn = @"b\065A0041.CR3";

        var result = review.Recycle()!;

        Assert.Equal([first], result.Recycled);
        Assert.Equal("The shell stopped.", result.Failure);
        Assert.True(review.IsRecycled(0));
        Assert.Equal([second], review.Photos[0].Copies.Select(c => c.Path));
        Assert.Equal(1, review.Current);
        var note = RecycleNote.Of("065A0041.CR3", result);
        Assert.Contains("065A0041.CR3 was sent to the Recycle Bin.", note);
        Assert.Contains("Then something failed", note);
        review.Undo();
        Assert.Equal(Decision.Rejected, review.DecisionOf(0));
        var again = t.Reopen().OpenReview(t.Library.ListSessions().Single().Id);
        Assert.Equal([second], again.Photos[0].Copies.Select(c => c.Path));   // the library forgot the Copy that went
        Assert.Equal(Decision.Rejected, again.DecisionOf(0));
    }
}
