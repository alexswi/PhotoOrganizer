using PhotoOrganizer.Core.Identity;

namespace PhotoOrganizer.Tests.Identity;

/// <summary>ADR 0002: size plus a hash of the first and last 64 KB; the name plays no part.</summary>
public class ContentFingerprintTests
{
    static byte[] Content(int size, int seed)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    static ContentFingerprint Of(byte[] bytes) => ContentFingerprint.Of(new MemoryStream(bytes));

    [Fact]
    public void The_same_content_has_the_same_fingerprint()
    {
        Assert.Equal(Of(Content(300_000, 1)), Of(Content(300_000, 1)));
    }

    [Fact]
    public void A_change_in_the_last_64_kb_changes_the_fingerprint()
    {
        var a = Content(300_000, 1);
        var b = (byte[])a.Clone();
        b[^1] ^= 0xFF;

        Assert.NotEqual(Of(a), Of(b));
    }

    [Fact]
    public void A_change_between_the_first_and_last_64_kb_is_not_seen()
    {
        // Accepted by ADR 0002: reading only the edges keeps a first scan under 1 GB; removal always compares byte for byte.
        var a = Content(300_000, 1);
        var b = (byte[])a.Clone();
        b[150_000] ^= 0xFF;

        Assert.Equal(Of(a), Of(b));
    }

    [Fact]
    public void A_small_file_is_hashed_whole()
    {
        var a = Content(100_000, 1);
        var b = (byte[])a.Clone();
        b[70_000] ^= 0xFF;

        Assert.NotEqual(Of(a), Of(b));
    }

    [Fact]
    public void Files_of_different_size_differ()
    {
        var a = Content(300_000, 1);
        var b = a.Concat(new byte[] { 0 }).ToArray();
        Array.Copy(a, a.Length - 65_536, b, b.Length - 65_536, 65_536);   // same last 64 KB

        Assert.NotEqual(Of(a), Of(b));
    }
}
