namespace PhotoOrganizer.Core.Review;

/// <summary>The decoded images the review works with.</summary>
public enum ImageLevel
{
    /// <summary>The embedded thumbnail, for the strip.</summary>
    Thumbnail,
    /// <summary>The embedded preview: shown at once, and enough on its own when the photo is shown small.</summary>
    Preview,
    /// <summary>The full-size embedded JPEG decoded down to the size it is shown at: the sharper image that replaces the preview.</summary>
    Fit,
    /// <summary>Every pixel of the full-size embedded JPEG, for the loupe at 100%.</summary>
    Full,
}

/// <summary>One image to decode: a Photo (by its position in the review) at one level.</summary>
public readonly record struct ImageRequest(int Index, ImageLevel Level);

/// <summary>
/// Which images the review loads, in what order, and which it drops. Pure logic over the review state:
/// the screen decodes what <see cref="Wanted"/> lists, most urgent first, and drops whatever <see cref="Keeps"/> refuses.
/// Because both follow the current Photo, holding a key down through a long Session keeps memory flat.
/// </summary>
public static class ImagePlan
{
    /// <summary>How many Photos ahead, in the direction of travel, get their preview loaded.</summary>
    public const int PreviewsAhead = 4;
    /// <summary>How many Photos ahead get their sharper image loaded.</summary>
    public const int SharpAhead = 2;
    /// <summary>How far from the current Photo the strip loads thumbnails, for a very long Sequence.</summary>
    public const int ThumbnailReach = 100;

    // An image this far from the current Photo, or further, is dropped. A little beyond what is loaded ahead,
    // so stepping back and forth does not decode the same image again.
    // A full-size image is large (well over 100 MB for an EOS R5), so only the current Photo and its neighbours are held.
    const int KeepFull = 1, KeepFit = 3, KeepPreview = 6, KeepThumbnail = 150;

    /// <summary>
    /// The images to have decoded now, most urgent first: the current Photo (preview, then the sharper image),
    /// the thumbnails of its Sequence, the Photos ahead in the direction of travel, and the one just behind.
    /// </summary>
    /// <param name="sharpen">True when the photo is shown larger than the preview, so the full-size JPEG is worth decoding.</param>
    /// <param name="everyPixel">True when a 100% view (the loupe) is shown, so every pixel of the current Photo is
    /// wanted, and of the next one ahead.</param>
    public static IReadOnlyList<ImageRequest> Wanted(ReviewState review, bool sharpen, bool everyPixel = false)
    {
        int current = review.Current, d = review.Direction;
        var list = new List<ImageRequest>();
        void Add(int index, ImageLevel level)
        {
            if (index >= 0 && index < review.Photos.Count) list.Add(new ImageRequest(index, level));
        }

        Add(current, ImageLevel.Preview);
        if (sharpen) Add(current, ImageLevel.Fit);
        if (everyPixel) Add(current, ImageLevel.Full);
        var sequence = review.CurrentSequence;
        for (int i = Math.Max(sequence.Start, current - ThumbnailReach); i < Math.Min(sequence.End, current + ThumbnailReach + 1); i++)
            Add(i, ImageLevel.Thumbnail);
        for (int k = 1; k <= PreviewsAhead; k++) Add(current + k * d, ImageLevel.Preview);
        if (sharpen)
            for (int k = 1; k <= SharpAhead; k++) Add(current + k * d, ImageLevel.Fit);
        if (everyPixel) Add(current + d, ImageLevel.Full);
        Add(current - d, ImageLevel.Preview);
        return list;
    }

    /// <summary>Whether a decoded image is still worth holding in memory. Every image <see cref="Wanted"/> lists is kept.</summary>
    public static bool Keeps(ReviewState review, int index, ImageLevel level)
    {
        int distance = Math.Abs(index - review.Current);
        return level switch
        {
            ImageLevel.Full => distance <= KeepFull,
            ImageLevel.Fit => distance <= KeepFit,
            ImageLevel.Preview => distance <= KeepPreview,
            _ => distance <= KeepThumbnail,
        };
    }
}
