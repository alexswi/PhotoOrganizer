using System.IO;
using System.Windows.Media.Imaging;
using PhotoOrganizer.Core.Review;

namespace PhotoOrganizer.App.Sessions;

/// <summary>
/// The Session list's thumbnails. A row asks for its thumbnails when it appears on screen; each is read from the
/// Photo's Copies and decoded on a worker thread, a few at a time, and kept by Photo id so that filling the list again
/// (after a rename, a merge or a review) shows them at once. Only the files are read, never the library.
/// The cache itself is touched on the screen thread only.
/// </summary>
sealed class ListThumbnails
{
    const int MaxDecodes = 4;

    /// <summary>The decoded thumbnails, by Photo id. Null for a Photo none of whose Copies can be read now.</summary>
    readonly Dictionary<long, BitmapSource?> cache = [];
    /// <summary>Decodes under way, by Photo id, so a row shown again meanwhile waits for the same one.</summary>
    readonly Dictionary<long, Task<BitmapSource?>> decoding = [];
    readonly SemaphoreSlim slots = new(MaxDecodes);

    /// <summary>Fills the row's thumbnails, from the cache or by decoding them. Call on the screen thread.</summary>
    public void Load(SessionRow row) => Load(row.Thumbnails);

    /// <summary>Fills these thumbnails (a row's, or the detail pane's), from the cache or by decoding them. Call on the screen thread.</summary>
    public void Load(IEnumerable<ThumbnailSlot> slots)
    {
        foreach (var slot in slots)
        {
            if (cache.TryGetValue(slot.Photo.Id, out var known)) slot.Image = known;
            else _ = Fill(slot);
        }
    }

    async Task Fill(ThumbnailSlot slot)
    {
        var id = slot.Photo.Id;
        if (!decoding.TryGetValue(id, out var decode)) decoding[id] = decode = Decode(slot.Photo);
        var bitmap = await decode;
        // Back on the screen thread.
        cache[id] = bitmap;
        decoding.Remove(id);
        slot.Image = bitmap;
    }

    async Task<BitmapSource?> Decode(ReviewPhoto photo)
    {
        await slots.WaitAsync();
        try
        {
            return await Task.Run(() => Read(photo));
        }
        finally
        {
            slots.Release();
        }
    }

    /// <summary>The embedded thumbnail, turned upright and frozen; null when no Copy can be read or decoded (the row shows an empty tile).</summary>
    static BitmapSource? Read(ReviewPhoto photo)
    {
        try
        {
            var jpeg = PhotoImages.Read(photo, EmbeddedImage.Thumbnail);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = new MemoryStream(jpeg.Jpeg);
            bitmap.Rotation = photo.Orientation switch
            {
                6 => Rotation.Rotate90,
                8 => Rotation.Rotate270,
                3 => Rotation.Rotate180,
                _ => Rotation.Rotate0,
            };
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception e) when (e is PhotoUnreadableException or NotSupportedException or FileFormatException or IOException or ArgumentException)
        {
            return null;
        }
    }
}
