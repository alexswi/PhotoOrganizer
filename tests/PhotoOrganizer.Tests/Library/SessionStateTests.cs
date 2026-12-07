using PhotoOrganizer.Core;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Core.Sessions;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>
/// How far along each Session is, as its row in the Session list says it: Not started, In review, Finished with
/// Clean-up waiting, Finished and cleaned up. Only the Photos offered for review count.
/// </summary>
public class SessionStateTests : IDisposable
{
    readonly TempLibrary t = new();

    public SessionStateTests() => t.Library.SetOutputFolder(t.PathOf("out"));

    public void Dispose() => t.Dispose();

    SessionSummary TheSession() => t.Library.ListSessions().Single();

    SessionState StateOf(SessionSummary session) => t.Library.SessionStates()[session.Id];

    [Fact]
    public void A_session_where_every_photo_is_undecided_is_not_started()
    {
        t.Photo("disk/IMG_0001.CR3", "2025-08-12 09:00:00");
        t.Photo("disk/IMG_0002.CR3", "2025-08-12 09:00:05");
        t.Library.Scan(t.PathOf("disk"));

        Assert.Equal(SessionState.NotStarted, StateOf(TheSession()));
    }

    /// <summary>Scans "disk" (and any other <paramref name="folders"/>), then decides the Session's Photos in capture order.</summary>
    SessionSummary ScanAndDecide(Decision[] decisions, params string[] folders)
    {
        foreach (var folder in folders.Prepend("disk")) t.Library.Scan(t.PathOf(folder));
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

    /// <summary>Runs Finish on the Session as its summary would: plan, then copy.</summary>
    void Finish(SessionSummary session) => t.Library.Finish(t.Library.PlanFinish(session.Id));

    /// <summary>Two Photos on a plain disk Source.</summary>
    void TwoPhotos()
    {
        t.Photo("disk/IMG_0001.CR3", "2025-08-12 09:00:00");
        t.Photo("disk/IMG_0002.CR3", "2025-08-12 09:00:05");
    }

    [Fact]
    public void A_session_finished_with_every_photo_still_undecided_is_not_started()
    {
        TwoPhotos();
        var session = ScanAndDecide([]);
        Finish(session);

        Assert.NotNull(t.Library.FinishedAt(session.Id));
        Assert.Equal(SessionState.NotStarted, StateOf(session));
    }

    [Fact]
    public void A_session_with_undecided_photos_left_is_in_review_even_after_finish()
    {
        TwoPhotos();
        var session = ScanAndDecide([Decision.Kept]);
        Finish(session);

        Assert.NotNull(t.Library.FinishedAt(session.Id));
        Assert.Equal(SessionState.InReview, StateOf(session));
    }

    [Fact]
    public void A_session_with_only_rejected_photos_is_in_review_until_finish_is_run()
    {
        TwoPhotos();
        var session = ScanAndDecide([Decision.Rejected, Decision.Rejected]);

        Assert.Equal(SessionState.InReview, StateOf(session));
        Finish(session);
        Assert.Equal(SessionState.CleanUpWaiting, StateOf(session));
    }

    [Fact]
    public void A_session_with_a_kept_photo_not_yet_copied_is_in_review_although_finish_was_run()
    {
        TwoPhotos();
        var session = ScanAndDecide([Decision.Kept, Decision.Rejected]);
        Finish(session);
        Assert.Equal(SessionState.CleanUpWaiting, StateOf(session));

        // The Rejected Photo is kept after all: Finish has it still to copy.
        var review = t.Library.OpenReview(session.Id);
        review.NextPhoto();
        review.Keep();

        Assert.NotNull(t.Library.FinishedAt(session.Id));
        Assert.Equal(SessionState.InReview, StateOf(session));
        Finish(session);
        Assert.Equal(SessionState.CleanUpWaiting, StateOf(session));
    }

    [Fact]
    public void A_finished_session_whose_files_clean_up_would_remove_are_still_there_is_waiting_for_clean_up()
    {
        TwoPhotos();
        var session = ScanAndDecide([Decision.Kept, Decision.Rejected]);
        Finish(session);

        Assert.Equal(SessionState.CleanUpWaiting, StateOf(session));
        Assert.True(t.Library.PlanFinish(session.Id).CleanUp.HasFilesToRemove);
    }

    [Fact]
    public void A_finished_session_after_clean_up_is_cleaned_up()
    {
        TwoPhotos();
        var session = ScanAndDecide([Decision.Kept, Decision.Rejected]);
        Finish(session);
        t.Library.CleanUp(t.Library.PlanFinish(session.Id));

        Assert.Equal(SessionState.CleanedUp, StateOf(session));
        Assert.False(t.Library.PlanFinish(session.Id).CleanUp.HasFilesToRemove);
    }

    [Fact]
    public void A_finished_session_whose_only_copies_are_on_a_memory_card_counts_as_cleaned_up()
    {
        t.Drive("card", memoryCard: true);
        t.Photo("card/DCIM/IMG_0001.CR3", "2025-08-12 09:00:00");
        t.Photo("card/DCIM/IMG_0002.CR3", "2025-08-12 09:00:05");
        t.Library.AddSource(t.PathOf("card"));
        t.Library.Scan(t.PathOf("card"));
        var review = t.Library.OpenReview(TheSession().Id);
        review.Keep();
        review.Reject();
        var session = TheSession();
        Finish(session);

        // Clean-up never touches a memory card, nor the Kept Photo's Copy in the Output folder.
        Assert.Equal(SessionState.CleanedUp, StateOf(session));
        Assert.False(t.Library.PlanFinish(session.Id).CleanUp.HasFilesToRemove);
    }

    [Fact]
    public void A_file_clean_up_would_remove_on_a_drive_not_connected_keeps_the_session_waiting()
    {
        TwoPhotos();
        t.Drive("usb");
        t.Photo("usb/IMG_0003.CR3", "2025-08-12 09:00:10");
        var session = ScanAndDecide([Decision.Kept, Decision.Rejected, Decision.Rejected], "usb");
        Finish(session);
        Directory.Delete(t.PathOf("usb"), recursive: true);   // the drive is unplugged
        t.Library.CleanUp(t.Library.PlanFinish(session.Id));

        // Everything within reach is cleaned up; the file on the unplugged drive waits for it to come back.
        var plan = t.Library.PlanFinish(session.Id).CleanUp;
        Assert.Empty(plan.Photos);
        Assert.NotEmpty(plan.OutOfReach);
        Assert.Equal(SessionState.CleanUpWaiting, StateOf(session));
    }

    [Fact]
    public void Developed_photos_do_not_count_towards_the_state()
    {
        TwoPhotos();
        t.Photo("developed/IMG_0003.CR3", "2025-08-12 09:00:10");
        t.Library.SetDevelopedFolder(t.PathOf("developed"), true);
        var session = ScanAndDecide([Decision.Kept, Decision.Rejected], "developed");
        Finish(session);
        t.Library.CleanUp(t.Library.PlanFinish(session.Id));

        // The Developed Photo is Undecided and its file stays, yet the Session is done.
        Assert.Equal(SessionState.CleanedUp, StateOf(session));
    }

    [Fact]
    public void A_scan_that_brings_new_undecided_photos_into_a_finished_session_puts_it_back_in_review()
    {
        TwoPhotos();
        var session = ScanAndDecide([Decision.Kept, Decision.Rejected]);
        Finish(session);
        t.Library.CleanUp(t.Library.PlanFinish(session.Id));
        Assert.Equal(SessionState.CleanedUp, StateOf(session));

        t.Photo("disk/IMG_0003.CR3", "2025-08-12 09:00:10");
        t.Library.Scan(t.PathOf("disk"));

        Assert.Equal(3, TheSession().PhotoCount);
        Assert.Equal(SessionState.InReview, StateOf(session));
    }

    [Fact]
    public void Every_listed_session_has_a_state()
    {
        t.Photo("disk/IMG_0001.CR3", "2025-08-12 09:00:00");
        t.Photo("disk/IMG_0002.CR3", "2025-08-14 09:00:00");
        t.Library.Scan(t.PathOf("disk"));

        Assert.Equal(t.Library.ListSessions().Select(s => s.Id).Order(), t.Library.SessionStates().Keys.Order());
    }
}
