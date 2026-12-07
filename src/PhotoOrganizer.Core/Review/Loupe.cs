using PhotoOrganizer.Core.Display;

namespace PhotoOrganizer.Core.Review;

/// <summary>A point on a Photo as a fraction of its width (<see cref="X"/>) and height (<see cref="Y"/>), each 0 to 1, from the top-left corner.</summary>
public readonly record struct PhotoPoint(double X, double Y);

/// <summary>A rectangle of a Photo in its own pixels, upright, from the top-left corner.</summary>
public readonly record struct PhotoRegion(double Left, double Top, double Width, double Height);

/// <summary>A size in pixels.</summary>
public readonly record struct PixelSize(int Width, int Height);

/// <summary>
/// The spot of the Photo that is looked at closely, and how closely. Part of the review state: it does not belong to
/// any one Photo, so it stays where it is from frame to frame and the photographer compares the same spot across a
/// Sequence. On a wide monitor a loupe pane shows it beside the whole Photo; on one that isn't wide, F6 shows the Photo
/// at 100% in place of the whole Photo, around the same spot (see <see cref="Layout"/>).
/// </summary>
/// <remarks>Not thread-safe: the screen calls it from its own thread only.</remarks>
public sealed class Loupe
{
    int paneMagnification = 1;
    bool photoAt100;
    ReviewLayout layout = ReviewLayout.LoupePane;

    /// <summary>Where the loupe is centred, as a fraction of the Photo. Always inside the Photo.</summary>
    public PhotoPoint Spot { get; private set; } = new(0.5, 0.5);

    /// <summary>
    /// Screen pixels per Photo pixel along each side: 1 (100%) or 2 (200%). Without the loupe pane it is always 1; the
    /// loupe pane's zoom is kept for when the window is back on a wide monitor.
    /// </summary>
    public int Magnification => layout == ReviewLayout.LoupePane ? paneMagnification : 1;

    /// <summary>The layout of the monitor the review is on, which decides what F6 does. The screen sets it.</summary>
    public ReviewLayout Layout
    {
        get => layout;
        set
        {
            if (value == layout) return;
            layout = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Whether the whole Photo is on screen: always beside the loupe pane; without it, until F6 switches to 100%.</summary>
    public bool ShowsWholePhoto => layout == ReviewLayout.LoupePane || !photoAt100;

    /// <summary>Whether part of the Photo is on screen pixel for pixel: always in the loupe pane; without it, after F6.</summary>
    public bool ShowsPixels => layout == ReviewLayout.LoupePane || photoAt100;

    /// <summary>Raised after every call that changed the spot, the zoom or the layout.</summary>
    public event EventHandler? Changed;

    /// <summary>Centres the loupe on <paramref name="spot"/>; a point outside the Photo is brought onto its edge.</summary>
    public void MoveSpotTo(PhotoPoint spot)
    {
        var inside = new PhotoPoint(Math.Clamp(spot.X, 0, 1), Math.Clamp(spot.Y, 0, 1));
        if (inside == Spot) return;
        Spot = inside;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// F6. With the loupe pane: switches the loupe between 100% and 200%. Without it: switches the Photo between whole
    /// and 100%. The spot stays.
    /// </summary>
    public void ToggleZoom()
    {
        if (layout == ReviewLayout.LoupePane) paneMagnification = paneMagnification == 1 ? 2 : 1;
        else photoAt100 = !photoAt100;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Takes the spot, zoom and layout of <paramref name="from"/>: when a new review replaces another (after a split),
    /// the photographer goes on looking at the same spot, the same way.
    /// </summary>
    public void CarryOver(Loupe from)
    {
        if (from.Spot == Spot && from.paneMagnification == paneMagnification && from.photoAt100 == photoAt100 && from.layout == layout) return;
        Spot = from.Spot;
        paneMagnification = from.paneMagnification;
        photoAt100 = from.photoAt100;
        layout = from.layout;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The part of a Photo of <paramref name="photoWidth"/>×<paramref name="photoHeight"/> pixels that a view of
    /// <paramref name="viewWidth"/>×<paramref name="viewHeight"/> screen pixels shows at the current zoom. It is centred
    /// on the spot but never runs past the Photo's edges, so near an edge the Photo still fills the view; along a side
    /// where the Photo is smaller than the view, it is the whole Photo. The marker on the whole Photo shows this area.
    /// </summary>
    public PhotoRegion AreaShown(int photoWidth, int photoHeight, double viewWidth, double viewHeight)
    {
        static (double Start, double Length) Along(double spot, int photo, double view)
        {
            double length = Math.Min(photo, view);
            return (Math.Clamp(spot * photo - length / 2, 0, photo - length), length);
        }
        var (left, width) = Along(Spot.X, photoWidth, viewWidth / Magnification);
        var (top, height) = Along(Spot.Y, photoHeight, viewHeight / Magnification);
        return new PhotoRegion(left, top, width, height);
    }

    /// <summary>
    /// The pixel size of <paramref name="photo"/> turned upright, from the full-size JPEG of its first Copy;
    /// null when no Copy is left or its size is not known.
    /// </summary>
    public static PixelSize? UprightSize(ReviewPhoto photo)
    {
        if (photo.Copies.Count == 0) return null;
        var full = photo.Copies[0].FullSize;
        if (full.Width <= 0 || full.Height <= 0) return null;
        // Exif orientations 5 to 8 turn the stored (landscape) JPEG a quarter turn.
        return photo.Orientation is >= 5 and <= 8 ? new PixelSize(full.Height, full.Width) : new PixelSize(full.Width, full.Height);
    }
}
