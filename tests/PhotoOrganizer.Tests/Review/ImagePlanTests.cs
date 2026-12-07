using PhotoOrganizer.Core;
using PhotoOrganizer.Core.Cr3;
using PhotoOrganizer.Core.Review;

namespace PhotoOrganizer.Tests.Review;

/// <summary>Which images the review loads ahead and which it drops, as the photographer steps.</summary>
public class ImagePlanTests
{
    static readonly Camera R5 = new("Canon EOS R5", null);

    /// <summary>A Session of <paramref name="count"/> Photos, in Sequences of <paramref name="perSequence"/>.</summary>
    static ReviewState Session(int count, int perSequence = 5, int start = 0)
    {
        var photos = Enumerable.Range(0, count).Select(i =>
            new ReviewPhoto(i + 1, new DateTime(2025, 8, 12, 9, 0, 0).AddSeconds(i / perSequence * 10).AddMilliseconds(i % perSequence * 50), R5, 1, []));
        return new ReviewState(new SessionSummary(1, null, default, default, count), photos, start);
    }

    static ImageRequest Preview(int index) => new(index, ImageLevel.Preview);
    static ImageRequest Fit(int index) => new(index, ImageLevel.Fit);
    static ImageRequest Thumb(int index) => new(index, ImageLevel.Thumbnail);
    static ImageRequest Full(int index) => new(index, ImageLevel.Full);

    [Fact]
    public void The_current_photo_comes_first_then_the_strip_then_the_photos_ahead_then_the_one_behind()
    {
        var review = Session(100, start: 50);
        review.NextPhoto();   // now on 51, travelling forward; its Sequence is 50–54

        var wanted = ImagePlan.Wanted(review, sharpen: true);

        Assert.Equal(
            [Preview(51), Fit(51), Thumb(50), Thumb(51), Thumb(52), Thumb(53), Thumb(54),
             Preview(52), Preview(53), Preview(54), Preview(55), Fit(52), Fit(53), Preview(50)],
            wanted);
    }

    [Fact]
    public void After_a_step_back_the_photos_ahead_are_the_earlier_ones()
    {
        var review = Session(100, start: 51);
        review.PreviousPhoto();   // now on 50, travelling back

        var wanted = ImagePlan.Wanted(review, sharpen: false);

        Assert.Equal(
            [Preview(50), Thumb(50), Thumb(51), Thumb(52), Thumb(53), Thumb(54),
             Preview(49), Preview(48), Preview(47), Preview(46), Preview(51)],
            wanted);
    }

    [Fact]
    public void With_the_loupe_shown_every_pixel_of_the_current_photo_is_wanted_and_of_the_next_one_ahead()
    {
        var review = Session(100, start: 50);
        review.NextPhoto();   // now on 51, travelling forward; its Sequence is 50–54

        var wanted = ImagePlan.Wanted(review, sharpen: true, everyPixel: true);

        Assert.Equal(
            [Preview(51), Fit(51), Full(51), Thumb(50), Thumb(51), Thumb(52), Thumb(53), Thumb(54),
             Preview(52), Preview(53), Preview(54), Preview(55), Fit(52), Fit(53), Full(52), Preview(50)],
            wanted);
    }

    [Fact]
    public void Nothing_outside_the_session_is_wanted()
    {
        var review = Session(3, perSequence: 3, start: 1);
        review.NextPhoto();   // the last Photo

        var wanted = ImagePlan.Wanted(review, sharpen: true);

        Assert.Equal([Preview(2), Fit(2), Thumb(0), Thumb(1), Thumb(2), Preview(1)], wanted);
    }

    [Fact]
    public void Everything_wanted_is_kept()
    {
        foreach (var start in new[] { 0, 1, 50, 99 })
        {
            var review = Session(100, start: start);
            Assert.All(ImagePlan.Wanted(review, sharpen: true, everyPixel: true), r => Assert.True(ImagePlan.Keeps(review, r.Index, r.Level), r.ToString()));
        }
    }

    [Theory]
    [InlineData(ImageLevel.Full, 2)]
    [InlineData(ImageLevel.Fit, 4)]
    [InlineData(ImageLevel.Preview, 7)]
    [InlineData(ImageLevel.Thumbnail, 151)]
    public void Images_further_away_are_dropped(ImageLevel level, int distance)
    {
        var review = Session(1000, start: 500);

        Assert.False(ImagePlan.Keeps(review, 500 + distance, level));
        Assert.False(ImagePlan.Keeps(review, 500 - distance, level));
        Assert.True(ImagePlan.Keeps(review, 500 + distance - 1, level));
    }

    [Fact]
    public void The_images_kept_in_memory_do_not_grow_with_the_length_of_the_session()
    {
        static int Kept(ReviewState review) =>
            Enum.GetValues<ImageLevel>().Sum(level => Enumerable.Range(0, review.Photos.Count).Count(i => ImagePlan.Keeps(review, i, level)));

        var shortBurst = Session(2_000, perSequence: 2_000, start: 1_000);
        var longBurst = Session(10_000, perSequence: 10_000, start: 5_000);

        Assert.Equal(Kept(shortBurst), Kept(longBurst));
        Assert.True(Kept(longBurst) <= 2 * 150 + 1 + 2 * 6 + 1 + 2 * 3 + 1 + 2 * 1 + 1);
    }

    [Fact]
    public void A_very_long_sequence_wants_only_the_thumbnails_near_the_current_photo()
    {
        var review = Session(1_000, perSequence: 1_000, start: 500);

        var thumbs = ImagePlan.Wanted(review, sharpen: false).Where(r => r.Level == ImageLevel.Thumbnail).Select(r => r.Index).ToList();

        Assert.Equal(400, thumbs.Min());
        Assert.Equal(600, thumbs.Max());
    }
}
