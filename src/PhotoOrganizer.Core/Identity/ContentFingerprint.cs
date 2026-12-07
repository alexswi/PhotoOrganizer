using System.Security.Cryptography;

namespace PhotoOrganizer.Core.Identity;

/// <summary>
/// Identifies a Photo by content (ADR 0002): the file size plus a SHA-256 hash of the first and last 64 KB.
/// A file of 128 KB or less is hashed whole. The file name plays no part.
/// A match is proof enough to show a Photo once and to carry a decision across its Copies,
/// never to remove a file: that needs a byte-for-byte comparison.
/// </summary>
public sealed record ContentFingerprint(long Size, string Hash)
{
    public const int EdgeLength = 64 * 1024;

    public static ContentFingerprint Of(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.RandomAccess);
        return Of(stream);
    }

    /// <summary>Reads at most 128 KB from a seekable stream; the stream's position is moved.</summary>
    public static ContentFingerprint Of(Stream stream)
    {
        long size = stream.Length;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        if (size <= 2L * EdgeLength)
        {
            var all = new byte[size];
            stream.Position = 0;
            stream.ReadExactly(all);
            sha.AppendData(all);
        }
        else
        {
            var edge = new byte[EdgeLength];
            stream.Position = 0;
            stream.ReadExactly(edge);
            sha.AppendData(edge);
            stream.Position = size - EdgeLength;
            stream.ReadExactly(edge);
            sha.AppendData(edge);
        }
        return new ContentFingerprint(size, Convert.ToHexString(sha.GetHashAndReset()));
    }
}
