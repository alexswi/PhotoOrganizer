using System.IO;
using System.Windows.Media.Imaging;
using PhotoOrganizer.Core.Review;

namespace PhotoOrganizer.App.Review;

/// <summary>A decoded image, or why the Photo cannot be shown.</summary>
sealed record DecodedImage(BitmapSource? Bitmap, string? Problem);

/// <summary>
/// The review's decoded images. Decoding runs off the screen thread, at most <see cref="MaxDecodes"/> at once
/// and only one of them full-size;
/// <see cref="ImagePlan"/> decides what to load and what to drop. The cache itself is touched on the screen thread only.
/// </summary>
/// <remarks>
/// Images are keyed by their position in the review, so a cache lives as long as one <see cref="ReviewState"/>.
/// A failed read is cached like an image, so the screen shows a note and does not retry it on every step.
/// </remarks>
sealed class ReviewImages(ReviewState review)
{
    const int MaxDecodes = 4;

    readonly Dictionary<ImageRequest, DecodedImage> cache = [];
    readonly HashSet<ImageRequest> decoding = [];
    List<ImageRequest> queue = [];
    int fitEdge;
    bool stopped;

    /// <summary>Raised on the screen thread when an image has been decoded (or found unreadable).</summary>
    public event Action<ImageRequest, DecodedImage>? Loaded;

    public DecodedImage? Get(int index, ImageLevel level) => cache.GetValueOrDefault(new ImageRequest(index, level));

    /// <summary>
    /// The long edge, in physical pixels, that sharper images are decoded to. Changing it drops the sharper images
    /// decoded at another size.
    /// </summary>
    public int FitEdge
    {
        get => fitEdge;
        set
        {
            if (value == fitEdge) return;
            fitEdge = value;
            foreach (var key in cache.Keys.Where(k => k.Level == ImageLevel.Fit).ToList()) cache.Remove(key);
        }
    }

    /// <summary>
    /// Call after every move: drops what is no longer worth holding, replaces the queue with what is wanted now,
    /// and starts decoding. Anything queued for a Photo the photographer has already stepped past is forgotten.
    /// </summary>
    /// <param name="sharpen">Whether the whole photo is shown larger than the preview.</param>
    /// <param name="everyPixel">Whether a 100% view (the loupe) is shown.</param>
    public void Refresh(bool sharpen, bool everyPixel)
    {
        foreach (var key in cache.Keys.Where(k => !ImagePlan.Keeps(review, k.Index, k.Level)).ToList()) cache.Remove(key);
        queue = ImagePlan.Wanted(review, sharpen, everyPixel).Where(r => !cache.ContainsKey(r) && !decoding.Contains(r)).ToList();
        Pump();
    }

    /// <summary>Stops loading when the review closes; decodes already running finish and are thrown away.</summary>
    public void Stop()
    {
        stopped = true;
        queue.Clear();
        cache.Clear();
    }

    void Pump()
    {
        // A full-size decode takes about 100 ms; one at a time, so it never holds up the previews while a key is held.
        int i = 0;
        while (!stopped && decoding.Count < MaxDecodes && i < queue.Count)
        {
            var request = queue[i];
            if (request.Level == ImageLevel.Full && decoding.Any(r => r.Level == ImageLevel.Full)) { i++; continue; }
            queue.RemoveAt(i);
            if (cache.ContainsKey(request) || !decoding.Add(request)) continue;
            Start(request);
        }
    }

    async void Start(ImageRequest request)
    {
        var photo = review.Photos[request.Index];
        int edge = fitEdge;
        DecodedImage result;
        try
        {
            result = await Task.Run(() => new DecodedImage(Decode(photo, request.Level, edge), null));
        }
        catch (PhotoUnreadableException e)
        {
            result = new DecodedImage(null, e.Message);
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or IOException or ArgumentException)
        {
            result = new DecodedImage(null, $"The image in {photo.FileName} can't be decoded: {e.Message}");
        }
        // Back on the screen thread.
        decoding.Remove(request);
        if (stopped) return;
        if (ImagePlan.Keeps(review, request.Index, request.Level) && (request.Level != ImageLevel.Fit || edge == fitEdge))
        {
            cache[request] = result;
            Loaded?.Invoke(request, result);
        }
        Pump();
    }

    /// <summary>Decodes one embedded JPEG, turned upright. Runs on a worker thread; the result is frozen so the screen can use it.</summary>
    static BitmapSource Decode(ReviewPhoto photo, ImageLevel level, int fitEdge)
    {
        var jpeg = PhotoImages.Read(photo, level switch
        {
            ImageLevel.Thumbnail => EmbeddedImage.Thumbnail,
            ImageLevel.Preview => EmbeddedImage.Preview,
            _ => EmbeddedImage.FullSize,
        });
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = new MemoryStream(jpeg.Jpeg);
        // The stored JPEG is landscape and DecodePixelWidth applies before Rotation, so it sets the long edge.
        if (level == ImageLevel.Fit && fitEdge > 0 && fitEdge < jpeg.Width) bitmap.DecodePixelWidth = fitEdge;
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
}
