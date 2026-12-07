// PROTOTYPE. Finds the JPEGs a Canon CR3 already carries, so nothing has to be raw-decoded.
using System.Buffers.Binary;
using System.IO;

namespace ReviewPrototype;

/// <summary>Where the three embedded JPEGs sit in the file, and how the photo is turned.</summary>
record Cr3Info(long ThumbOffset, int ThumbLength, long PreviewOffset, int PreviewLength,
               long JpegOffset, int JpegLength, int Width, int Height, int Orientation, DateTime? CaptureTime)
{
    public bool Rotated => Orientation is >= 5 and <= 8;
    public int DisplayWidth => Rotated ? Height : Width;
    public int DisplayHeight => Rotated ? Width : Height;
}

static class Cr3
{
    sealed class Found
    {
        public long ThumbOff, PrvwOff, SampleOff; public int ThumbLen, PrvwLen, SampleLen, W, H, Orientation = 1, Trak; public DateTime? Capture;
    }

    static uint Tag(string s) => ((uint)s[0] << 24) | ((uint)s[1] << 16) | ((uint)s[2] << 8) | s[3];
    static readonly uint Moov = Tag("moov"), Uuid = Tag("uuid"), Mdat = Tag("mdat"), Trak = Tag("trak"), Mdia = Tag("mdia"),
        Minf = Tag("minf"), Stbl = Tag("stbl"), Thmb = Tag("THMB"), Cmt1 = Tag("CMT1"), Cmt2 = Tag("CMT2"), Stsd = Tag("stsd"),
        Stsz = Tag("stsz"), Co64 = Tag("co64"), Stco = Tag("stco");

    public static Cr3Info Parse(FileStream fs)
    {
        var f = new Found();
        var hdr = new byte[16];
        long pos = 0, len = fs.Length;
        while (pos + 8 <= len)
        {
            fs.Position = pos; fs.ReadExactly(hdr, 0, 8);
            long size = BinaryPrimitives.ReadUInt32BigEndian(hdr);
            uint type = BinaryPrimitives.ReadUInt32BigEndian(hdr.AsSpan(4));
            int hs = 8;
            if (size == 1) { fs.ReadExactly(hdr, 8, 8); size = (long)BinaryPrimitives.ReadUInt64BigEndian(hdr.AsSpan(8)); hs = 16; }
            if (size == 0) size = len - pos;
            if (size < hs) break;
            if (type == Mdat) break;
            if (type == Moov)
            {
                var buf = new byte[size];
                fs.Position = pos; fs.ReadExactly(buf);
                Walk(buf, hs, buf.Length, pos, f);
            }
            else if (type == Uuid && f.PrvwLen == 0 && size > 96)
            {
                // The preview lives in its own top-level uuid box; look for the PRVW tag near its start.
                var head = new byte[96];
                fs.Position = pos; fs.ReadExactly(head);
                int at = head.AsSpan().IndexOf("PRVW"u8);
                if (at > 0)
                {
                    int jpg = head.AsSpan(at).IndexOf(new byte[] { 0xFF, 0xD8, 0xFF });
                    if (jpg > 0) { f.PrvwOff = pos + at + jpg; f.PrvwLen = (int)(pos + size - f.PrvwOff); }
                }
            }
            pos += size;
        }
        return new Cr3Info(f.ThumbOff, f.ThumbLen, f.PrvwOff, f.PrvwLen, f.SampleOff, f.SampleLen, f.W, f.H, f.Orientation, f.Capture);
    }

