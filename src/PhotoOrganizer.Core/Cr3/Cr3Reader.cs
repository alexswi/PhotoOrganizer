using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace PhotoOrganizer.Core.Cr3;

/// <summary>
/// Reads a Canon CR3 file's metadata and the positions of its three embedded JPEGs without loading the file whole:
/// only the box headers, the small moov box and the head of the preview box are read.
/// </summary>
/// <remarks>
/// A CR3 file is an ISO base media file. The parts used here:
/// <list type="bullet">
/// <item><c>moov/uuid(Canon)/CMT1</c>: a TIFF block (IFD0) with the camera model (0x0110) and orientation (0x0112).</item>
/// <item><c>moov/uuid(Canon)/CMT2</c>: a TIFF block (Exif IFD) with the capture time (0x9003), its fraction (0x9291) and the body serial (0xA431).</item>
/// <item><c>moov/uuid(Canon)/THMB</c>: the 160×120 thumbnail JPEG.</item>
/// <item>top-level <c>uuid(preview)/PRVW</c>: the 1620×1080 preview JPEG.</item>
/// <item>the first <c>trak</c>: the full-size JPEG, its size in <c>CRAW</c>, its offset in <c>co64</c> and length in <c>stsz</c>.</item>
/// </list>
/// </remarks>
public static class Cr3Reader
{
    static readonly byte[] CanonUuid = Convert.FromHexString("85C0B687820F11E08111F4CE462B6A48");
    static readonly byte[] PreviewUuid = Convert.FromHexString("EAF42B5E1C984B88B9FBB7DC406E4D16");
    const int MaxMoovSize = 16 * 1024 * 1024;

