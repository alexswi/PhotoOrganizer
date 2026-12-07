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
    public void Previous_sequence_inside_a_sequence_goes_back_to_its_first_frame()
    {
        var review = Review(start: 7);

        review.PreviousSequence();

        Assert.Equal(6, review.CurrentPhoto.Id);
        Assert.Equal(2, review.CurrentSequenceIndex);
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
}
