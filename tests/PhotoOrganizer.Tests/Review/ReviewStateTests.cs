using PhotoOrganizer.Core;
using PhotoOrganizer.Core.Cr3;
using PhotoOrganizer.Core.Review;

namespace PhotoOrganizer.Tests.Review;

/// <summary>
/// The review state as the keys drive it. The Session used by most tests has three Sequences:
/// A = Photos 0–2, B = Photos 3–4, C = Photos 5–7.
/// </summary>
public class ReviewStateTests
{
    static readonly Camera R5 = new("Canon EOS R5", "111111111111");

    static ReviewPhoto Photo(long id, string time) =>
        new(id, DateTime.Parse("2025-08-12 " + time, System.Globalization.CultureInfo.InvariantCulture), R5, 1, []);

    static readonly ReviewPhoto[] ThreeSequences =
    [
        Photo(1, "09:00:00.00"), Photo(2, "09:00:00.10"), Photo(3, "09:00:00.20"),
        Photo(4, "09:05:00.00"), Photo(5, "09:05:00.10"),
        Photo(6, "09:10:00.00"), Photo(7, "09:10:00.10"), Photo(8, "09:10:00.20"),
    ];

    static ReviewState Review(int start = 0, params ReviewPhoto[] photos) =>
        new(new SessionSummary(1, null, default, default, 0), photos.Length > 0 ? photos : ThreeSequences, start);

    /// <summary>Counts Changed events, so "does nothing" can be asserted.</summary>
    static Func<int> CountChanges(ReviewState review)
    {
        int changes = 0;
        review.Changed += (_, _) => changes++;
        return () => changes;
    }

    [Fact]
    public void Photos_are_in_capture_order_and_split_into_sequences()
    {
        var review = Review(0, Photo(10, "09:00:01.5"), Photo(11, "09:00:01.2"), Photo(12, "09:00:00.4"), Photo(13, "09:00:00"));

        Assert.Equal(new long[] { 13, 12, 11, 10 }, review.Photos.Select(p => p.Id));
        Assert.Equal(new[] { 2, 2 }, review.Sequences.Select(s => s.Count));
    }

    [Fact]
    public void Photos_taken_at_the_same_moment_keep_a_stable_order()
    {
        var review = Review(0, Photo(21, "09:00:00"), Photo(20, "09:00:00"));

        Assert.Equal(new long[] { 20, 21 }, review.Photos.Select(p => p.Id));
    }

    [Fact]
    public void The_review_starts_on_the_photo_it_is_opened_at_and_says_where_that_is()
    {
        var review = Review(start: 4);

        Assert.Equal(5, review.CurrentPhoto.Id);
        Assert.Equal(1, review.CurrentSequenceIndex);
        Assert.Equal(2, review.PositionInSequence);
        Assert.Equal(2, review.CurrentSequence.Count);
    }

    [Fact]
    public void Next_photo_steps_forward_inside_a_sequence()
    {
        var review = Review(start: 0);

        review.NextPhoto();

        Assert.Equal(2, review.CurrentPhoto.Id);
        Assert.Equal(2, review.PositionInSequence);
        Assert.Equal(+1, review.Direction);
    }

    [Fact]
    public void Next_photo_on_the_last_frame_of_a_sequence_moves_into_the_next_sequence()
    {
        var review = Review(start: 2);

        review.NextPhoto();

        Assert.Equal(4, review.CurrentPhoto.Id);
        Assert.Equal(1, review.CurrentSequenceIndex);
        Assert.Equal(1, review.PositionInSequence);
    }

    [Fact]
    public void Previous_photo_on_the_first_frame_of_a_sequence_moves_to_the_last_frame_of_the_one_before()
    {
        var review = Review(start: 3);

        review.PreviousPhoto();

        Assert.Equal(3, review.CurrentPhoto.Id);
        Assert.Equal(0, review.CurrentSequenceIndex);
        Assert.Equal(3, review.PositionInSequence);
        Assert.Equal(-1, review.Direction);
    }

