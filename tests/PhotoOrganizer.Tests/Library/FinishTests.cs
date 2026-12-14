using PhotoOrganizer.Core;
using PhotoOrganizer.Core.Finish;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Core.Sessions;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>
/// Finish through the library: the plan the summary shows, and what copying it does on disk. Every file is copied
/// within the test's temporary folder tree.
/// </summary>
public class FinishTests : IDisposable
{
    readonly TempLibrary t = new();

    public FinishTests() => t.Library.SetOutputFolder(t.PathOf("out"));

    public void Dispose() => t.Dispose();

    string Output => t.PathOf("out");

    const string PartialSuffix = ".photoorganizer-partial";

    SessionSummary TheSession() => t.Library.ListSessions().Single();

    /// <summary>Scans everything under the photos root, then decides the Session's Photos in capture order.</summary>
    SessionSummary ScanAndDecide(params Decision[] decisions)
    {
        t.Library.Scan(t.PathOf("card"));
        var review = t.Library.OpenReview(TheSession().Id);
        foreach (var decision in decisions)
        {
            switch (decision)
            {
                case Decision.Kept: review.Keep(); break;
                case Decision.Rejected: review.Reject(); break;
                default: review.NextPhoto(); break;
            }
        }
        return TheSession();
    }

    [Fact]
    public void The_plan_copies_the_kept_photos_into_a_subfolder_named_after_the_session_and_writes_nothing()
    {
        t.Photo("card/065A0041.CR3", "2025-08-12 09:00:00");
        t.Photo("card/065A0042.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide(Decision.Kept, Decision.Kept);

        var plan = t.Library.PlanFinish(session.Id);

        Assert.Equal(Path.Combine(Output, "2025-08-12"), plan.Copy.Subfolder);
        Assert.Equal(["065A0041.CR3", "065A0042.CR3"], plan.Copy.Photos.Select(p => Path.GetFileName(p.File.To)).ToArray());
        Assert.All(plan.Copy.Photos, p => Assert.Equal(plan.Copy.Subfolder, Path.GetDirectoryName(p.File.To)));
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public void Finish_copies_the_kept_photos_into_the_subfolder_and_leaves_the_sources_as_they_were()
    {
        t.Photo("card/065A0041.CR3", "2025-08-12 09:00:00");
        t.Photo("card/065A0042.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide(Decision.Kept, Decision.Kept);
        var sourcesBefore = FileState.Under(t.PathOf("card"));

        var result = t.Library.Finish(t.Library.PlanFinish(session.Id));

        Assert.Equal(2, result.PhotosCopied);
        var subfolder = Path.Combine(Output, "2025-08-12");
        Assert.Equal(["065A0041.CR3", "065A0042.CR3"], FileNamesIn(subfolder));
        Assert.Equal(File.ReadAllBytes(t.PathOf("card/065A0041.CR3")), File.ReadAllBytes(Path.Combine(subfolder, "065A0041.CR3")));
        Assert.Equal(sourcesBefore, FileState.Under(t.PathOf("card")));
    }

    [Fact]
    public void The_files_copied_are_known_to_the_library_as_copies_in_the_output_folder()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        t.Photo("card/b.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide(Decision.Kept);
        var kept = t.Library.OpenReview(session.Id).Photos[0];
        var other = t.Library.OpenReview(session.Id).Photos[1];
        Assert.False(t.Library.IsCopiedToOutputFolder(kept.Id));

        t.Library.Finish(t.Library.PlanFinish(session.Id));

        Assert.True(t.Library.IsCopiedToOutputFolder(kept.Id));
        Assert.False(t.Library.IsCopiedToOutputFolder(other.Id));
        var copies = t.Reopen().OpenReview(session.Id).Photos[0].Copies.Select(c => c.Path).ToArray();
        Assert.Equal([t.PathOf("card/a.CR3"), Path.Combine(Output, "2025-08-12", "a.CR3")], copies);
    }

    [Fact]
    public void A_copy_in_the_output_folder_is_not_counted_as_a_hidden_duplicate()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        var twice = t.Photo("card/b.CR3", "2025-08-12 09:05:00");
        File.Copy(twice, t.PathOf("card/b-backup.CR3"));
        var session = ScanAndDecide(Decision.Kept, Decision.Kept);

        t.Library.Finish(t.Library.PlanFinish(session.Id));

        var totals = t.Library.Totals();
        Assert.Equal(2, totals.Photos);
        Assert.Equal(1, totals.DuplicatesHidden);
    }

    [Theory]
    [InlineData("out")]
    [InlineData("card/out")]
    public void A_copy_deleted_by_hand_from_the_output_folder_is_dropped_on_the_next_check_and_its_photo_unlocks(string output)
    {
        t.Library.SetOutputFolder(t.PathOf(output));
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        var session = ScanAndDecide(Decision.Kept);
        t.Library.Finish(t.Library.PlanFinish(session.Id));
        var photo = t.Library.OpenReview(session.Id).Photos[0].Id;
        Assert.True(t.Library.IsCopiedToOutputFolder(photo));

        File.Delete(t.PathOf(output + "/2025-08-12/a.CR3"));   // the photographer drops it after all
        var check = t.Reopen().RecheckSources();

        Assert.Equal(1, check.CopiesGone);
        Assert.False(t.Library.IsCopiedToOutputFolder(photo));
        Assert.False(t.Library.OpenReview(session.Id).IsCopied(0));
        Assert.Equal(SessionState.InReview, t.Library.SessionStates()[session.Id]);
        Assert.Single(t.Library.PlanFinish(session.Id).Copy.Photos);
    }

    [Fact]
    public void A_copy_in_an_output_folder_whose_drive_is_unplugged_is_kept()
    {
        t.Drive("usb");
        t.Library.SetOutputFolder(t.PathOf("usb/out"));
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        var session = ScanAndDecide(Decision.Kept);
        t.Library.Finish(t.Library.PlanFinish(session.Id));
        var photo = t.Library.OpenReview(session.Id).Photos[0].Id;

        Directory.Move(t.PathOf("usb"), t.PathOf("drawer"));
        t.Drives.Undeclare(t.PathOf("usb"));
        var check = t.Reopen().RecheckSources();

        Assert.Equal(0, check.CopiesGone);
        Assert.True(t.Library.IsCopiedToOutputFolder(photo));
    }

    [Fact]
    public void Sidecars_next_to_the_copy_travel_with_it()
    {
        t.Photo("card/065A0041.CR3", "2025-08-12 09:00:00");
        t.OtherFile("card/065A0041.xmp", "lightroom edits");
        t.OtherFile("card/065A0041.CR3.dop", "dxo edits");
        t.OtherFile("elsewhere/065A0041.xmp", "not next to the copy");
        t.Photo("card/065A0042.CR3", "2025-08-12 09:05:00");
        t.OtherFile("card/065A0042.xmp", "edits of a rejected photo");
        var session = ScanAndDecide(Decision.Kept, Decision.Rejected);

        var plan = t.Library.PlanFinish(session.Id);
        Assert.Equal(2, plan.Copy.SidecarCount);
        t.Library.Finish(plan);

        var subfolder = Path.Combine(Output, "2025-08-12");
        Assert.Equal(["065A0041.CR3", "065A0041.CR3.dop", "065A0041.xmp"], FileNamesIn(subfolder));
        Assert.Equal("dxo edits", File.ReadAllText(Path.Combine(subfolder, "065A0041.CR3.dop")));
        Assert.Equal("lightroom edits", File.ReadAllText(Path.Combine(subfolder, "065A0041.xmp")));
    }

    [Fact]
    public void Two_different_photos_with_the_same_file_name_both_arrive_the_second_with_a_suffix_and_so_does_its_sidecar()
    {
        var first = t.Photo("card/a/065A0041.CR3", "2025-08-12 09:00:00");
        var second = t.Photo("card/b/065A0041.CR3", "2025-08-12 09:05:00");
        t.OtherFile("card/b/065A0041.xmp", "edits of the second");
        var session = ScanAndDecide(Decision.Kept, Decision.Kept);

        var plan = t.Library.PlanFinish(session.Id);
        var renamed = Assert.Single(plan.Copy.Renamed);
        Assert.Equal("065A0041-2.CR3", Path.GetFileName(renamed.File.To));
        t.Library.Finish(plan);

        var subfolder = Path.Combine(Output, "2025-08-12");
        Assert.Equal(["065A0041-2.CR3", "065A0041-2.xmp", "065A0041.CR3"], FileNamesIn(subfolder));
        Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(Path.Combine(subfolder, "065A0041.CR3")));
        Assert.Equal(File.ReadAllBytes(second), File.ReadAllBytes(Path.Combine(subfolder, "065A0041-2.CR3")));
        Assert.Equal("edits of the second", File.ReadAllText(Path.Combine(subfolder, "065A0041-2.xmp")));
    }

    [Fact]
    public void A_different_file_already_in_the_subfolder_under_that_name_is_not_overwritten()
    {
        var subfolder = Path.Combine(Output, "2025-08-12");
        var other = t.Photo("out/2025-08-12/065A0041.CR3", "2024-01-01 10:00:00");
        t.OtherFile("out/2025-08-12/065A0041-2.xmp", "a stray sidecar");
        var otherBefore = FileState.Under(subfolder);
        t.Photo("card/065A0041.CR3", "2025-08-12 09:00:00");
        t.OtherFile("card/065A0041.xmp", "edits");
        var session = ScanAndDecide(Decision.Kept);

        t.Library.Finish(t.Library.PlanFinish(session.Id));

        Assert.Equal(["065A0041-2.xmp", "065A0041-3.CR3", "065A0041-3.xmp", "065A0041.CR3"], FileNamesIn(subfolder));
        Assert.Equal(File.ReadAllBytes(t.PathOf("card/065A0041.CR3")), File.ReadAllBytes(Path.Combine(subfolder, "065A0041-3.CR3")));
        Assert.Equal(otherBefore, FileState.Under(subfolder).Where(f => !f.Contains("-3.")).ToList());
    }

    [Fact]
    public void The_same_photo_already_in_the_subfolder_is_not_copied_again_but_becomes_known_as_its_copy()
    {
        var original = t.Photo("card/065A0041.CR3", "2025-08-12 09:00:00");
        var session = ScanAndDecide(Decision.Kept);
        var byHand = Path.Combine(Output, "2025-08-12", "065A0041.CR3");
        Directory.CreateDirectory(Path.GetDirectoryName(byHand)!);
        File.Copy(original, byHand);
        var photo = t.Library.OpenReview(session.Id).Photos[0].Id;

        var plan = t.Library.PlanFinish(session.Id);
        Assert.Empty(plan.Copy.Photos);
        Assert.Equal(1, plan.Copy.AlreadyCopied);
        t.Library.Finish(plan);

        Assert.Equal(["065A0041.CR3"], FileNamesIn(Path.GetDirectoryName(byHand)!));
        Assert.True(t.Library.IsCopiedToOutputFolder(photo));
    }

    [Fact]
    public void A_second_finish_copies_only_the_newly_kept_photos()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        t.Photo("card/b.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide(Decision.Kept);
        t.Library.Finish(t.Library.PlanFinish(session.Id));
        var subfolder = Path.Combine(Output, "2025-08-12");
        var firstCopy = FileState.Under(subfolder);
        var review = t.Library.OpenReview(session.Id);
        review.Keep();   // b, where the review was left

        var plan = t.Library.PlanFinish(session.Id);
        Assert.Equal(["b.CR3"], plan.Copy.Photos.Select(p => Path.GetFileName(p.File.To)).ToArray());
        Assert.Equal(1, plan.Copy.AlreadyCopied);
        var result = t.Library.Finish(plan);

        Assert.Equal(1, result.PhotosCopied);
        Assert.Equal(["a.CR3", "b.CR3"], FileNamesIn(subfolder));
        Assert.Contains(firstCopy.Single(), FileState.Under(subfolder));
    }

    [Fact]
    public void A_session_named_in_the_summary_and_planned_again_is_copied_into_the_subfolder_with_its_new_name()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        t.Photo("card/b.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide(Decision.Kept, Decision.Kept);
        Assert.Equal(Path.Combine(Output, "2025-08-12"), t.Library.PlanFinish(session.Id).Copy.Subfolder);

        t.Library.RenameSession(session.Id, "Free Trail");
        var plan = t.Library.PlanFinish(session.Id);
        var result = t.Library.Finish(plan);

        var subfolder = Path.Combine(Output, "2025-08-12 Free Trail");
        Assert.Equal("Free Trail", plan.Session.Name);
        Assert.Equal(subfolder, plan.Copy.Subfolder);
        Assert.All(plan.Copy.Photos, p => Assert.Equal(subfolder, Path.GetDirectoryName(p.File.To)));
        Assert.Equal(2, result.PhotosCopied);
        Assert.Equal(["a.CR3", "b.CR3"], FileNamesIn(subfolder));
        Assert.Equal([subfolder], Directory.GetDirectories(Output));
    }

    [Fact]
    public void After_a_session_already_finished_is_renamed_its_copied_photos_stay_and_only_newly_kept_ones_go_into_the_new_subfolder()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        t.Photo("card/b.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide(Decision.Kept);
        t.Library.Finish(t.Library.PlanFinish(session.Id));
        t.Library.OpenReview(session.Id).Keep();   // b, where the review was left

        t.Library.RenameSession(session.Id, "Free Trail");
        var plan = t.Library.PlanFinish(session.Id);
        t.Library.Finish(plan);

        Assert.Equal(1, plan.Copy.AlreadyCopied);
        Assert.Equal(["a.CR3"], FileNamesIn(Path.Combine(Output, "2025-08-12")));
        Assert.Equal(["b.CR3"], FileNamesIn(Path.Combine(Output, "2025-08-12 Free Trail")));
    }

    [Fact]
    public void A_finish_with_nothing_new_copies_nothing_and_says_so()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        var session = ScanAndDecide(Decision.Kept);
        t.Library.Finish(t.Library.PlanFinish(session.Id));
        var subfolder = Path.Combine(Output, "2025-08-12");
        var before = FileState.Under(subfolder);

        var plan = t.Library.PlanFinish(session.Id);
        Assert.True(plan.Copy.IsEmpty);
        Assert.Equal(1, plan.Copy.AlreadyCopied);
        var result = t.Library.Finish(plan);

        Assert.Equal(0, result.PhotosCopied);
        Assert.Equal(before, FileState.Under(subfolder));
    }

