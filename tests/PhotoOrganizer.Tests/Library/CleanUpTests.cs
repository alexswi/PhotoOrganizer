using PhotoOrganizer.Core;
using PhotoOrganizer.Core.Finish;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>
/// Clean-up through the library: the part of the Finish plan that says which files would be removed and which are left
/// alone, and what carrying it out does on disk. Files "sent to the Recycle Bin" go to the test's recording stand-in,
/// which moves them aside inside the test's temporary tree.
/// </summary>
public class CleanUpTests : IDisposable
{
    readonly TempLibrary t = new();

    public CleanUpTests() => t.Library.SetOutputFolder(t.PathOf("out"));

    public void Dispose() => t.Dispose();

    string Output => t.PathOf("out");

    SessionSummary TheSession() => t.Library.ListSessions().Single();

    /// <summary>Scans <paramref name="folders"/> (default: "disk"), then decides the Session's Photos in capture order.</summary>
    SessionSummary ScanAndDecide(Decision[] decisions, params string[] folders)
    {
        foreach (var folder in folders.DefaultIfEmpty("disk")) t.Library.Scan(t.PathOf(folder));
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

    /// <summary>Copies the Kept Photos (Finish's first question), then works out the plan again, as the summary does.</summary>
    FinishPlan FinishThenPlan(SessionSummary session)
    {
        t.Library.Finish(t.Library.PlanFinish(session.Id));
        return t.Library.PlanFinish(session.Id);
    }

    /// <summary>A second Copy of the Photo in <paramref name="original"/>, byte for byte, at <paramref name="relative"/>.</summary>
    string CopyOf(string original, string relative)
    {
        var path = t.PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(original, path);
        return path;
    }

    /// <summary>
    /// A file with the same size and content fingerprint as <paramref name="original"/> (ADR 0002: the first and last
    /// 64 KB) that differs in one byte in the middle: the scan takes it for another Copy of the same Photo.
    /// </summary>
    string LookalikeOf(string original, string relative)
    {
        var bytes = File.ReadAllBytes(original);
        Assert.True(bytes.Length > 3 * 64 * 1024, "the original must be large enough to differ outside the fingerprint");
        bytes[bytes.Length / 2] ^= 0xFF;
        var path = t.PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>A CR3 file larger than its content fingerprint, so a lookalike can differ from it.</summary>
    string LargePhoto(string relative, string captureTime) =>
        SyntheticCr3.Write(t.PathOf(relative), DateTime.Parse(captureTime, System.Globalization.CultureInfo.InvariantCulture), padding: 400_000);

    static string[] Paths(IEnumerable<FileToRemove> files) => files.Select(f => f.Path).Order(StringComparer.OrdinalIgnoreCase).ToArray();

    [Fact]
    public void Every_copy_of_a_rejected_photo_goes_to_the_recycle_bin()
    {
        var first = t.Photo("disk/a/065A0041.CR3", "2025-08-12 09:00:00");
        var second = CopyOf(first, "disk/b/065A0041 (2).CR3");
        var session = ScanAndDecide([Decision.Rejected]);

        var plan = FinishThenPlan(session);
        Assert.Equal([first, second], Paths(plan.CleanUp.Files));
        var result = t.Library.CleanUp(plan);

        Assert.Equal(2, result.FilesRemoved);
        Assert.Equal([first, second], t.RecycleBin.Sent.Order(StringComparer.OrdinalIgnoreCase).ToArray());
        Assert.False(File.Exists(first));
        Assert.False(File.Exists(second));
    }

    [Fact]
    public void The_source_copies_of_a_kept_photo_go_once_they_match_its_copy_in_the_output_folder_which_stays()
    {
        var first = t.Photo("disk/a/065A0041.CR3", "2025-08-12 09:00:00");
        var second = CopyOf(first, "disk/b/065A0041.CR3");
        var session = ScanAndDecide([Decision.Kept]);
        var inOutput = Path.Combine(Output, "2025-08-12", "065A0041.CR3");

        var plan = FinishThenPlan(session);
        var photo = Assert.Single(plan.CleanUp.Photos);
        Assert.Equal([inOutput], photo.CompareWith);
        Assert.Equal([first, second], Paths(plan.CleanUp.KeptFiles));
        t.Library.CleanUp(plan);

        Assert.Equal([first, second], t.RecycleBin.Sent.Order(StringComparer.OrdinalIgnoreCase).ToArray());
        Assert.True(File.Exists(inOutput));
        Assert.Equal(LeftAloneReason.OutputFolder, Assert.Single(plan.CleanUp.LeftAlone).Reason);
    }

    [Fact]
    public void A_source_copy_of_a_kept_photo_that_differs_from_its_copy_in_the_output_folder_stays_and_is_reported()
    {
        var a = LargePhoto("disk/a/065A0041.CR3", "2025-08-12 09:00:00");
        var b = LookalikeOf(a, "disk/b/065A0041.CR3");
        var session = ScanAndDecide([Decision.Kept]);
        var plan = FinishThenPlan(session);
        Assert.Equal([a, b], Paths(plan.CleanUp.KeptFiles));   // one Photo to the library, on a fingerprint match
        var inOutput = Assert.Single(Assert.Single(plan.CleanUp.Photos).CompareWith);
        var (matching, differing) = File.ReadAllBytes(inOutput).AsSpan().SequenceEqual(File.ReadAllBytes(a)) ? (a, b) : (b, a);

        var result = t.Library.CleanUp(plan);

        Assert.Equal([matching], t.RecycleBin.Sent);
        Assert.True(File.Exists(differing));
        Assert.Equal(differing, Assert.Single(result.NotRemoved).Path);
        Assert.Equal(1, result.FilesRemoved);
    }

    [Fact]
    public void Copies_of_a_rejected_photo_that_differ_from_each_other_all_stay_and_are_reported()
    {
        var a = LargePhoto("disk/a/065A0041.CR3", "2025-08-12 09:00:00");
        var b = LookalikeOf(a, "disk/b/065A0041.CR3");
        var session = ScanAndDecide([Decision.Rejected]);
        var plan = FinishThenPlan(session);
        Assert.Equal([a, b], Paths(plan.CleanUp.RejectedFiles));

        var result = t.Library.CleanUp(plan);

        Assert.Empty(t.RecycleBin.Sent);
        Assert.True(File.Exists(a) && File.Exists(b));
        Assert.Equal([a, b], result.NotRemoved.Select(n => n.Path).Order(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    [Fact]
    public void Nothing_is_removed_from_a_memory_card_and_the_plan_says_why()
    {
        t.Drive("card", memoryCard: true);
        var onCard = t.Photo("card/DCIM/100EOSR5/065A0041.CR3", "2025-08-12 09:00:00");
        var onDisk = CopyOf(onCard, "disk/065A0041.CR3");
        var keptOnCard = t.Photo("card/DCIM/100EOSR5/065A0042.CR3", "2025-08-12 09:05:00");
        var cardBefore = FileState.Under(t.PathOf("card"));
        var session = ScanAndDecide([Decision.Rejected, Decision.Kept], "card", "disk");

        var plan = FinishThenPlan(session);
        Assert.Equal([onDisk], Paths(plan.CleanUp.Files));
        Assert.Equal(2, plan.CleanUp.LeftAloneBecause(LeftAloneReason.MemoryCard));
        Assert.Equal([onCard, keptOnCard], plan.CleanUp.LeftAlone.Where(c => c.Reason == LeftAloneReason.MemoryCard).Select(c => c.Path).Order(StringComparer.OrdinalIgnoreCase).ToArray());
        t.Library.CleanUp(plan);

        Assert.Equal([onDisk], t.RecycleBin.Sent);
        Assert.Equal(cardBefore, FileState.Under(t.PathOf("card")));
    }

    [Fact]
    public void A_source_recorded_as_a_memory_card_is_left_alone_even_when_the_card_is_not_declared_now()
    {
        t.Drive("card", memoryCard: true);
        var onCard = t.Photo("card/065A0041.CR3", "2025-08-12 09:00:00");
        t.Library.AddSource(t.PathOf("card"));
        var session = ScanAndDecide([Decision.Rejected], "card");
        var plan = FinishThenPlan(session);
        Assert.Empty(plan.CleanUp.Files);

        t.Drives.Undeclare(t.PathOf("card"));   // as Windows might see a card reader another day
        plan = t.Reopen().PlanFinish(session.Id);

        Assert.Empty(plan.CleanUp.Files);
        Assert.Equal(LeftAloneReason.MemoryCard, Assert.Single(plan.CleanUp.LeftAlone).Reason);
        Assert.True(File.Exists(onCard));
    }

    [Fact]
    public void Nothing_is_removed_from_a_developed_folder()
    {
        var original = t.Photo("disk/raw/065A0041.CR3", "2025-08-12 09:00:00");
        t.Photo("disk/raw/065A0042.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide([Decision.Rejected, Decision.Rejected]);
        var developed = CopyOf(original, "disk/developed/065A0041.CR3");
        t.Library.Scan(t.PathOf("disk"));
        t.Library.SetDevelopedFolder(t.PathOf("disk/developed"), true);
        var developedBefore = FileState.Under(t.PathOf("disk/developed"));

        var plan = FinishThenPlan(session);
        Assert.Equal([developed], plan.CleanUp.LeftAlone.Where(c => c.Reason == LeftAloneReason.DevelopedFolder).Select(c => c.Path).ToArray());
        t.Library.CleanUp(plan);

        Assert.Equal(developedBefore, FileState.Under(t.PathOf("disk/developed")));
        Assert.DoesNotContain(developed, t.RecycleBin.Sent);
    }

    [Fact]
    public void The_copies_of_a_developed_photo_outside_the_developed_folder_are_left_alone()
    {
        var stray = t.Photo("disk/raw/065A0041.CR3", "2025-08-12 09:00:00");
        var other = t.Photo("disk/raw/065A0042.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide([Decision.Rejected, Decision.Rejected]);
        CopyOf(stray, "elsewhere/developed/065A0041.CR3");
        t.Library.Scan(t.PathOf("elsewhere"));
        t.Library.SetDevelopedFolder(t.PathOf("elsewhere/developed"), true);

        var plan = FinishThenPlan(session);
        Assert.Equal([other], Paths(plan.CleanUp.Files));
        Assert.Equal([stray], plan.CleanUp.LeftAlone.Where(c => c.Reason == LeftAloneReason.DevelopedPhoto).Select(c => c.Path).ToArray());
        t.Library.CleanUp(plan);

        Assert.Equal([other], t.RecycleBin.Sent);
        Assert.True(File.Exists(stray));
    }

    [Fact]
    public void Nothing_is_removed_from_the_output_folder_even_when_it_lies_inside_a_source()
    {
        t.Library.SetOutputFolder(t.PathOf("disk/out"));
        var kept = t.Photo("disk/raw/065A0041.CR3", "2025-08-12 09:00:00");
        var rejected = t.Photo("disk/raw/065A0042.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide([Decision.Kept, Decision.Rejected]);
        var plan = FinishThenPlan(session);
        var inOutput = t.PathOf("disk/out/2025-08-12/065A0041.CR3");
        t.Library.Scan(t.PathOf("disk"));
        var outputBefore = FileState.Under(t.PathOf("disk/out"));

        plan = t.Library.PlanFinish(session.Id);
        Assert.Equal([kept, rejected], Paths(plan.CleanUp.Files));
        Assert.Equal([inOutput], plan.CleanUp.LeftAlone.Where(c => c.Reason == LeftAloneReason.OutputFolder).Select(c => c.Path).ToArray());
        t.Library.CleanUp(plan);

        Assert.Equal(outputBefore, FileState.Under(t.PathOf("disk/out")));
        Assert.Equal([kept, rejected], t.RecycleBin.Sent.Order(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    [Fact]
    public void The_question_cannot_be_answered_while_a_kept_photo_is_not_yet_copied_though_the_plan_already_shows_it()
    {
        var kept = t.Photo("disk/065A0041.CR3", "2025-08-12 09:00:00");
        var rejected = t.Photo("disk/065A0042.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide([Decision.Kept, Decision.Rejected]);
        var sourcesBefore = FileState.Under(t.PathOf("disk"));

        var plan = t.Library.PlanFinish(session.Id);

        Assert.True(plan.CleanUp.WaitsForCopy);
        Assert.False(plan.CleanUp.CanBeAnswered);
        Assert.Equal([kept, rejected], Paths(plan.CleanUp.Files));
        Assert.Equal([Path.Combine(Output, "2025-08-12", "065A0041.CR3")], plan.CleanUp.Photos.Single(p => p.Decision == Decision.Kept).CompareWith);
        Assert.Throws<InvalidOperationException>(() => t.Library.CleanUp(plan));
        Assert.Empty(t.RecycleBin.Sent);
        Assert.Equal(sourcesBefore, FileState.Under(t.PathOf("disk")));
    }

    [Fact]
    public void A_newly_kept_photo_not_yet_copied_closes_the_question_again()
    {
        t.Photo("disk/a.CR3", "2025-08-12 09:00:00");
        t.Photo("disk/b.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide([Decision.Kept]);
        Assert.True(FinishThenPlan(session).CleanUp.CanBeAnswered);

        t.Library.OpenReview(session.Id).Keep();   // b, where the review was left

        Assert.True(t.Library.PlanFinish(session.Id).CleanUp.WaitsForCopy);
    }

    [Fact]
    public void The_question_can_be_left_for_another_day_and_is_offered_again()
    {
        var rejected = t.Photo("disk/065A0041.CR3", "2025-08-12 09:00:00");
        var session = ScanAndDecide([Decision.Rejected]);
        Assert.True(FinishThenPlan(session).CleanUp.CanBeAnswered);

        var plan = t.Reopen().PlanFinish(session.Id);

        Assert.True(plan.CleanUp.CanBeAnswered);
        Assert.True(plan.CleanUp.HasFilesToRemove);
        Assert.Equal([rejected], Paths(plan.CleanUp.Files));
    }

    [Fact]
    public void Undecided_photos_are_not_removed()
    {
        t.Photo("disk/rejected.CR3", "2025-08-12 09:00:00");
        var undecided = t.Photo("disk/undecided.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide([Decision.Rejected]);

        var plan = FinishThenPlan(session);
        Assert.DoesNotContain(undecided, Paths(plan.CleanUp.Files));
        t.Library.CleanUp(plan);

        Assert.True(File.Exists(undecided));
        Assert.DoesNotContain(undecided, t.RecycleBin.Sent);
    }

    [Fact]
    public void Sidecars_go_to_the_recycle_bin_with_their_file()
    {
        var rejected = t.Photo("disk/065A0041.CR3", "2025-08-12 09:00:00");
        var xmp = t.OtherFile("disk/065A0041.xmp", "lightroom edits");
        var dop = t.OtherFile("disk/065A0041.CR3.dop", "dxo edits");
        var kept = t.Photo("disk/065A0042.CR3", "2025-08-12 09:05:00");
        var keptDop = t.OtherFile("disk/065A0042.CR3.dop", "edits that travelled");
        var unrelated = t.OtherFile("disk/notes.txt", "not a sidecar");
        var session = ScanAndDecide([Decision.Rejected, Decision.Kept]);

        var plan = FinishThenPlan(session);
        Assert.Equal(3, plan.CleanUp.SidecarCount);
        var result = t.Library.CleanUp(plan);

        Assert.Equal(3, result.SidecarsRemoved);
        Assert.Equal(new[] { dop, rejected, xmp, kept, keptDop }.Order(StringComparer.OrdinalIgnoreCase), t.RecycleBin.Sent.Order(StringComparer.OrdinalIgnoreCase));
        Assert.True(File.Exists(unrelated));
        Assert.Equal("edits that travelled", File.ReadAllText(Path.Combine(Output, "2025-08-12", "065A0042.CR3.dop")));
    }

    [Fact]
    public void A_kept_photo_whose_sidecar_did_not_travel_to_the_output_folder_keeps_its_source_file()
    {
        var first = t.Photo("disk/a/065A0041.CR3", "2025-08-12 09:00:00");
        t.OtherFile("disk/a/065A0041.xmp", "the edits copied");
        var second = CopyOf(first, "disk/b/065A0041.CR3");
        var otherEdits = t.OtherFile("disk/b/065A0041.xmp", "other edits, never copied");
        var session = ScanAndDecide([Decision.Kept]);

        var result = t.Library.CleanUp(FinishThenPlan(session));

        Assert.True(File.Exists(second) && File.Exists(otherEdits));
        Assert.Equal(second, Assert.Single(result.NotRemoved).Path);
        Assert.False(File.Exists(first));
    }

    [Fact]
    public void Clean_up_works_on_that_one_session_only()
    {
        var thisOne = t.Photo("disk/065A0041.CR3", "2025-08-12 09:00:00");
        var otherDay = t.Photo("disk/065A0099.CR3", "2025-09-01 10:00:00");
        t.Library.Scan(t.PathOf("disk"));
        var sessions = t.Library.ListSessions();
        var august = sessions.Single(s => s.Date == new DateOnly(2025, 8, 12));
        var september = sessions.Single(s => s.Date == new DateOnly(2025, 9, 1));
        t.Library.OpenReview(august.Id).Reject();
        t.Library.OpenReview(september.Id).Reject();

        var plan = FinishThenPlan(august);
        Assert.Equal([thisOne], Paths(plan.CleanUp.Files));
        t.Library.CleanUp(plan);

        Assert.Equal([thisOne], t.RecycleBin.Sent);
        Assert.True(File.Exists(otherDay));
    }

    [Fact]
    public void Afterwards_the_library_knows_which_copies_are_gone_without_a_scan_and_remembers_every_decision()
    {
        var kept = t.Photo("disk/065A0041.CR3", "2025-08-12 09:00:00");
        t.Photo("disk/065A0042.CR3", "2025-08-12 09:05:00");
        t.Photo("disk/065A0043.CR3", "2025-08-12 09:10:00");
        var session = ScanAndDecide([Decision.Kept, Decision.Rejected]);
        var inOutput = Path.Combine(Output, "2025-08-12", "065A0041.CR3");

        t.Library.CleanUp(FinishThenPlan(session));

        var review = t.Reopen().OpenReview(session.Id);
        Assert.Equal([Decision.Kept, Decision.Rejected, Decision.Undecided], Enumerable.Range(0, 3).Select(review.DecisionOf).ToArray());
        Assert.Equal([inOutput], review.Photos[0].Copies.Select(c => c.Path).ToArray());
        Assert.Empty(review.Photos[1].Copies);
        Assert.Single(review.Photos[2].Copies);
        Assert.Equal(2, t.Library.Totals().Copies);
        var after = t.Library.PlanFinish(session.Id).CleanUp;
        Assert.False(after.HasFilesToRemove);
        Assert.False(after.CanBeAnswered);
        Assert.False(File.Exists(kept));
    }

    [Fact]
    public void The_plan_counts_the_space_freed_and_the_files_left_alone()
    {
        t.Drive("card", memoryCard: true);
        var onCard = t.Photo("card/065A0041.CR3", "2025-08-12 09:00:00");
        var onDisk = CopyOf(onCard, "disk/065A0041.CR3");
        t.OtherFile("disk/065A0041.xmp", "12345");
        var kept = t.Photo("disk/065A0042.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide([Decision.Rejected, Decision.Kept], "card", "disk");

        var plan = FinishThenPlan(session).CleanUp;

        Assert.Equal(new FileInfo(onDisk).Length + 5 + new FileInfo(kept).Length, plan.Bytes);
        Assert.Single(plan.RejectedFiles);
        Assert.Single(plan.KeptFiles);
        Assert.Equal(1, plan.LeftAloneBecause(LeftAloneReason.MemoryCard));
        Assert.Equal(1, plan.LeftAloneBecause(LeftAloneReason.OutputFolder));
        var result = t.Library.CleanUp(new FinishPlan(TheSession(), new DecisionCounts(1, 1, 0), t.Library.PlanFinish(session.Id).Copy, plan));
        Assert.Equal(plan.Bytes, result.BytesFreed);
    }

    [Fact]
    public void A_rejected_photo_with_a_copy_on_a_drive_that_is_not_connected_keeps_every_file_until_they_can_be_compared()
    {
        var here = t.Photo("disk/a/065A0041.CR3", "2025-08-12 09:00:00");
        var away = CopyOf(here, "usb/065A0041.CR3");
        var other = t.Photo("disk/a/065A0042.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide([Decision.Rejected, Decision.Rejected], "disk", "usb");
        Directory.Move(t.PathOf("usb"), t.PathOf("usb-unplugged"));

        var plan = FinishThenPlan(session);
        Assert.Equal([away], plan.CleanUp.OutOfReach.Select(c => c.Path).ToArray());
        var result = t.Library.CleanUp(plan);

        Assert.Equal([other], t.RecycleBin.Sent);
        Assert.True(File.Exists(here));
        Assert.Equal(here, Assert.Single(result.NotRemoved).Path);
        Assert.True(t.Library.PlanFinish(session.Id).CleanUp.HasFilesToRemove);

        Directory.Move(t.PathOf("usb-unplugged"), t.PathOf("usb"));   // plugged in again another day
        t.Library.CleanUp(t.Library.PlanFinish(session.Id));
        Assert.False(File.Exists(here) || File.Exists(away));
        Assert.False(t.Library.PlanFinish(session.Id).CleanUp.HasFilesToRemove);
    }

    [Fact]
    public void A_rejected_photo_whose_card_is_not_in_the_reader_still_loses_its_copy_on_disk()
    {
        t.Drive("card", memoryCard: true);
        var onCard = t.Photo("card/065A0041.CR3", "2025-08-12 09:00:00");
        var onDisk = CopyOf(onCard, "disk/065A0041.CR3");
        var session = ScanAndDecide([Decision.Rejected], "card", "disk");
        Directory.Move(t.PathOf("card"), t.PathOf("card-in-a-drawer"));

        var plan = FinishThenPlan(session);
        Assert.Equal([onDisk], Paths(plan.CleanUp.Files));
        Assert.Equal(LeftAloneReason.MemoryCard, Assert.Single(plan.CleanUp.LeftAlone).Reason);
        var result = t.Library.CleanUp(plan);

        Assert.Equal([onDisk], t.RecycleBin.Sent);
        Assert.Empty(result.NotRemoved);
        Assert.False(t.Library.PlanFinish(session.Id).CleanUp.HasFilesToRemove);
    }

    [Fact]
    public void A_rejected_photo_whose_card_is_not_in_the_reader_still_loses_its_copies_on_disk()
    {
        t.Drive("card", memoryCard: true);
        var onCard = t.Photo("card/065A0041.CR3", "2025-08-12 09:00:00");
        var onDisk = CopyOf(onCard, "disk/a/065A0041.CR3");
        var again = CopyOf(onCard, "disk/b/065A0041.CR3");
        var session = ScanAndDecide([Decision.Rejected], "card", "disk");
        Directory.Move(t.PathOf("card"), t.PathOf("card-in-a-drawer"));

        var plan = FinishThenPlan(session);
        Assert.Equal([onDisk, again], Paths(plan.CleanUp.Files));
        Assert.Equal(LeftAloneReason.MemoryCard, Assert.Single(plan.CleanUp.LeftAlone).Reason);
        var result = t.Library.CleanUp(plan);

        Assert.Equal([onDisk, again], t.RecycleBin.Sent.Order(StringComparer.OrdinalIgnoreCase).ToArray());
        Assert.Equal(plan.CleanUp.Files.Count, result.FilesRemoved);
        Assert.Empty(result.NotRemoved);
        Assert.False(t.Library.PlanFinish(session.Id).CleanUp.HasFilesToRemove);
    }

    [Fact]
    public void A_rejected_photo_whose_card_is_not_in_the_reader_keeps_copies_on_disk_that_differ_from_each_other()
    {
        t.Drive("card", memoryCard: true);
        var onCard = LargePhoto("card/065A0041.CR3", "2025-08-12 09:00:00");
        var onDisk = CopyOf(onCard, "disk/a/065A0041.CR3");
        var lookalike = LookalikeOf(onCard, "disk/b/065A0041.CR3");
        var session = ScanAndDecide([Decision.Rejected], "card", "disk");
        Directory.Move(t.PathOf("card"), t.PathOf("card-in-a-drawer"));

        var result = t.Library.CleanUp(FinishThenPlan(session));

        Assert.Empty(t.RecycleBin.Sent);
        Assert.Equal([onDisk, lookalike], result.NotRemoved.Select(n => n.Path).Order(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    [Fact]
    public void A_library_opened_without_a_recycle_bin_removes_nothing()
    {
        var rejected = t.Photo("disk/065A0041.CR3", "2025-08-12 09:00:00");
        var session = ScanAndDecide([Decision.Rejected]);
        var plan = FinishThenPlan(session);
        t.Library.Dispose();
        using var library = PhotoLibrary.Open(t.DataDirectory, t.Drives);

        Assert.Throws<InvalidOperationException>(() => library.CleanUp(plan));
        Assert.True(File.Exists(rejected));
        t.Reopen();
    }

    [Fact]
    public void A_file_that_cannot_be_sent_to_the_recycle_bin_stays_known_and_the_rest_still_go()
    {
        var locked = t.Photo("disk/a.CR3", "2025-08-12 09:00:00");
        var other = t.Photo("disk/b.CR3", "2025-08-12 09:05:00");
        var session = ScanAndDecide([Decision.Rejected, Decision.Rejected]);
        t.RecycleBin.FailOn = "a.CR3";

        var result = t.Library.CleanUp(FinishThenPlan(session));

        Assert.Equal(locked, Assert.Single(result.NotRemoved).Path);
        Assert.Equal([other], t.RecycleBin.Sent);
        Assert.Equal([locked], Paths(t.Library.PlanFinish(session.Id).CleanUp.Files));
    }
}