    [Fact]
    public void Next_photo_at_the_end_of_the_session_does_nothing()
    {
        var review = Review(start: 7);
        var changes = CountChanges(review);

        review.NextPhoto();

        Assert.Equal(8, review.CurrentPhoto.Id);
        Assert.Equal(0, changes());
    }

    [Fact]
    public void Previous_photo_at_the_start_of_the_session_does_nothing()
    {
        var review = Review(start: 0);
        var changes = CountChanges(review);

        review.PreviousPhoto();

        Assert.Equal(1, review.CurrentPhoto.Id);
        Assert.Equal(0, changes());
    }

    [Fact]
    public void Each_step_is_announced_once()
    {
        var review = Review(start: 0);
        var changes = CountChanges(review);

        review.NextPhoto();
        review.NextPhoto();

        Assert.Equal(2, changes());
    }

    [Fact]
    public void Next_sequence_goes_to_the_first_frame_of_the_next_sequence()
    {
        var review = Review(start: 1);

        review.NextSequence();

        Assert.Equal(4, review.CurrentPhoto.Id);
        Assert.Equal(+1, review.Direction);
    }

    [Fact]
    public void Next_sequence_in_the_last_sequence_does_nothing()
    {
        var review = Review(start: 6);
        var changes = CountChanges(review);

        review.NextSequence();

        Assert.Equal(7, review.CurrentPhoto.Id);
        Assert.Equal(0, changes());
    }

    [Fact]
    public void Previous_sequence_on_the_first_frame_goes_to_the_first_frame_of_the_sequence_before()
    {
        var review = Review(start: 5);

        review.PreviousSequence();

        Assert.Equal(4, review.CurrentPhoto.Id);
        Assert.Equal(-1, review.Direction);
    }

    [Fact]
    public void Previous_sequence_inside_a_sequence_goes_straight_to_the_first_frame_of_the_sequence_before()
    {
        var review = Review(start: 7);

        review.PreviousSequence();

        Assert.Equal(4, review.CurrentPhoto.Id);
        Assert.Equal(1, review.CurrentSequenceIndex);
    }

    [Fact]
    public void Previous_sequence_in_the_first_sequence_does_nothing()
    {
        var review = Review(start: 2);
        var changes = CountChanges(review);

        review.PreviousSequence();

        Assert.Equal(3, review.CurrentPhoto.Id);
        Assert.Equal(0, changes());
    }

    [Fact]
    public void Previous_sequence_on_the_first_photo_of_the_session_does_nothing()
    {
        var review = Review(start: 0);
        var changes = CountChanges(review);

        review.PreviousSequence();

        Assert.Equal(1, review.CurrentPhoto.Id);
        Assert.Equal(0, changes());
    }

    [Fact]
    public void Going_to_a_photo_directly_sets_the_direction_of_travel()
    {
        var review = Review(start: 6);

        review.GoTo(2);

        Assert.Equal(3, review.CurrentPhoto.Id);
        Assert.Equal(-1, review.Direction);
    }

    [Fact]
    public void A_start_outside_the_session_is_brought_inside_it()
    {
        Assert.Equal(8, Review(start: 99).CurrentPhoto.Id);
        Assert.Equal(1, Review(start: -3).CurrentPhoto.Id);
    }

    [Fact]
    public void Keep_marks_the_current_photo_kept_and_goes_to_the_next_photo()
    {
        var review = Review(start: 0);

        review.Keep();

        Assert.Equal(Decision.Kept, review.DecisionOf(0));
        Assert.Equal(2, review.CurrentPhoto.Id);
        Assert.Equal(Decision.Undecided, review.CurrentDecision);
    }

    [Fact]
    public void Reject_marks_the_current_photo_rejected_and_goes_to_the_next_photo()
    {
        var review = Review(start: 1);

        review.Reject();

        Assert.Equal(Decision.Rejected, review.DecisionOf(1));
        Assert.Equal(3, review.CurrentPhoto.Id);
        Assert.Equal(+1, review.Direction);
    }

    [Fact]
    public void The_other_key_changes_a_decision()
    {
        var review = Review(start: 0);
        review.Reject();
        review.PreviousPhoto();

        review.Keep();

        Assert.Equal(Decision.Kept, review.DecisionOf(0));
    }