    [Fact]
    public void Undecided_and_rejected_photos_are_not_copied_and_not_changed()
    {
        t.Photo("card/kept.CR3", "2025-08-12 09:00:00");
        t.Photo("card/rejected.CR3", "2025-08-12 09:05:00");
        t.Photo("card/undecided.CR3", "2025-08-12 09:10:00");
        var session = ScanAndDecide(Decision.Kept, Decision.Rejected);
        var sourcesBefore = FileState.Under(t.PathOf("card"));

        var plan = t.Library.PlanFinish(session.Id);
        Assert.Equal(new DecisionCounts(1, 1, 1), plan.Counts);
        t.Library.Finish(plan);

        Assert.Equal(["kept.CR3"], FileNamesIn(Path.Combine(Output, "2025-08-12")));
        Assert.Equal(sourcesBefore, FileState.Under(t.PathOf("card")));
        var review = t.Reopen().OpenReview(session.Id);
        Assert.Equal([Decision.Kept, Decision.Rejected, Decision.Undecided], Enumerable.Range(0, 3).Select(review.DecisionOf).ToArray());
    }

    [Fact]
    public void An_interrupted_finish_is_not_recorded_as_done_and_the_next_one_completes_it()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        t.Photo("card/b.CR3", "2025-08-12 09:05:00");
        t.Photo("card/c.CR3", "2025-08-12 09:10:00");
        var session = ScanAndDecide(Decision.Kept, Decision.Kept, Decision.Kept);
        using var cancel = new CancellationTokenSource();
        var afterOnePhoto = new SyncProgress(p => { if (p.PhotosDone == 1) cancel.Cancel(); });

