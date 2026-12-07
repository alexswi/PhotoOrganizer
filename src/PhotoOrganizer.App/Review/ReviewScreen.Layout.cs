using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using PhotoOrganizer.Core.Display;

namespace PhotoOrganizer.App.Review;

/// <summary>
/// The two layouts of the review: with the loupe pane on a wide monitor, without it on one that isn't wide (where F6
/// switches the photo between whole and 100%, and a navigator shows where the 100% view is).
/// </summary>
public partial class ReviewScreen
{
    // What the last full redraw was for: a change to either needs other images and other views.
    ReviewLayout shownLayout;
    bool shownPixels;

    /// <summary>Tells the loupe the layout of the monitor the window is on now (it may have moved to another one).</summary>
    void ChooseLayout()
    {
        var window = Window.GetWindow(this);
        var monitor = (window != null ? Monitors.Area(window) : null)
            // Windows cannot say: the window fills its monitor, so it has the same shape.
            ?? new MonitorArea("", 0, 0, (int)Math.Round(ActualWidth), (int)Math.Round(ActualHeight));
        review.Loupe.Layout = ReviewLayouts.For(monitor);
    }

    void OnLoupeChanged()
    {
        if (review.Loupe.Layout != shownLayout || review.Loupe.ShowsPixels != shownPixels) Show();
        else ShowLoupe();
    }

    /// <summary>Opens or closes the loupe column, and shows the whole photo or the photo at 100% in its place.</summary>
    void ShowLayout()
    {
        var loupe = review.Loupe;
        shownLayout = loupe.Layout;
        shownPixels = loupe.ShowsPixels;
        bool pane = loupe.Layout == ReviewLayout.LoupePane;

        LoupePane.Visibility = pane ? Visibility.Visible : Visibility.Collapsed;
        LoupeColumn.Width = pane ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        // With the pane, SizeWholeColumn gives the whole photo its width; without it, it takes everything beside the strip.
        if (!pane) WholeColumn.Width = new GridLength(1, GridUnitType.Star);
        zoomKeyAction.Text = pane ? "Zoom" : "100%";

        WholePhoto.Visibility = MarkerLayer.Visibility = loupe.ShowsWholePhoto ? Visibility.Visible : Visibility.Collapsed;
        var inPlace = !pane && loupe.ShowsPixels ? Visibility.Visible : Visibility.Collapsed;
        PixelsInPlace.Visibility = Navigator.Visibility = inPlace;
        ZoomChip.Visibility = pane ? Visibility.Collapsed : Visibility.Visible;
        ZoomChipText.Text = loupe.ShowsPixels ? "100%" : "Whole photo";
    }

    /// <summary>
    /// The navigator in the corner of the 100% view: the whole photo, small, with a marker over the area on screen.
    /// It shows the same image as the whole photo would.
    /// </summary>
    void ShowNavigator()
    {
        if (Navigator.Visibility != Visibility.Visible || WholePhoto.Source is not BitmapSource shown || CurrentSize(shown) is not { } size)
        {
            NavigatorPhoto.Source = null;
            NavigatorMarker.Visibility = Visibility.Collapsed;
            return;
        }
        if (!ReferenceEquals(NavigatorPhoto.Source, shown)) NavigatorPhoto.Source = shown;
        NavigatorPhoto.Stretch = WholePhoto.Stretch;
        // Fitted inside the 1 px border, centred.
        double roomWidth = Navigator.Width - 2, roomHeight = Navigator.Height - 2, aspect = (double)size.Width / size.Height;
        double width = Math.Min(roomWidth, roomHeight * aspect), height = width / aspect;
        NavigatorPhoto.Width = NavigatorMarkerLayer.Width = width;
        NavigatorPhoto.Height = NavigatorMarkerLayer.Height = height;

        if (pixelsInPlace.Area is not { } area)
        {
            NavigatorMarker.Visibility = Visibility.Collapsed;
            return;
        }
        double scale = width / size.Width;
        Canvas.SetLeft(NavigatorMarker, area.Left * scale);
        Canvas.SetTop(NavigatorMarker, area.Top * scale);
        // Never smaller than its own border, so a tiny area still shows.
        NavigatorMarker.Width = Math.Max(area.Width * scale, 6);
        NavigatorMarker.Height = Math.Max(area.Height * scale, 6);
        NavigatorMarker.Visibility = Visibility.Visible;
    }
}