    static void Walk(byte[] b, int start, int end, long fileBase, Found f)
    {
        int pos = start;
        while (pos + 8 <= end)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(pos));
            uint type = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(pos + 4));
            if (size < 8 || pos + size > end) break;
            int body = pos + 8, boxEnd = pos + (int)size;
            if (type == Trak) { f.Trak++; Walk(b, body, boxEnd, fileBase, f); }
            else if (type == Mdia || type == Minf || type == Stbl) Walk(b, body, boxEnd, fileBase, f);
            else if (type == Uuid) Walk(b, body + 16, boxEnd, fileBase, f);
            else if (type == Thmb)
            {
                int jpg = b.AsSpan(body, Math.Min(40, boxEnd - body)).IndexOf(new byte[] { 0xFF, 0xD8, 0xFF });
                if (jpg >= 0) { f.ThumbOff = fileBase + body + jpg; f.ThumbLen = boxEnd - body - jpg; }
            }
            else if (type == Cmt1) f.Orientation = ReadOrientation(b.AsSpan(body, boxEnd - body));
            else if (type == Cmt2) f.Capture = ReadCaptureTime(b.AsSpan(body, boxEnd - body));
            else if (f.Trak == 1 && type == Stsd && boxEnd - body >= 44)
            {
                f.W = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(body + 40));
                f.H = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(body + 42));
            }
            else if (f.Trak == 1 && type == Stsz && boxEnd - body >= 12)
            {
                uint fixedSize = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(body + 4));
                f.SampleLen = (int)(fixedSize != 0 || boxEnd - body < 16 ? fixedSize : BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(body + 12)));
            }
            else if (f.Trak == 1 && type == Co64 && boxEnd - body >= 16) f.SampleOff = (long)BinaryPrimitives.ReadUInt64BigEndian(b.AsSpan(body + 8));
            else if (f.Trak == 1 && type == Stco && boxEnd - body >= 12) f.SampleOff = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(body + 8));
            pos = boxEnd;
        }
    }

    // CMT2 is the camera's Exif block: when the shutter fired (0x9003) and the fraction of that second (0x9291).
    static DateTime? ReadCaptureTime(ReadOnlySpan<byte> t)
    {
        if (t.Length < 16) return null;
        bool le = t[0] == (byte)'I';
        ushort U16(ReadOnlySpan<byte> s) => le ? BinaryPrimitives.ReadUInt16LittleEndian(s) : BinaryPrimitives.ReadUInt16BigEndian(s);
        uint U32(ReadOnlySpan<byte> s) => le ? BinaryPrimitives.ReadUInt32LittleEndian(s) : BinaryPrimitives.ReadUInt32BigEndian(s);
        int ifd = (int)U32(t[4..]);
        if (ifd + 2 > t.Length) return null;
        int n = U16(t[ifd..]);
        string? stamp = null, fraction = null;
        for (int i = 0; i < n; i++)
        {
            int e = ifd + 2 + i * 12;
            if (e + 12 > t.Length) break;
            int tag = U16(t[e..]), count = (int)U32(t[(e + 4)..]);
            if (tag != 0x9003 && tag != 0x9291) continue;
            int at = count <= 4 ? e + 8 : (int)U32(t[(e + 8)..]);
            if (at < 0 || at + count > t.Length) continue;
            string text = System.Text.Encoding.ASCII.GetString(t.Slice(at, count)).TrimEnd('\0', ' ');
            if (tag == 0x9003) stamp = text; else fraction = text;
        }
        if (stamp == null || !DateTime.TryParseExact(stamp, "yyyy:MM:dd HH:mm:ss", null, System.Globalization.DateTimeStyles.None, out var when)) return null;
        if (fraction is { Length: > 0 } && double.TryParse("0." + fraction, System.Globalization.CultureInfo.InvariantCulture, out var f)) when = when.AddSeconds(f);
        return when;
    }

    // CMT1 is a small TIFF block; tag 0x0112 says how the camera was held.
    static int ReadOrientation(ReadOnlySpan<byte> t)
    {
        if (t.Length < 16) return 1;
        bool le = t[0] == (byte)'I';
        ushort U16(ReadOnlySpan<byte> s) => le ? BinaryPrimitives.ReadUInt16LittleEndian(s) : BinaryPrimitives.ReadUInt16BigEndian(s);
        uint U32(ReadOnlySpan<byte> s) => le ? BinaryPrimitives.ReadUInt32LittleEndian(s) : BinaryPrimitives.ReadUInt32BigEndian(s);
        int ifd = (int)U32(t[4..]);
        if (ifd + 2 > t.Length) return 1;
        int n = U16(t[ifd..]);
        for (int i = 0; i < n; i++)
        {
            int e = ifd + 2 + i * 12;
            if (e + 12 > t.Length) break;
            if (U16(t[e..]) == 0x0112) return U16(t[(e + 8)..]);
        }
        return 1;
    }
}