        Assert.ThrowsAny<OperationCanceledException>(() => t.Library.Finish(t.Library.PlanFinish(session.Id), afterOnePhoto, cancel.Token));

        var subfolder = Path.Combine(Output, "2025-08-12");
        Assert.Equal(["a.CR3"], FileNamesIn(subfolder));
        Assert.Null(t.Library.FinishedAt(session.Id));
        var rest = t.Reopen().PlanFinish(session.Id);
        Assert.Equal(["b.CR3", "c.CR3"], rest.Copy.Photos.Select(p => Path.GetFileName(p.File.To)).ToArray());
        t.Library.Finish(rest);
        Assert.Equal(["a.CR3", "b.CR3", "c.CR3"], FileNamesIn(subfolder));
        Assert.NotNull(t.Library.FinishedAt(session.Id));
    }

    [Fact]
    public void A_half_copied_file_left_by_a_crash_never_carries_a_camera_name_and_is_replaced_by_the_next_finish()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        var session = ScanAndDecide(Decision.Kept);
        var leftover = t.OtherFile("out/2025-08-12/a.CR3" + PartialSuffix, "half a file");

        t.Library.Finish(t.Library.PlanFinish(session.Id));

        Assert.Equal(["a.CR3"], FileNamesIn(Path.Combine(Output, "2025-08-12")));
        Assert.False(File.Exists(leftover));
        Assert.Equal(File.ReadAllBytes(t.PathOf("card/a.CR3")), File.ReadAllBytes(Path.Combine(Output, "2025-08-12", "a.CR3")));
    }

    [Fact]
    public void Finish_is_recorded_for_the_session_also_when_there_was_nothing_to_copy()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        var session = ScanAndDecide(Decision.Rejected);
        Assert.Null(t.Library.FinishedAt(session.Id));

        t.Library.Finish(t.Library.PlanFinish(session.Id));

        Assert.NotNull(t.Reopen().FinishedAt(session.Id));
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public void The_plan_counts_the_sidecars_and_the_free_space_left_after_the_copy()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        t.OtherFile("card/a.xmp", "12345");
        t.Photo("card/b.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide(Decision.Kept, Decision.Kept);
        t.Drives.FreeBytes = 1_000_000;
        long bytes = new FileInfo(t.PathOf("card/a.CR3")).Length + 5 + new FileInfo(t.PathOf("card/b.CR3")).Length;

        var plan = t.Library.PlanFinish(session.Id).Copy;

        Assert.Equal(bytes, plan.Bytes);
        Assert.Equal(1, plan.SidecarCount);
        Assert.Equal(1_000_000 - bytes, plan.FreeBytesAfter);
        Assert.True(plan.Fits);
        t.Drives.FreeBytes = 10;
        Assert.False(t.Library.PlanFinish(session.Id).Copy.Fits);
    }

    [Fact]
    public void A_kept_photo_whose_files_cannot_be_reached_is_named_in_the_plan_and_not_copied()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        var gone = t.Photo("card/b.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide(Decision.Kept, Decision.Kept);
        File.Move(gone, t.PathOf("aside.bin"));   // as if its card were not in the reader

        var plan = t.Library.PlanFinish(session.Id);

        Assert.Equal(["a.CR3"], plan.Copy.Photos.Select(p => Path.GetFileName(p.File.To)).ToArray());
        Assert.Equal("b.CR3", Assert.Single(plan.Copy.CannotCopy).FileName);
    }

    [Fact]
    public void Developed_photos_are_neither_counted_nor_copied()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        var developed = t.Photo("card/b.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide(Decision.Kept, Decision.Kept);
        Directory.CreateDirectory(t.PathOf("developed"));
        File.Copy(developed, t.PathOf("developed/b.CR3"));
        t.Library.Scan(t.PathOf("developed"));
        t.Library.SetDevelopedFolder(t.PathOf("developed"), true);

        var plan = t.Library.PlanFinish(session.Id);

        Assert.Equal(new DecisionCounts(1, 0, 0), plan.Counts);
        Assert.Equal(["a.CR3"], plan.Copy.Photos.Select(p => Path.GetFileName(p.File.To)).ToArray());
    }

    [Fact]
    public void A_sidecar_copied_just_before_an_interruption_is_not_copied_again_and_its_photo_keeps_the_name()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        t.OtherFile("card/a.xmp", "edits");
        var session = ScanAndDecide(Decision.Kept);
        t.OtherFile("out/2025-08-12/a.xmp", "edits");   // the Sidecar arrived, the Photo did not

        var plan = t.Library.PlanFinish(session.Id);
        Assert.Empty(Assert.Single(plan.Copy.Photos).Sidecars);
        t.Library.Finish(plan);

        Assert.Equal(["a.CR3", "a.xmp"], FileNamesIn(Path.Combine(Output, "2025-08-12")));
    }

    [Fact]
    public void A_renamed_session_is_copied_into_a_subfolder_with_its_new_name()
    {
        t.Photo("card/065A0041.CR3", "2025-08-12 09:00:00");
        var session = ScanAndDecide(Decision.Kept);

        t.Library.RenameSession(session.Id, "Free Trail");
        var plan = t.Library.PlanFinish(session.Id);
        t.Library.Finish(plan);

        var subfolder = Path.Combine(Output, "2025-08-12 Free Trail");
        Assert.Equal(subfolder, plan.Copy.Subfolder);
        Assert.Equal(["065A0041.CR3"], FileNamesIn(subfolder));
        Assert.Equal(["2025-08-12 Free Trail"], Directory.GetDirectories(Output).Select(d => Path.GetFileName(d)).ToArray()!);
    }

    [Fact]
    public void A_session_merged_after_finish_is_no_longer_finished_and_its_next_finish_copies_the_rest_into_the_merged_subfolder()
    {
        t.Photo("card/sat.CR3", "2025-08-03 10:00:00");
        t.Photo("card/sun.CR3", "2025-08-04 08:00:00");
        t.Library.Scan(t.PathOf("card"));
        var listed = t.Library.ListSessions();
        var (sunday, saturday) = (listed[0], listed[1]);
        t.Library.OpenReview(sunday.Id).Keep();
        t.Library.OpenReview(saturday.Id).Keep();
        t.Library.Finish(t.Library.PlanFinish(sunday.Id));
        Assert.NotNull(t.Library.FinishedAt(sunday.Id));
        Assert.False(Directory.Exists(Path.Combine(Output, "2025-08-03")));

        var merged = t.Library.MergeWithSessionBelow(sunday.Id)!;

        Assert.Equal(sunday.Id, merged.Id);
        Assert.Null(t.Reopen().FinishedAt(merged.Id));
        var plan = t.Library.PlanFinish(merged.Id);
        Assert.Equal(Path.Combine(Output, "2025-08-03"), plan.Copy.Subfolder);
        Assert.Equal(["sat.CR3"], plan.Copy.Photos.Select(p => Path.GetFileName(p.File.To)).ToArray());
        Assert.Equal(1, plan.Copy.AlreadyCopied);   // sun.CR3, already in the 2025-08-04 subfolder, is not copied again
        t.Library.Finish(plan);
        Assert.NotNull(t.Library.FinishedAt(merged.Id));
        Assert.Equal(["sat.CR3"], FileNamesIn(Path.Combine(Output, "2025-08-03")));
        Assert.Equal(["sun.CR3"], FileNamesIn(Path.Combine(Output, "2025-08-04")));
    }

    sealed class SyncProgress(Action<FinishProgress> report) : IProgress<FinishProgress>
    {
        public void Report(FinishProgress value) => report(value);
    }

    static string[] FileNamesIn(string folder) =>
        Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase).ToArray()!;

    [Fact]
    public void A_kept_photo_finish_copied_stays_in_the_review_marked_copied_and_its_decision_is_locked()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        t.Photo("card/b.CR3", "2025-08-12 09:00:00.2");
        t.Photo("card/c.CR3", "2025-08-12 09:00:00.4");
        var session = ScanAndDecide(Decision.Kept);
        t.Library.Finish(t.Library.PlanFinish(session.Id));

        var review = t.Library.OpenReview(session.Id);
        review.GoTo(0);
        review.Reject();
        review.GoTo(1);
        review.KeepThisRejectRest();

        t.Reopen();
        var again = t.Library.OpenReview(session.Id);
        Assert.Equal(3, again.Photos.Count);
        Assert.True(again.IsCopied(0));
        Assert.Equal([Decision.Kept, Decision.Kept, Decision.Rejected], Enumerable.Range(0, 3).Select(again.DecisionOf).ToArray());
    }
}
