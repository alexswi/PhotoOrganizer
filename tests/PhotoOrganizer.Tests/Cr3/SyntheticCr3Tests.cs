using System.Windows.Media.Imaging;
using PhotoOrganizer.Core.Cr3;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Cr3;

/// <summary>The synthetic files other tests scan carry what the reader needs, the way a camera writes it.</summary>
public class SyntheticCr3Tests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("po-synthetic-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Fact]
    public void The_reader_finds_what_the_helper_wrote()
    {
        var path = Path.Combine(dir, "IMG_0001.CR3");
        SyntheticCr3.Write(path, new DateTime(2025, 8, 12, 6, 14, 3, 450), camera: "Canon EOS R6", serialNumber: "0123456789", orientation: 6);

        var cr3 = Cr3Reader.Read(path);

        Assert.Equal(new DateTime(2025, 8, 12, 6, 14, 3, 450), cr3.CaptureTime);
        Assert.Equal(new Camera("Canon EOS R6", "0123456789"), cr3.Camera);
        Assert.Equal(6, cr3.Orientation);
        foreach (var jpeg in new[] { cr3.Thumbnail, cr3.Preview, cr3.FullSize })
        {
            var bytes = File.ReadAllBytes(path).AsSpan((int)jpeg.Offset, jpeg.Length).ToArray();
            var frame = new JpegBitmapDecoder(new MemoryStream(bytes), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            Assert.Equal((jpeg.Width, jpeg.Height), (frame.PixelWidth, frame.PixelHeight));
        }
    }

    [Fact]
    public void A_file_that_is_not_a_cr3_is_refused()
    {
        var path = Path.Combine(dir, "fake.CR3");
        File.WriteAllText(path, "not a raw file at all");

        Assert.Throws<Cr3FormatException>(() => Cr3Reader.Read(path));
    }
}
