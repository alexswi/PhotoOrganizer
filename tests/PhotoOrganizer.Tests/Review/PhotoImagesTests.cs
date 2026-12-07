using System.Windows.Media.Imaging;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Review;

/// <summary>Reading a Photo's embedded JPEGs for the review, from whichever of its Copies can be read.</summary>
public class PhotoImagesTests : IDisposable
{
    readonly TempLibrary t = new();

    public void Dispose() => t.Dispose();

    ReviewPhoto ScannedPhoto()
    {
        t.Library.Scan(t.PhotosRoot);
        var session = Assert.Single(t.Library.ListSessions());
        return Assert.Single(t.Library.OpenReview(session.Id).Photos);
    }

    static (int Width, int Height) Decode(byte[] jpeg)
    {
        var frame = BitmapDecoder.Create(new MemoryStream(jpeg), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        return (frame.PixelWidth, frame.PixelHeight);
    }

    [Theory]
    [InlineData(EmbeddedImage.Thumbnail, 16, 12)]
    [InlineData(EmbeddedImage.Preview, 48, 32)]
    [InlineData(EmbeddedImage.FullSize, 96, 64)]
    public void Each_embedded_jpeg_is_read_and_decodes(EmbeddedImage which, int width, int height)
    {
        t.Photo("IMG_0001.CR3", "2025-08-12 09:00:00");

        var image = PhotoImages.Read(ScannedPhoto(), which);

        Assert.Equal((width, height), Decode(image.Jpeg));
        Assert.Equal((width, height), (image.Width, image.Height));
    }

    [Fact]
    public void When_one_copy_is_gone_another_copy_is_read()
    {
        var first = t.Photo("a/IMG_0001.CR3", "2025-08-12 09:00:00");
        Directory.CreateDirectory(t.PathOf("b"));
        File.Copy(first, t.PathOf("b/IMG_0001.CR3"));
        var photo = ScannedPhoto();
        File.Delete(photo.Copies[0].Path);

        var image = PhotoImages.Read(photo, EmbeddedImage.Preview);

        Assert.Equal((48, 32), Decode(image.Jpeg));
    }

    [Fact]
    public void A_photo_whose_only_copy_is_gone_cannot_be_read_and_says_why()
    {
        var path = t.Photo("IMG_0001.CR3", "2025-08-12 09:00:00");
        var photo = ScannedPhoto();
        File.Delete(path);

        var error = Assert.Throws<PhotoUnreadableException>(() => PhotoImages.Read(photo, EmbeddedImage.Preview));

        Assert.Contains("IMG_0001.CR3", error.Message);
    }

    [Fact]
    public void A_copy_on_a_drive_that_is_not_connected_says_so()
    {
        var drive = "ZYXWVUTSRQPONMLKJIHG".Select(letter => $@"{letter}:\").First(root => !Directory.Exists(root));
        var photo = new ReviewPhoto(1, new DateTime(2025, 8, 12), new("Canon EOS R5", null), 1,
            [new PhotoCopy(drive + @"DCIM\IMG_0001.CR3", default, new(100, 10, 1, 1), default)]);

        var error = Assert.Throws<PhotoUnreadableException>(() => PhotoImages.Read(photo, EmbeddedImage.Preview));

        Assert.Contains($"{drive} is not connected", error.Message);
    }

    [Fact]
    public void A_photo_with_no_copy_left_cannot_be_read_and_says_so()
    {
        var photo = new ReviewPhoto(1, new DateTime(2025, 8, 12), new("Canon EOS R5", null), 1, []);

        var error = Assert.Throws<PhotoUnreadableException>(() => PhotoImages.Read(photo, EmbeddedImage.Thumbnail));

        Assert.Equal("No copy of this photo is left.", error.Message);
    }

    [Fact]
    public void A_file_changed_since_the_scan_is_not_shown_as_garbage()
    {
        var path = t.Photo("IMG_0001.CR3", "2025-08-12 09:00:00");
        var photo = ScannedPhoto();
        File.WriteAllBytes(path, new byte[File.ReadAllBytes(path).Length]);

        var error = Assert.Throws<PhotoUnreadableException>(() => PhotoImages.Read(photo, EmbeddedImage.Preview));

        Assert.Contains("changed", error.Message);
    }
}
