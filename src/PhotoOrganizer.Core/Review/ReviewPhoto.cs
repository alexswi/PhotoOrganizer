using PhotoOrganizer.Core.Cr3;

namespace PhotoOrganizer.Core.Review;

/// <summary>
/// One Copy of a Photo as the review reads its images: the file, where its embedded JPEGs sit, and the Source
/// it was found in (null if no known Source holds it), so the review can say a card is not connected.
/// </summary>
public sealed record PhotoCopy(string Path, EmbeddedJpeg Thumbnail, EmbeddedJpeg Preview, EmbeddedJpeg FullSize, string? Source = null);

/// <summary>
/// A Photo as the review shows it. <see cref="Copies"/> are the files known to hold it, in the order the review
/// tries them; it is empty when no Copy is left.
/// </summary>
public sealed record ReviewPhoto(long Id, DateTime CaptureTime, Camera Camera, int Orientation, IReadOnlyList<PhotoCopy> Copies)
{
    /// <summary>The file name of the first Copy, or null when no Copy is left.</summary>
    public string? FileName => Copies.Count > 0 ? System.IO.Path.GetFileName(Copies[0].Path) : null;
}
