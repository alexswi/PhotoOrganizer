using PhotoOrganizer.Core.Cr3;

namespace PhotoOrganizer.Core.Review;

/// <summary>The three ready-made JPEGs a CR3 file carries. The review never decodes raw sensor data.</summary>
public enum EmbeddedImage
{
    /// <summary>About 160×120.</summary>
    Thumbnail,
    /// <summary>About 1620×1080.</summary>
    Preview,
    /// <summary>Every pixel of the photo (8192×5464 on an EOS R5).</summary>
    FullSize,
}

/// <summary>The bytes of one embedded JPEG and its pixel size as stored (always landscape; the Photo's orientation says how to turn it).</summary>
public sealed record JpegBytes(byte[] Jpeg, int Width, int Height);

/// <summary>No Copy of a Photo can be read at the moment. The message says why, in words for the photographer.</summary>
public sealed class PhotoUnreadableException(string message) : IOException(message);

/// <summary>
/// Reads a Photo's embedded JPEGs for the review. Touches only the files, never the library, so it is safe to call
/// from any thread. Only the bytes of the one JPEG are read.
/// </summary>
public static class PhotoImages
{
    /// <summary>
    /// Reads <paramref name="which"/> from the first Copy of <paramref name="photo"/> that can be read.
    /// </summary>
    /// <exception cref="PhotoUnreadableException">No Copy is left, or none can be read now; the message says why for the first Copy.</exception>
    public static JpegBytes Read(ReviewPhoto photo, EmbeddedImage which)
    {
        if (photo.Copies.Count == 0) throw new PhotoUnreadableException("No copy of this photo is left.");
        string? firstReason = null;
        foreach (var copy in photo.Copies)
        {
            var jpeg = which switch
            {
                EmbeddedImage.Thumbnail => copy.Thumbnail,
                EmbeddedImage.Preview => copy.Preview,
                _ => copy.FullSize,
            };
            try
            {
                return new JpegBytes(ReadAt(copy.Path, jpeg), jpeg.Width, jpeg.Height);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                firstReason ??= Reason(copy, e);
            }
        }
        throw new PhotoUnreadableException(firstReason!);
    }

    sealed class ChangedFileException() : IOException("The file has changed since it was scanned.");

    static byte[] ReadAt(string path, EmbeddedJpeg jpeg)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.RandomAccess);
        if (jpeg.Length < 3 || jpeg.Offset < 0 || jpeg.Offset + jpeg.Length > stream.Length) throw new ChangedFileException();
        var bytes = new byte[jpeg.Length];
        stream.Position = jpeg.Offset;
        stream.ReadExactly(bytes);
        if (bytes[0] != 0xFF || bytes[1] != 0xD8 || bytes[2] != 0xFF) throw new ChangedFileException();
        return bytes;
    }

    static string Reason(PhotoCopy copy, Exception e)
    {
        var path = copy.Path;
        // A Source that is not there (a card out of the reader) is not the same as a file that was deleted.
        var missing = copy.Source is { } source && !Directory.Exists(source) ? source
            : Path.GetPathRoot(path) is { Length: > 0 } root && !Directory.Exists(root) ? root
            : null;
        if (missing != null) return $"{missing} is not connected, so {path} can't be read.";
        return e switch
        {
            FileNotFoundException or DirectoryNotFoundException => $"{path} is gone.",
            ChangedFileException => $"{path} has changed since it was scanned.",
            _ => $"{path} can't be read: {e.Message}",
        };
    }
}
