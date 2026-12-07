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
/// Sequence. Shown by the loupe pane beside the whole Photo on a wide monitor; the 100% view of a narrower monitor
/// (#8) uses the same spot.
/// </summary>
/// <remarks>Not thread-safe: the screen calls it from its own thread only.</remarks>
public sealed class Loupe
{
    /// <summary>Where the loupe is centred, as a fraction of the Photo. Always inside the Photo.</summary>
    public PhotoPoint Spot { get; private set; } = new(0.5, 0.5);

    /// <summary>Screen pixels per Photo pixel along each side: 1 (100%) or 2 (200%).</summary>
    public int Magnification { get; private set; } = 1;

    /// <summary>Raised after every call that changed the spot or the zoom.</summary>
    public event EventHandler? Changed;

    /// <summary>Centres the loupe on <paramref name="spot"/>; a point outside the Photo is brought onto its edge.</summary>
    public void MoveSpotTo(PhotoPoint spot)
    {
        var inside = new PhotoPoint(Math.Clamp(spot.X, 0, 1), Math.Clamp(spot.Y, 0, 1));
        if (inside == Spot) return;
        Spot = inside;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>F6: switches between 100% and 200%. The spot stays.</summary>
    public void ToggleZoom()
    {
        Magnification = Magnification == 1 ? 2 : 1;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Takes the spot and zoom of <paramref name="from"/>: when a new review replaces another (after a split), the
    /// photographer goes on looking at the same spot.
    /// </summary>
    public void CarryOver(Loupe from)
    {
        if (from.Spot == Spot && from.Magnification == Magnification) return;
        Spot = from.Spot;
        Magnification = from.Magnification;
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
