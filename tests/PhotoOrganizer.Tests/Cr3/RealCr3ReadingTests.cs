using System.Windows.Media.Imaging;
using PhotoOrganizer.Core.Cr3;

namespace PhotoOrganizer.Tests.Cr3;

/// <summary>CR3 reading checked against real files from the photographer's camera (read-only).</summary>
public class RealCr3ReadingTests
{
    [RealCr3Fact("_65A0269.CR3")]
    public void Reads_what_the_camera_recorded_in_a_known_file()
    {
        var path = RealCr3Files.File("_65A0269.CR3");

        var cr3 = Cr3Reader.Read(path);

        Assert.Equal(new DateTime(2025, 7, 22, 9, 8, 2, 280), cr3.CaptureTime);
        Assert.Equal(1, cr3.Orientation);
        Assert.Equal("Canon EOS R5m2", cr3.Camera.Model);
        Assert.Equal("153222400065", cr3.Camera.SerialNumber);
        Assert.Equal((160, 120), (cr3.Thumbnail.Width, cr3.Thumbnail.Height));
        Assert.Equal((1620, 1080), (cr3.Preview.Width, cr3.Preview.Height));
        Assert.Equal((8192, 5464), (cr3.FullSize.Width, cr3.FullSize.Height));
    }

    [RealCr3Fact]
    public void Every_embedded_jpeg_decodes_to_the_size_the_file_declares()
    {
        foreach (var path in RealCr3Files.Spread(3))
        {
            var cr3 = Cr3Reader.Read(path);
            foreach (var jpeg in new[] { cr3.Thumbnail, cr3.Preview, cr3.FullSize })
            {
                var frame = Decode(path, jpeg);
                Assert.True((jpeg.Width, jpeg.Height) == (frame.PixelWidth, frame.PixelHeight),
                    $"{Path.GetFileName(path)}: declared {jpeg.Width}x{jpeg.Height}, decoded {frame.PixelWidth}x{frame.PixelHeight}");
            }
        }
    }

    [RealCr3Fact]
    public void Capture_times_carry_fractions_of_a_second_and_orientation_is_a_valid_exif_value()
    {
        var files = RealCr3Files.Spread(40).Select(Cr3Reader.Read).ToList();

        Assert.All(files, f => Assert.InRange(f.Orientation, 1, 8));
        Assert.Contains(files, f => f.CaptureTime.Millisecond != 0);
    }

    static BitmapFrame Decode(string path, EmbeddedJpeg jpeg)
    {
        var bytes = new byte[jpeg.Length];
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            fs.Position = jpeg.Offset;
            fs.ReadExactly(bytes);
        }
        var decoder = new JpegBitmapDecoder(new MemoryStream(bytes), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        return decoder.Frames[0];
    }
}
