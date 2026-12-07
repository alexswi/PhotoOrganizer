using PhotoOrganizer.Core;
using PhotoOrganizer.Core.Cr3;
using PhotoOrganizer.Core.Display;
using PhotoOrganizer.Core.Review;

namespace PhotoOrganizer.Tests.Review;

/// <summary>
/// The spot the loupe looks at and its zoom. Sizes are those of an EOS R5 Photo (8192×5464) and the loupe pane as drawn
/// on the 21:9 monitor (1168×1368 screen pixels).
/// </summary>
public class LoupeTests
{
    static readonly Camera R5 = new("Canon EOS R5", null);
    const int PhotoWidth = 8192, PhotoHeight = 5464;
    const double PaneWidth = 1168, PaneHeight = 1368;

    static ReviewPhoto Photo(long id, int orientation = 1, int fullWidth = PhotoWidth, int fullHeight = PhotoHeight) =>
        new(id, new DateTime(2025, 8, 12, 9, 0, 0).AddMilliseconds(id * 100), R5, orientation,
            [new PhotoCopy($@"C:\cards\{id}.CR3", default, default, new EmbeddedJpeg(1000, 5, fullWidth, fullHeight))]);

    static ReviewState Review() => new(new SessionSummary(1, null, default, default, 3), [Photo(1), Photo(2), Photo(3)]);

    [Fact]
    public void The_loupe_starts_at_100_percent_on_the_middle_of_the_photo()
    {
        var loupe = new Loupe();

        Assert.Equal(1, loupe.Magnification);
        Assert.Equal(new PhotoPoint(0.5, 0.5), loupe.Spot);
        Assert.Equal(new PhotoRegion(3512, 2048, 1168, 1368), loupe.AreaShown(PhotoWidth, PhotoHeight, PaneWidth, PaneHeight));
    }

    [Fact]
    public void The_spot_carries_over_from_frame_to_frame()
    {
        var review = Review();
        review.Loupe.MoveSpotTo(new PhotoPoint(0.25, 0.75));
        review.Loupe.ToggleZoom();

        review.NextPhoto();
        review.NextPhoto();
        review.PreviousPhoto();

        Assert.Equal(new PhotoPoint(0.25, 0.75), review.Loupe.Spot);
        Assert.Equal(2, review.Loupe.Magnification);
    }

    [Fact]
    public void After_a_split_the_new_review_carries_on_with_the_same_spot_and_zoom()
    {
        var before = Review();
        before.Loupe.MoveSpotTo(new PhotoPoint(0.3, 0.6));
        before.Loupe.ToggleZoom();
        var after = Review();

        after.Loupe.CarryOver(before.Loupe);

        Assert.Equal(new PhotoPoint(0.3, 0.6), after.Loupe.Spot);
        Assert.Equal(2, after.Loupe.Magnification);
    }

