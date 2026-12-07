// PROTOTYPE. Reads and decodes off the UI thread, keeps a small cache around the current photo.
using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ReviewPrototype;

/// <summary>Thumb 160 px (in the file) · Preview 1620 px (in the file) · Fit = full JPEG decoded to the size on screen · Full = every pixel.</summary>
enum Level { Thumb, Preview, Fit, Full }

static class Decoder
{
    public static BitmapSource Load(Photo p, Level level, int edge)
    {
        var sw = Stopwatch.StartNew();
        using var fs = new FileStream(p.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.RandomAccess);
        var info = p.Info ??= Cr3.Parse(fs);
        (long off, int len) = level switch
        {
            Level.Thumb => (info.ThumbOffset, info.ThumbLength),
            Level.Preview => (info.PreviewOffset, info.PreviewLength),
            _ => (info.JpegOffset, info.JpegLength),
        };
        if (len == 0) (off, len) = info.PreviewLength > 0 ? (info.PreviewOffset, info.PreviewLength) : (info.ThumbOffset, info.ThumbLength);
        if (len == 0) throw new InvalidDataException("no embedded JPEG found");
        var buf = new byte[len];
        fs.Position = off; fs.ReadExactly(buf);
        double read = sw.Elapsed.TotalMilliseconds;
        sw.Restart();

        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = new MemoryStream(buf);
        if (level == Level.Fit && edge > 0 && edge < info.Width) bmp.DecodePixelWidth = edge;   // the stored JPEG is always landscape
        bmp.Rotation = info.Orientation switch { 6 => Rotation.Rotate90, 8 => Rotation.Rotate270, 3 => Rotation.Rotate180, _ => Rotation.Rotate0 };
        bmp.EndInit();
        bmp.Freeze();
        p.Timings[(int)level] = (read, sw.Elapsed.TotalMilliseconds);
        return bmp;
    }
}

class Loader(ReviewState st, Dispatcher ui)
{
    readonly Dictionary<(int Index, Level Level), (BitmapSource Bmp, int Edge)> cache = new();   // UI thread only
    readonly HashSet<(int, Level, int)> inflight = new();                                       // UI thread only
    readonly SemaphoreSlim gate = new(4);
    public event Action<int, Level>? Loaded;

    public BitmapSource? Get(int index, Level level, int edge = 0) =>
        cache.TryGetValue((index, level), out var e) && (level != Level.Fit || edge == 0 || Math.Abs(e.Edge - edge) <= 2) ? e.Bmp : null;

    static int Reach(Level level) => level switch { Level.Full => 1, Level.Fit => 4, Level.Preview => 90, _ => 400 };

    public void Request(int index, Level level, int edge = 0)
    {
        if (index < 0 || index >= st.Photos.Count || Get(index, level, edge) != null) return;
        if (!inflight.Add((index, level, edge))) return;
        Task.Run(async () =>
        {
            await gate.WaitAsync();
            BitmapSource? bmp = null;
            try
            {
                // Skip work the photographer has already stepped past (holding F2 down).
                if (Math.Abs(index - st.Current) <= Reach(level)) bmp = Decoder.Load(st.Photos[index], level, edge);
            }
            catch (Exception ex) { st.Photos[index].Error = ex.Message; }
            finally { gate.Release(); }
            _ = ui.BeginInvoke(() =>
            {
                inflight.Remove((index, level, edge));
                if (bmp == null) return;
                cache[(index, level)] = (bmp, edge);
                Loaded?.Invoke(index, level);
            });
        });
    }

    public void Evict()
    {
        foreach (var key in cache.Keys.ToList())
        {
            int limit = key.Level switch { Level.Full => 1, Level.Fit => 8, Level.Preview => 90, _ => int.MaxValue };
            if (Math.Abs(key.Index - st.Current) > limit) cache.Remove(key);
        }
    }
}