    [Fact]
    public void Deciding_on_the_last_photo_of_a_sequence_moves_into_the_next_sequence()
    {
        var review = Review(start: 2);

        review.Keep();

        Assert.Equal(4, review.CurrentPhoto.Id);
        Assert.Equal(1, review.CurrentSequenceIndex);
    }

    [Fact]
    public void Deciding_on_the_last_photo_of_the_session_stays_there()
    {
        var review = Review(start: 7);
        var changes = CountChanges(review);

        review.Reject();

        Assert.Equal(8, review.CurrentPhoto.Id);
        Assert.Equal(Decision.Rejected, review.CurrentDecision);
        Assert.Equal(1, changes());
    }

    [Fact]
    public void A_decision_is_announced_once()
    {
        var review = Review(start: 0);
        var changes = CountChanges(review);

        review.Keep();

        Assert.Equal(1, changes());
    }

    [Fact]
    public void Any_number_of_photos_of_one_sequence_can_be_kept()
    {
        var review = Review(start: 0);

        review.Keep();
        review.Keep();
        review.Keep();

        Assert.Equal(new[] { Decision.Kept, Decision.Kept, Decision.Kept, Decision.Undecided },
            Enumerable.Range(0, 4).Select(review.DecisionOf));
    }

    [Fact]
    public void The_counts_follow_every_decision()
    {
        var review = Review(start: 0);
        Assert.Equal(new DecisionCounts(Kept: 0, Rejected: 0, Undecided: 8), review.Counts);

        review.Keep();
        review.Reject();
        review.Reject();
        review.PreviousPhoto();
        review.Keep();

        Assert.Equal(new DecisionCounts(Kept: 2, Rejected: 1, Undecided: 5), review.Counts);
    }

    [Fact]
    public void Pressing_the_key_of_the_decision_a_photo_already_has_only_moves_on()
    {
        var review = Review(start: 0);
        review.Keep();
        review.PreviousPhoto();

        review.Keep();

        Assert.Equal(Decision.Kept, review.DecisionOf(0));
        Assert.Equal(2, review.CurrentPhoto.Id);
    }

    [Fact]
    public void The_review_opens_on_a_given_photo_and_on_its_decisions()
    {
        var review = new ReviewState(new SessionSummary(1, null, default, default, 0), ThreeSequences,
            decisions: new Dictionary<long, Decision> { [4] = Decision.Rejected, [5] = Decision.Kept }, startPhoto: 5);

        Assert.Equal(4, review.Current);
        Assert.Equal(Decision.Kept, review.CurrentDecision);
        Assert.Equal(Decision.Rejected, review.DecisionOf(3));
        Assert.Equal(new DecisionCounts(Kept: 1, Rejected: 1, Undecided: 6), review.Counts);
    }

    [Fact]
    public void A_start_photo_no_longer_in_the_session_opens_on_the_first_photo()
    {
        var review = new ReviewState(new SessionSummary(1, null, default, default, 0), ThreeSequences, startPhoto: 99);

        Assert.Equal(0, review.Current);
    }

    // F5 and F9. Decisions are written in position order: A = 0–2, B = 3–4, C = 5–7.
    const Decision U = Decision.Undecided, K = Decision.Kept, R = Decision.Rejected;

    static Decision[] AllDecisions(ReviewState review) => Enumerable.Range(0, review.Photos.Count).Select(review.DecisionOf).ToArray();

