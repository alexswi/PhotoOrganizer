using System.Buffers.Binary;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PhotoOrganizer.Tests.Support;

/// <summary>
/// Writes small synthetic CR3 files (a few KB) that carry only what the app reads from a real one:
/// capture time with fraction, camera model and serial, orientation, and three small but real embedded JPEGs
/// (thumbnail 16×12, preview 48×32, full size 96×64) at the places a Canon camera puts them.
/// </summary>
/// <remarks>
/// Each call writes a distinct Photo, even with the same capture time and camera, because the file carries
/// random content unless <c>contentSeed</c> is given. Two calls with the same arguments and the same
/// <c>contentSeed</c> write byte-identical files. For a Copy of a Photo, copy the file.
/// </remarks>
public static class SyntheticCr3
{
    public const string DefaultCamera = "Canon EOS R5m2";
    public const string DefaultSerialNumber = "153222400065";
    public static readonly (int Width, int Height) ThumbnailSize = (16, 12), PreviewSize = (48, 32), FullSize = (96, 64);

    static readonly byte[] CanonUuid = Convert.FromHexString("85C0B687820F11E08111F4CE462B6A48");
    static readonly byte[] PreviewUuid = Convert.FromHexString("EAF42B5E1C984B88B9FBB7DC406E4D16");

    /// <param name="path">File to write; its folder is created.</param>
    /// <param name="captureTime">Camera wall-clock time; fractions down to 1/10,000 s are kept.</param>
    /// <param name="camera">Camera model as the camera writes it.</param>
    /// <param name="serialNumber">Body serial number, or null for none.</param>
    /// <param name="orientation">Exif orientation: 1 upright, 3, 6 or 8.</param>
    /// <param name="contentSeed">Same seed and arguments give byte-identical files; null gives a unique Photo.</param>
    /// <param name="padding">Extra bytes after the full-size JPEG, to make a file larger than 128 KB.</param>
    public static string Write(string path, DateTime captureTime, string camera = DefaultCamera,
        string? serialNumber = DefaultSerialNumber, int orientation = 1, int? contentSeed = null, int padding = 0)
    {
        var seed = contentSeed ?? Random.Shared.Next();
        var random = new Random(seed);
        var thumb = Jpeg(ThumbnailSize, random);
        var preview = Jpeg(PreviewSize, random);
        var full = Jpeg(FullSize, random);
        var tail = new byte[padding + 16];
        random.NextBytes(tail);

        var ftyp = Box("ftyp", Concat(Ascii("crx "), U32(1), Ascii("crx "), Ascii("isom")));
        var previewBox = Box("uuid", Concat(PreviewUuid, U32(0), U32(1),
            Box("PRVW", Concat(U32(0), U16(1), U16(PreviewSize.Width), U16(PreviewSize.Height), U16(2), U32(preview.Length), preview))));

        byte[] Moov(long fullOffset) => Box("moov", Concat(
            Box("uuid", Concat(CanonUuid,
                Box("CMT1", Tiff((0x0110, Text(camera)), (0x0112, Short(orientation)))),
                Box("CMT2", Tiff(new[] { (0x9003, Text(captureTime.ToString("yyyy:MM:dd HH:mm:ss"))), (0x9291, Text(Fraction(captureTime))) }
                    .Concat(serialNumber is null ? [] : [(0xA431, Text(serialNumber))]).ToArray())),
                Box("THMB", Concat(U32(0), U16(ThumbnailSize.Width), U16(ThumbnailSize.Height), U32(thumb.Length), U16(1), U16(0), thumb)))),
            Box("trak", Box("mdia", Box("minf", Box("stbl", Concat(
                Box("stsd", Concat(U32(0), U32(1), Box("CRAW", Concat(new byte[8], new byte[16], U16(FullSize.Width), U16(FullSize.Height), new byte[32])))),
                Box("stsz", Concat(U32(0), U32(0), U32(1), U32(full.Length))),
                Box("co64", Concat(U32(0), U32(1), U64(fullOffset))))))))));

        long mdatData = ftyp.Length + Moov(0).Length + previewBox.Length + 8;
        var file = Concat(ftyp, Moov(mdatData), previewBox, Box("mdat", Concat(full, tail)));

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path, file);
        return path;
    }

    static string Fraction(DateTime t) => (t.Ticks % TimeSpan.TicksPerSecond / 1000).ToString("0000").TrimEnd('0') is { Length: > 0 } s ? s : "00";

    static byte[] Jpeg((int Width, int Height) size, Random random)
    {
        var pixels = new byte[size.Width * size.Height * 3];
        random.NextBytes(pixels);
        var bitmap = BitmapSource.Create(size.Width, size.Height, 96, 96, PixelFormats.Rgb24, null, pixels, size.Width * 3);
        var encoder = new JpegBitmapEncoder { QualityLevel = 50 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    // A little-endian TIFF block with one IFD, as Canon writes in CMT1 and CMT2.
    static byte[] Tiff(params (int Tag, (int Type, byte[] Value) Entry)[] entries)
    {
        entries = entries.OrderBy(e => e.Tag).ToArray();
        int ifdSize = 2 + entries.Length * 12 + 4;
        int dataAt = 8 + ifdSize;
        var ifd = new List<byte[]> { U16Le(entries.Length) };
        var data = new List<byte[]>();
        foreach (var (tag, (type, value)) in entries)
        {
            int count = type == 2 ? value.Length : 1;
            byte[] slot;
            if (value.Length <= 4) slot = Concat(value, new byte[4 - value.Length]);
            else { slot = U32Le(dataAt); data.Add(value); dataAt += value.Length; }
            ifd.Add(Concat(U16Le(tag), U16Le(type), U32Le(count), slot));
        }
        ifd.Add(U32Le(0));
        return Concat([Ascii("II"), U16Le(42), U32Le(8), .. ifd, .. data]);
    }

    static (int, byte[]) Text(string s) => (2, Concat(Ascii(s), [0]));
    static (int, byte[]) Short(int v) => (3, U16Le(v));

    static byte[] Box(string type, byte[] body) => Concat(U32(8 + body.Length), Ascii(type), body);
    static byte[] Box(string type, params byte[][] body) => Box(type, Concat(body));
    static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);
    static byte[] U16(int v) { var b = new byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)v); return b; }
    static byte[] U32(long v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, (uint)v); return b; }
    static byte[] U64(long v) { var b = new byte[8]; BinaryPrimitives.WriteUInt64BigEndian(b, (ulong)v); return b; }
    static byte[] U16Le(int v) { var b = new byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, (ushort)v); return b; }
    static byte[] U32Le(long v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, (uint)v); return b; }
    static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
}