    [Fact]
    public void Zoom_switches_between_100_and_200_percent()
    {
        var loupe = new Loupe();
        int changes = 0;
        loupe.Changed += (_, _) => changes++;

        loupe.ToggleZoom();
        Assert.Equal(2, loupe.Magnification);
        loupe.ToggleZoom();
        Assert.Equal(1, loupe.Magnification);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void With_the_loupe_pane_the_whole_photo_and_the_100_percent_view_are_both_always_on_screen()
    {
        var loupe = new Loupe { Layout = ReviewLayout.LoupePane };

        Assert.True(loupe.ShowsWholePhoto);
        Assert.True(loupe.ShowsPixels);
        loupe.ToggleZoom();
        Assert.True(loupe.ShowsWholePhoto);
        Assert.True(loupe.ShowsPixels);
        Assert.Equal(2, loupe.Magnification);
    }

    [Fact]
    public void Without_the_loupe_pane_F6_switches_the_photo_between_whole_and_100_percent()
    {
        var loupe = new Loupe { Layout = ReviewLayout.NoLoupePane };
        int changes = 0;
        loupe.Changed += (_, _) => changes++;

        Assert.True(loupe.ShowsWholePhoto);
        Assert.False(loupe.ShowsPixels);

        loupe.ToggleZoom();
        Assert.False(loupe.ShowsWholePhoto);
        Assert.True(loupe.ShowsPixels);
        Assert.Equal(1, loupe.Magnification);

        loupe.ToggleZoom();
        Assert.True(loupe.ShowsWholePhoto);
        Assert.False(loupe.ShowsPixels);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Without_the_loupe_pane_100_percent_fills_the_photo_area_around_the_spot()
    {
        // The photo area of a 16:9 monitor (2560×1440) beside the strip, above the bottom bar.
        var loupe = new Loupe { Layout = ReviewLayout.NoLoupePane };
        loupe.ToggleZoom();

        Assert.Equal(new PhotoRegion(2926, 2048, 2340, 1368), loupe.AreaShown(PhotoWidth, PhotoHeight, 2340, 1368));
    }

    [Fact]
    public void Without_the_loupe_pane_the_view_is_at_100_percent_even_if_the_loupe_was_zoomed_to_200()
    {
        var loupe = new Loupe { Layout = ReviewLayout.LoupePane };
        loupe.ToggleZoom();

        loupe.Layout = ReviewLayout.NoLoupePane;
        loupe.ToggleZoom();
        Assert.Equal(1, loupe.Magnification);

        // Back on the wide monitor, the loupe is at 200% again.
        loupe.Layout = ReviewLayout.LoupePane;
        Assert.Equal(2, loupe.Magnification);
    }

    [Fact]
    public void Without_the_loupe_pane_the_spot_and_the_100_percent_view_carry_over_from_frame_to_frame()
    {
        var review = Review();
        review.Loupe.Layout = ReviewLayout.NoLoupePane;
        review.Loupe.MoveSpotTo(new PhotoPoint(0.25, 0.75));
        review.Loupe.ToggleZoom();

        review.NextPhoto();
        review.NextPhoto();
        review.PreviousPhoto();

        Assert.Equal(new PhotoPoint(0.25, 0.75), review.Loupe.Spot);
        Assert.True(review.Loupe.ShowsPixels);
        Assert.False(review.Loupe.ShowsWholePhoto);
    }

    [Fact]
    public void After_a_split_without_the_loupe_pane_the_new_review_stays_at_100_percent()
    {
        var before = Review();
        before.Loupe.Layout = ReviewLayout.NoLoupePane;
        before.Loupe.MoveSpotTo(new PhotoPoint(0.3, 0.6));
        before.Loupe.ToggleZoom();
        var after = Review();

        after.Loupe.CarryOver(before.Loupe);

        Assert.Equal(ReviewLayout.NoLoupePane, after.Loupe.Layout);
        Assert.Equal(new PhotoPoint(0.3, 0.6), after.Loupe.Spot);
        Assert.True(after.Loupe.ShowsPixels);
        Assert.False(after.Loupe.ShowsWholePhoto);
    }

    [Fact]
    public void Setting_the_layout_the_loupe_already_has_announces_nothing()
    {
        var loupe = new Loupe();
        int changes = 0;
        loupe.Changed += (_, _) => changes++;

        loupe.Layout = ReviewLayout.LoupePane;
        loupe.Layout = ReviewLayout.NoLoupePane;
        loupe.Layout = ReviewLayout.NoLoupePane;

        Assert.Equal(1, changes);
    }

    [Fact]
    public void At_200_percent_the_loupe_covers_a_quarter_of_the_area_around_the_same_spot()
    {
        var loupe = new Loupe();
        loupe.ToggleZoom();

        Assert.Equal(new PhotoRegion(3804, 2390, 584, 684), loupe.AreaShown(PhotoWidth, PhotoHeight, PaneWidth, PaneHeight));
    }

    [Theory]
    [InlineData(0.0, 0.0, 0, 0)]
    [InlineData(0.02, 0.03, 0, 0)]
    [InlineData(1.0, 1.0, 7024, 4096)]
    [InlineData(0.99, 0.0, 7024, 0)]
    public void Near_the_edges_the_area_shown_stays_inside_the_photo(double x, double y, double left, double top)
    {
        var loupe = new Loupe();
        loupe.MoveSpotTo(new PhotoPoint(x, y));

        Assert.Equal(new PhotoRegion(left, top, 1168, 1368), loupe.AreaShown(PhotoWidth, PhotoHeight, PaneWidth, PaneHeight));
    }

    [Fact]
    public void At_200_percent_the_area_also_stays_inside_the_photo_at_its_far_corner()
    {
        var loupe = new Loupe();
        loupe.MoveSpotTo(new PhotoPoint(1, 1));
        loupe.ToggleZoom();

        Assert.Equal(new PhotoRegion(7608, 4780, 584, 684), loupe.AreaShown(PhotoWidth, PhotoHeight, PaneWidth, PaneHeight));
    }

    [Fact]
    public void A_photo_smaller_than_the_pane_is_shown_whole_along_that_side()
    {
        var loupe = new Loupe();
        loupe.MoveSpotTo(new PhotoPoint(0.75, 0.1));

        Assert.Equal(new PhotoRegion(0, 0, 1000, 800), loupe.AreaShown(1000, 800, PaneWidth, PaneHeight));
        Assert.Equal(new PhotoRegion(5560, 0, 1168, 5464), loupe.AreaShown(PhotoWidth, PhotoHeight, PaneWidth, 6000));
    }

    [Fact]
    public void A_spot_set_outside_the_photo_is_brought_onto_its_edge()
    {
        var loupe = new Loupe();

        loupe.MoveSpotTo(new PhotoPoint(-0.4, 1.7));

        Assert.Equal(new PhotoPoint(0, 1), loupe.Spot);
    }

    [Fact]
    public void Moving_the_spot_to_where_it_already_is_announces_nothing()
    {
        var loupe = new Loupe();
        int changes = 0;
        loupe.Changed += (_, _) => changes++;

        loupe.MoveSpotTo(new PhotoPoint(0.5, 0.5));
        loupe.MoveSpotTo(new PhotoPoint(0.6, 0.5));

        Assert.Equal(1, changes);
    }

    [Fact]
    public void A_photo_turned_upright_is_as_tall_as_its_stored_jpeg_is_wide()
    {
        Assert.Equal(new PixelSize(8192, 5464), Loupe.UprightSize(Photo(1, orientation: 1)));
        Assert.Equal(new PixelSize(5464, 8192), Loupe.UprightSize(Photo(1, orientation: 6)));
        Assert.Equal(new PixelSize(5464, 8192), Loupe.UprightSize(Photo(1, orientation: 8)));
        Assert.Equal(new PixelSize(8192, 5464), Loupe.UprightSize(Photo(1, orientation: 3)));
    }

    [Fact]
    public void A_photo_with_no_copy_left_has_no_size()
    {
        var photo = new ReviewPhoto(1, default, R5, 1, []);

        Assert.Null(Loupe.UprightSize(photo));
        Assert.Null(Loupe.UprightSize(Photo(2, fullWidth: 0, fullHeight: 0)));
    }
}
