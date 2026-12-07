namespace PhotoOrganizer.Core.Cr3;

/// <summary>The camera that took a Photo. Two bodies of the same model differ by serial number.</summary>
public sealed record Camera(string Model, string? SerialNumber);

/// <summary>Where a ready-made JPEG sits inside a CR3 file, and its pixel size as stored (always landscape).</summary>
public readonly record struct EmbeddedJpeg(long Offset, int Length, int Width, int Height);

/// <summary>
/// What the app needs from one CR3 file.
/// <see cref="CaptureTime"/> is the camera's own wall-clock time with fractions of a second, exactly as written:
/// never converted to UTC and never taken from the file system.
/// <see cref="Orientation"/> is the Exif value (1 upright, 3 upside down, 6 turn 90° clockwise, 8 turn 90° anticlockwise).
/// </summary>
public sealed record Cr3Metadata(
    DateTime CaptureTime,
    Camera Camera,
    int Orientation,
    EmbeddedJpeg Thumbnail,
    EmbeddedJpeg Preview,
    EmbeddedJpeg FullSize);

/// <summary>The file is not a CR3 file the app can read, or lacks something the app needs.</summary>
public sealed class Cr3FormatException(string message) : IOException(message);