    [Fact]
    public void Settling_on_a_middle_photo_keeps_it_rejects_the_rest_of_its_sequence_and_goes_to_the_next_sequence()
    {
        var review = Review(start: 1);

        review.KeepThisRejectRest();

        Assert.Equal(new[] { R, K, R, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(3, review.Current);
        Assert.Equal(+1, review.Direction);
    }

    [Fact]
    public void Settling_on_the_first_photo_of_a_sequence()
    {
        var review = Review(start: 3);

        review.KeepThisRejectRest();

        Assert.Equal(new[] { U, U, U, K, R, U, U, U }, AllDecisions(review));
        Assert.Equal(5, review.Current);
    }

    [Fact]
    public void Settling_on_the_last_photo_of_a_sequence()
    {
        var review = Review(start: 4);

        review.KeepThisRejectRest();

        Assert.Equal(new[] { U, U, U, R, K, U, U, U }, AllDecisions(review));
        Assert.Equal(5, review.Current);
    }

    [Fact]
    public void Settling_a_sequence_of_one_photo_keeps_it_and_goes_to_the_next_sequence()
    {
        var review = Review(0, Photo(1, "09:00:00"), Photo(2, "09:05:00"), Photo(3, "09:05:00.1"));

        review.KeepThisRejectRest();

        Assert.Equal(new[] { K, U, U }, AllDecisions(review));
        Assert.Equal(1, review.Current);
    }

    [Fact]
    public void Settling_overrides_every_earlier_decision_in_the_sequence()
    {
        var review = Review(start: 0);
        review.Keep();
        review.Keep();
        review.Reject();
        review.GoTo(2);

        review.KeepThisRejectRest();

        Assert.Equal(new[] { R, R, K, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(3, review.Current);
    }

    [Fact]
    public void Settling_in_the_last_sequence_ends_on_the_last_photo_of_the_session()
    {
        var review = Review(start: 5);

        review.KeepThisRejectRest();

        Assert.Equal(new[] { U, U, U, U, U, K, R, R }, AllDecisions(review));
        Assert.Equal(7, review.Current);
    }

    [Fact]
    public void Settling_is_announced_once_and_the_counts_follow_it()
    {
        var review = Review(start: 6);
        var changes = CountChanges(review);

        review.KeepThisRejectRest();

        Assert.Equal(1, changes());
        Assert.Equal(new DecisionCounts(Kept: 1, Rejected: 2, Undecided: 5), review.Counts);
    }

    [Fact]
    public void Undo_of_a_settle_puts_every_photo_of_the_sequence_back_and_returns_to_where_it_was_made()
    {
        var review = Review(start: 0);
        review.Keep();
        review.Reject();
        review.GoTo(1);
        review.KeepThisRejectRest();

        review.Undo();

        Assert.Equal(new[] { K, R, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(1, review.Current);
    }

    [Fact]
    public void Undo_of_a_keep_puts_the_photo_back_as_it_was_and_returns_to_it()
    {
        var review = Review(start: 0);
        review.Reject();
        review.PreviousPhoto();
        review.Keep();

        review.Undo();

        Assert.Equal(new[] { R, U, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(0, review.Current);
    }

    [Fact]
    public void Undo_of_a_reject_puts_the_photo_back_as_it_was_and_returns_to_it()
    {
        var review = Review(start: 2);
        review.Reject();
        review.NextPhoto();

        review.Undo();

        Assert.Equal(new[] { U, U, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(2, review.Current);
        Assert.Equal(new DecisionCounts(Kept: 0, Rejected: 0, Undecided: 8), review.Counts);
    }

    [Fact]
    public void Undo_walks_back_one_action_per_press_down_to_nothing()
    {
        var review = Review(start: 0);
        review.Keep();               // on 0
        review.KeepThisRejectRest(); // on 1: A settled, now on 3
        review.Reject();             // on 3

        review.Undo();
        Assert.Equal(new[] { R, K, R, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(3, review.Current);

        review.Undo();
        Assert.Equal(new[] { K, U, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(1, review.Current);

        review.Undo();
        Assert.Equal(new[] { U, U, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(0, review.Current);
    }

    [Fact]
    public void Undo_with_nothing_left_to_undo_does_nothing()
    {
        var review = Review(start: 0);
        review.Keep();
        review.Undo();
        review.NextSequence();
        var changes = CountChanges(review);

        review.Undo();

        Assert.Equal(3, review.Current);
        Assert.Equal(0, changes());
    }

    [Fact]
    public void Undo_is_announced_once()
    {
        var review = Review(start: 1);
        review.KeepThisRejectRest();
        var changes = CountChanges(review);

        review.Undo();

        Assert.Equal(1, changes());
    }

    [Fact]
    public void A_key_that_changed_nothing_is_not_an_action_to_undo()
    {
        var review = Review(start: 0);
        review.Keep();
        review.PreviousPhoto();
        review.Keep();   // already Kept: only moves on

        review.Undo();

        Assert.Equal(new[] { U, U, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(0, review.Current);
    }

    [Fact]
    public void Settling_a_sequence_already_settled_that_way_only_moves_on()
    {
        var review = Review(start: 1);
        review.KeepThisRejectRest();
        review.GoTo(1);

        review.KeepThisRejectRest();
        review.Undo();

        Assert.Equal(new[] { U, U, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(1, review.Current);
    }

    // The copied lock. A Kept Photo that Finish has copied to the Output folder keeps its decision whatever key is pressed.

    /// <summary>The three-Sequence Session with Photo 2 (position 1, in A) Kept and copied, and Photo 4 (position 3) copied but Undecided.</summary>
    static ReviewState ReviewWithACopiedPhoto(int start) =>
        new(new SessionSummary(1, null, default, default, 0), ThreeSequences, start,
            decisions: new Dictionary<long, Decision> { [2] = Decision.Kept }, copied: new HashSet<long> { 2, 4 });

    [Fact]
    public void A_kept_photo_copied_to_the_output_folder_is_shown_as_copied()
    {
        var review = ReviewWithACopiedPhoto(start: 0);

        Assert.True(review.IsCopied(1));
        Assert.False(review.IsCopied(0));
        Assert.False(review.IsCopied(3));   // in the Output folder, but not Kept: not locked
    }

    [Fact]
    public void Keep_does_nothing_on_a_copied_photo()
    {
        var review = ReviewWithACopiedPhoto(start: 1);
        var changes = CountChanges(review);

        review.Keep();

        Assert.Equal(1, review.Current);
        Assert.Equal(new[] { U, K, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(0, changes());
    }

    [Fact]
    public void Reject_does_nothing_on_a_copied_photo()
    {
        var review = ReviewWithACopiedPhoto(start: 1);
        var changes = CountChanges(review);

        review.Reject();

        Assert.Equal(1, review.Current);
        Assert.Equal(new[] { U, K, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(0, changes());
    }

    [Fact]
    public void Settling_does_nothing_on_a_copied_photo()
    {
        var review = ReviewWithACopiedPhoto(start: 1);
        var changes = CountChanges(review);

        review.KeepThisRejectRest();

        Assert.Equal(1, review.Current);
        Assert.Equal(new[] { U, K, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(0, changes());
    }

    [Fact]
    public void Settling_on_another_photo_of_the_sequence_leaves_a_copied_photo_kept()
    {
        var review = ReviewWithACopiedPhoto(start: 0);

        review.KeepThisRejectRest();

        Assert.Equal(new[] { K, K, R, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(3, review.Current);
    }

    [Fact]
    public void A_keep_made_before_the_copy_can_no_longer_be_undone()
    {
        var review = Review(start: 0);
        review.Keep();
        review.MarkCopied([1]);

        review.Undo();

        Assert.Equal(new[] { K, U, U, U, U, U, U, U }, AllDecisions(review));
        Assert.True(review.IsCopied(0));
    }

    [Fact]
    public void Undo_of_a_settle_made_before_the_copy_puts_back_every_photo_but_the_copied_one()
    {
        var review = Review(start: 0);
        review.KeepThisRejectRest();
        review.MarkCopied([1]);

        review.Undo();

        Assert.Equal(new[] { K, U, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(0, review.Current);
    }

    [Fact]
    public void Undo_never_changes_a_photo_already_copied_when_the_review_was_opened()
    {
        var review = ReviewWithACopiedPhoto(start: 0);
        review.KeepThisRejectRest();   // copied Photo 2 left Kept, Photo 3 rejected

        review.Undo();

        Assert.Equal(new[] { U, K, U, U, U, U, U, U }, AllDecisions(review));
    }

    // Recycle (Del). Through the library it also sends files to the Recycle Bin: see Library/RecycleTests.

    [Fact]
    public void Recycle_marks_the_photo_rejected_and_moves_on_as_reject_does()
    {
        var review = Review(start: 0);
        var changes = CountChanges(review);

        Assert.Null(review.Recycle());   // no store, so no file to send anywhere

        Assert.Equal(new[] { R, U, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(1, review.Current);
        Assert.Equal(1, changes());
        Assert.False(review.IsRecycled(0));
    }

    [Fact]
    public void Recycle_does_nothing_on_a_copied_photo()
    {
        var review = ReviewWithACopiedPhoto(start: 1);
        var changes = CountChanges(review);

        Assert.Null(review.Recycle());

        Assert.Equal(1, review.Current);
        Assert.Equal(new[] { U, K, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(0, changes());
    }

    [Fact]
    public void A_recycle_that_sent_no_file_is_undone_as_a_reject()
    {
        var review = Review(start: 0);
        review.Keep();
        review.Recycle();   // no store, so no file went

        review.Undo();

        Assert.Equal(new[] { K, U, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(1, review.Current);
    }

    static ReviewState ReviewThatRecycles(Func<long, RecycleResult> recycle, int start = 0) =>
        new(new SessionSummary(1, null, default, default, 0), ThreeSequences, start, recycle: recycle);

    static RecycleResult Sent(long photoId) => new(photoId, [$"disk/{photoId}.CR3"], 0, 1000, [], [], []);

    [Fact]
    public void A_recycle_that_sent_a_file_cannot_be_undone_and_locks_the_photo()
    {
        var review = ReviewThatRecycles(Sent);
        review.Keep();
        review.GoTo(0);

        Assert.Single(review.Recycle()!.Recycled);
        review.Undo();   // the earlier Keep: dropped, the Photo is locked

        Assert.Equal(new[] { R, U, U, U, U, U, U, U }, AllDecisions(review));
        Assert.True(review.IsRecycled(0));
        Assert.True(review.IsLocked(0));
        review.GoTo(0);
        review.Keep();
        review.KeepThisRejectRest();
        Assert.Equal(new[] { R, U, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal(0, review.Current);   // a decision key does nothing on a locked Photo, not even move on
    }

    [Fact]
    public void A_recycle_the_library_refuses_changes_nothing()
    {
        var review = ReviewThatRecycles(_ => throw new RecycleRefusedException("A Developed Photo is not reviewed."));
        var changes = CountChanges(review);

        Assert.Null(review.Recycle());

        Assert.Equal(new[] { U, U, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal((0, 0), (review.Current, changes()));
    }

    [Fact]
    public void A_recycle_that_failed_before_any_file_went_is_a_reject_that_says_why()
    {
        var review = ReviewThatRecycles(_ => throw new IOException("The disk is not ready."));

        var result = review.Recycle()!;

        Assert.Empty(result.Recycled);
        Assert.Equal("The disk is not ready.", result.Failure);
        Assert.Equal((R, 1), (review.DecisionOf(0), review.Current));
        Assert.False(review.IsLocked(0));
        review.Undo();
        Assert.Equal(U, review.DecisionOf(0));
    }

    [Fact]
    public void A_recycle_on_a_recycled_photo_tries_again()
    {
        int calls = 0;
        var review = ReviewThatRecycles(id => { calls++; return Sent(id); });
        review.Recycle();
        review.GoTo(0);

        review.Recycle();

        Assert.Equal(2, calls);
        Assert.Equal(1, review.Current);
    }

    [Fact]
    public void A_photo_rejected_with_no_file_left_is_locked_from_the_start()
    {
        var review = new ReviewState(new SessionSummary(1, null, default, default, 0), ThreeSequences, start: 0,
            decisions: new Dictionary<long, Decision> { [1] = Decision.Rejected }, noFileLeft: new HashSet<long> { 1 });
        var changes = CountChanges(review);

        review.Keep();
        review.Reject();
        review.KeepThisRejectRest();

        Assert.True(review.HasNoFileLeft(0));
        Assert.Equal(new[] { R, U, U, U, U, U, U, U }, AllDecisions(review));
        Assert.Equal((0, 0), (review.Current, changes()));
        review.GoTo(1);
        review.KeepThisRejectRest();   // from another Photo of the Sequence: the locked one keeps its mark
        Assert.Equal(new[] { R, K, R, U, U, U, U, U }, AllDecisions(review));
    }
}