    public static Cr3Metadata Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.RandomAccess);
        return Read(stream);
    }

    /// <summary>Reads from a seekable stream; the stream's position is moved.</summary>
    public static Cr3Metadata Read(Stream stream)
    {
        var found = new Found();
        long pos = 0, length = stream.Length;
        bool first = true;
        Span<byte> header = stackalloc byte[16];
        while (pos + 8 <= length)
        {
            stream.Position = pos;
            stream.ReadExactly(header[..8]);
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            string type = Encoding.ASCII.GetString(header[4..8]);
            int headerSize = 8;
            if (size == 1)
            {
                stream.ReadExactly(header[8..16]);
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(header[8..]);
                headerSize = 16;
            }
            else if (size == 0) size = length - pos;
            if (size < headerSize || pos + size > length) throw new Cr3FormatException($"Broken box '{type}' at {pos}");

            if (first)
            {
                if (type != "ftyp" || size < 12) throw new Cr3FormatException("Not an ISO media file");
                var brand = new byte[4];
                stream.ReadExactly(brand);
                if (Encoding.ASCII.GetString(brand) != "crx ") throw new Cr3FormatException("Not a Canon CR3 file");
                first = false;
            }
            else if (type == "moov")
            {
                if (size > MaxMoovSize) throw new Cr3FormatException("moov box too large");
                var moov = new byte[size - headerSize];
                stream.ReadExactly(moov);
                WalkMoov(moov, 0, moov.Length, pos + headerSize, found, trakDepth: 0);
            }
            else if (type == "uuid" && size >= headerSize + 16 + 8 + 24)
            {
                var head = new byte[16 + 8 + 24];
                stream.ReadExactly(head);
                if (head.AsSpan(0, 16).SequenceEqual(PreviewUuid)) ReadPreview(head.AsSpan(16), pos + headerSize + 16, found);
            }
            else if (type == "mdat") break;
            pos += size;
        }

        if (first) throw new Cr3FormatException("Empty file");
        if (found.CaptureTime is not { } captureTime) throw new Cr3FormatException("No capture time");
        if (found.Thumbnail is not { } thumbnail) throw new Cr3FormatException("No thumbnail JPEG");
        if (found.Preview is not { } preview) throw new Cr3FormatException("No preview JPEG");
        if (found.FullOffset == 0 || found.FullLength == 0) throw new Cr3FormatException("No full-size JPEG");
        return new Cr3Metadata(
            captureTime,
            new Camera(found.Model ?? "", found.Serial),
            found.Orientation,
            thumbnail,
            preview,
            new EmbeddedJpeg(found.FullOffset, found.FullLength, found.FullWidth, found.FullHeight));
    }

    sealed class Found
    {
        public DateTime? CaptureTime;
        public string? Model, Serial;
        public int Orientation = 1;
        public EmbeddedJpeg? Thumbnail, Preview;
        public long FullOffset;
        public int FullLength, FullWidth, FullHeight, Traks;
    }

    // Walks the boxes inside moov. fileBase is the file offset of b[0].
    static void WalkMoov(byte[] b, int start, int end, long fileBase, Found f, int trakDepth)
    {
        int pos = start;
        while (pos + 8 <= end)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(pos));
            string type = Encoding.ASCII.GetString(b, pos + 4, 4);
            if (size < 8 || pos + size > end) break;
            int body = pos + 8, boxEnd = pos + (int)size;
            bool inFirstTrak = f.Traks == 1 && trakDepth > 0;
            switch (type)
            {
                case "trak":
                    f.Traks++;
                    WalkMoov(b, body, boxEnd, fileBase, f, trakDepth + 1);
                    break;
                case "mdia" or "minf" or "stbl":
                    WalkMoov(b, body, boxEnd, fileBase, f, trakDepth);
                    break;
                case "uuid" when boxEnd - body >= 16 && b.AsSpan(body, 16).SequenceEqual(CanonUuid):
                    WalkMoov(b, body + 16, boxEnd, fileBase, f, trakDepth);
                    break;
                case "CMT1":
                    ReadIfd0(b.AsSpan(body, boxEnd - body), f);
                    break;
                case "CMT2":
                    ReadExif(b.AsSpan(body, boxEnd - body), f);
                    break;
                case "THMB":
                    f.Thumbnail = ReadThumbnail(b.AsSpan(body, boxEnd - body), fileBase + body);
                    break;
                case "stsd" when inFirstTrak && boxEnd - body >= 44:
                    // version/flags, entry count, then the CRAW sample entry: 8-byte header, 8 + 16 bytes before width and height.
                    f.FullWidth = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(body + 40));
                    f.FullHeight = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(body + 42));
                    break;
                case "stsz" when inFirstTrak && boxEnd - body >= 12:
                    uint fixedSize = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(body + 4));
                    f.FullLength = (int)(fixedSize != 0 || boxEnd - body < 16 ? fixedSize : BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(body + 12)));
                    break;
                case "co64" when inFirstTrak && boxEnd - body >= 16:
                    f.FullOffset = (long)BinaryPrimitives.ReadUInt64BigEndian(b.AsSpan(body + 8));
                    break;
                case "stco" when inFirstTrak && boxEnd - body >= 12:
                    f.FullOffset = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(body + 8));
                    break;
            }
            pos = boxEnd;
        }
    }

    // THMB body: version/flags (4), width (2), height (2), JPEG length (4), 4 unknown bytes, then the JPEG.
    static EmbeddedJpeg? ReadThumbnail(ReadOnlySpan<byte> body, long fileOffset)
    {
        if (body.Length < 16 + 3 || !IsJpegStart(body[16..])) return null;
        int width = BinaryPrimitives.ReadUInt16BigEndian(body[4..]);
        int height = BinaryPrimitives.ReadUInt16BigEndian(body[6..]);
        int length = (int)BinaryPrimitives.ReadUInt32BigEndian(body[8..]);
        if (length <= 0 || 16 + length > body.Length) return null;
        return new EmbeddedJpeg(fileOffset + 16, length, width, height);
    }

    // Preview uuid body: 8 bytes, then the PRVW box: header (8), version/flags (4), 2 unknown, width (2), height (2), 2 unknown,
    // JPEG length (4), then the JPEG.
    static void ReadPreview(ReadOnlySpan<byte> head, long fileOffset, Found f)
    {
        var prvw = head[8..];
        if (Encoding.ASCII.GetString(prvw[4..8]) != "PRVW") return;
        int width = BinaryPrimitives.ReadUInt16BigEndian(prvw[14..]);
        int height = BinaryPrimitives.ReadUInt16BigEndian(prvw[16..]);
        int length = (int)BinaryPrimitives.ReadUInt32BigEndian(prvw[20..]);
        if (length > 0) f.Preview = new EmbeddedJpeg(fileOffset + 8 + 24, length, width, height);
    }

    static bool IsJpegStart(ReadOnlySpan<byte> b) => b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;

    static void ReadIfd0(ReadOnlySpan<byte> tiff, Found f)
    {
        foreach (var (tag, value) in Entries(tiff))
        {
            if (tag == 0x0110) f.Model = value.Text(tiff);
            else if (tag == 0x0112) f.Orientation = value.Short(tiff);
        }
    }

    static void ReadExif(ReadOnlySpan<byte> tiff, Found f)
    {
        string? stamp = null, fraction = null;
        foreach (var (tag, value) in Entries(tiff))
        {
            if (tag == 0x9003) stamp = value.Text(tiff);
            else if (tag == 0x9291) fraction = value.Text(tiff);
            else if (tag == 0xA431) f.Serial = value.Text(tiff) is { Length: > 0 } s ? s : null;
        }
        if (stamp == null || !DateTime.TryParseExact(stamp, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)) return;
        f.CaptureTime = when.AddTicks(FractionTicks(fraction));
    }

    // Exif SubSecTime holds decimal digits after the second: "28" is 0.28 s, "005" is 0.005 s.
    static long FractionTicks(string? digits)
    {
        if (string.IsNullOrEmpty(digits) || !digits.All(char.IsAsciiDigit)) return 0;
        if (digits.Length > 7) digits = digits[..7];
        return long.Parse(digits, CultureInfo.InvariantCulture) * (long)Math.Pow(10, 7 - digits.Length);
    }

    readonly record struct IfdValue(bool LittleEndian, int Type, int Count, int EntryOffset)
    {
        public string? Text(ReadOnlySpan<byte> tiff)
        {
            if (Type != 2) return null;
            int at = Count <= 4 ? EntryOffset + 8 : (int)U32(tiff, EntryOffset + 8, LittleEndian);
            if (at < 0 || at + Count > tiff.Length) return null;
            return Encoding.ASCII.GetString(tiff.Slice(at, Count)).TrimEnd('\0', ' ');
        }

        public int Short(ReadOnlySpan<byte> tiff) => Type == 3 ? U16(tiff, EntryOffset + 8, LittleEndian) : 0;
    }

    static List<(int Tag, IfdValue Value)> Entries(ReadOnlySpan<byte> tiff)
    {
        var list = new List<(int, IfdValue)>();
        if (tiff.Length < 8 || (tiff[0] != 'I' && tiff[0] != 'M')) return list;
        bool le = tiff[0] == 'I';
        int ifd = (int)U32(tiff, 4, le);
        if (ifd < 8 || ifd + 2 > tiff.Length) return list;
        int n = U16(tiff, ifd, le);
        for (int i = 0; i < n; i++)
        {
            int e = ifd + 2 + i * 12;
            if (e + 12 > tiff.Length) break;
            list.Add((U16(tiff, e, le), new IfdValue(le, U16(tiff, e + 2, le), (int)U32(tiff, e + 4, le), e)));
        }
        return list;
    }

    static ushort U16(ReadOnlySpan<byte> b, int at, bool le) =>
        le ? BinaryPrimitives.ReadUInt16LittleEndian(b[at..]) : BinaryPrimitives.ReadUInt16BigEndian(b[at..]);

    static uint U32(ReadOnlySpan<byte> b, int at, bool le) =>
        le ? BinaryPrimitives.ReadUInt32LittleEndian(b[at..]) : BinaryPrimitives.ReadUInt32BigEndian(b[at..]);
}
