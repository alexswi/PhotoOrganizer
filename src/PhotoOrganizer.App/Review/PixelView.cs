using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PhotoOrganizer.Core.Review;

namespace PhotoOrganizer.App.Review;

/// <summary>
/// Part of a Photo pixel for pixel: at 100% one Photo pixel per physical screen pixel, whatever the display scaling,
/// at 200% two by two. Centred on the <see cref="Loupe"/>'s spot, kept inside the Photo at its edges; dragging it moves
/// the Photo under it like grabbing a print. The loupe pane shows one; it knows nothing of the pane, so a 100% view in
/// the main area (#8) can use one too.
/// </summary>
sealed class PixelView : Canvas
{
    readonly Loupe loupe;
    readonly Image image = new() { Stretch = Stretch.Fill };
    PixelSize? photo;
    Point dragFrom;
    PhotoPoint dragCentre;
    bool dragging;

    public PixelView(Loupe loupe)
    {
        this.loupe = loupe;
        ClipToBounds = true;
        Background = Brushes.Transparent;   // so a drag can start anywhere, also beside a small Photo
        Cursor = Cursors.SizeAll;
        Children.Add(image);
        SizeChanged += (_, _) => Place();
    }

    /// <summary>Screen pixels per DIP on the monitor the view is on.</summary>
    double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;

    /// <summary>The part of the Photo this view shows, in Photo pixels; null before a Photo with a known size is shown.</summary>
    public PhotoRegion? Area => photo is { } size && ActualWidth > 0
        ? loupe.AreaShown(size.Width, size.Height, ActualWidth * Dpi, ActualHeight * Dpi)
        : null;

    /// <summary>
    /// Shows a Photo of <paramref name="size"/> (upright pixels). <paramref name="bitmap"/> is the image to draw, stretched
    /// to the Photo's size: its every pixel when <paramref name="everyPixel"/>, else a smaller image while that loads.
    /// </summary>
    public void Show(PixelSize? size, BitmapSource? bitmap, bool everyPixel)
    {
        photo = size;
        if (!ReferenceEquals(image.Source, bitmap)) image.Source = bitmap;
        // Exact 1:1 is drawn pixel for pixel; anything stretched is smoothed.
        RenderOptions.SetBitmapScalingMode(image, everyPixel && loupe.Magnification == 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        Place();
    }

    /// <summary>Lays the Photo out again for the current spot and zoom.</summary>
    public void Place()
    {
        if (photo is not { } size || Area is not { } area)
        {
            image.Visibility = Visibility.Collapsed;
            return;
        }
        double dpi = Dpi, scale = loupe.Magnification / dpi;   // DIPs per Photo pixel
        // The centre of the area shown goes to the centre of the view; positions are snapped to whole screen pixels.
        double left = ActualWidth / 2 - (area.Left + area.Width / 2) * scale;
        double top = ActualHeight / 2 - (area.Top + area.Height / 2) * scale;
        image.Width = size.Width * scale;
        image.Height = size.Height * scale;
        SetLeft(image, Math.Round(left * dpi) / dpi);
        SetTop(image, Math.Round(top * dpi) / dpi);
        image.Visibility = Visibility.Visible;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (photo is not { } size || Area is not { } area) return;
        // Start from the centre actually shown, so a drag that starts at an edge moves at once.
        dragCentre = new PhotoPoint((area.Left + area.Width / 2) / size.Width, (area.Top + area.Height / 2) / size.Height);
        dragFrom = e.GetPosition(this);
        dragging = CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!dragging || photo is not { } size) return;
        var at = e.GetPosition(this);
        double scale = loupe.Magnification / Dpi;
        loupe.MoveSpotTo(new PhotoPoint(
            dragCentre.X - (at.X - dragFrom.X) / scale / size.Width,
            dragCentre.Y - (at.Y - dragFrom.Y) / scale / size.Height));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        dragging = false;
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => dragging = false;
}
