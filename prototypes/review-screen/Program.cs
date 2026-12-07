// PROTOTYPE - throwaway code that answers one question:
//   "Do the layout, the keys and the 100% zoom feel right for choosing the best photo in a sequence?"
// Three layouts of the review screen (F11 / F12 to switch) over real CR3 files, read-only, nothing saved.
//
//   dotnet run --project prototypes/review-screen                      (uses D:\Photos\100EOSR5)
//   dotnet run --project prototypes/review-screen -- "D:\Photos\102EOSR5" --gap 1
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;

namespace ReviewPrototype;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        string folder = @"D:\Photos\100EOSR5";
        string? check = null, shot = null;
        double gap = 0.5;   // seconds between frames that still count as one sequence
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--check" && i + 1 < args.Length) check = args[++i];
            else if (args[i] == "--shot" && i + 1 < args.Length) shot = args[++i];
            else if (args[i] == "--gap" && i + 1 < args.Length) gap = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
            else folder = args[i];
        }
        var st = ReviewState.Load(folder, gap);
        if (check != null) { SelfCheck(st, folder, check); return 0; }
        new Application().Run(new MainWindow(st, shot));
        return 0;
    }

    // --check <folder>: no window. Reads real files, writes what it found and how long it took to check.log.
    static void SelfCheck(ReviewState st, string folder, string dir)
    {
        Directory.CreateDirectory(dir);
        var log = new StringBuilder();
        try
        {
            log.AppendLine($"folder {folder}: {st.Photos.Count} photos, {st.Sequences.Count} sequences, {st.Sequences.Count(s => s.Count >= 3)} with 3+ frames, {st.Sequences.Count(s => s.Count >= 6)} with 6+, longest {st.Sequences.Max(s => s.Count)}");
            log.AppendLine($"read capture time and JPEG positions from all {st.Photos.Count} files in {st.LoadMs:0} ms; files without a capture time: {st.WithoutCaptureTime}");
            var lens = st.Sequences.Where(s => s.Count >= 3).Select(s => s.Count).OrderBy(c => c).ToList();
            log.AppendLine($"photos inside sequences of 3+: {lens.Sum()}, typical length {(lens.Count > 0 ? lens[lens.Count / 2] : 0)}, singles {st.Sequences.Count(s => s.Count == 1)}");
            var seq = st.Sequence;
            log.AppendLine($"start sequence: #{st.Photo.Seq + 1}, {seq.Count} frames from {st.Photo.Name}");
            log.AppendLine("gaps inside it (ms): " + string.Join(" ", Enumerable.Range(seq.Start + 1, seq.Count - 1).Select(i => (st.Photos[i].Time - st.Photos[i - 1].Time).TotalMilliseconds.ToString("0"))));

            var sw = Stopwatch.StartNew();
            int n = Math.Min(400, st.Photos.Count), failed = 0, noPreview = 0, noJpeg = 0, notJpeg = 0;
            var orientations = new Dictionary<int, int>(); var sizes = new Dictionary<string, int>();
            var head = new byte[3];
            for (int k = 0; k < n; k++)
            {
                var p = st.Photos[k * st.Photos.Count / n];
                try
                {
                    using var fs = new FileStream(p.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    var info = p.Info = Cr3.Parse(fs);
                    orientations[info.Orientation] = orientations.GetValueOrDefault(info.Orientation) + 1;
                    sizes[$"{info.Width}x{info.Height}"] = sizes.GetValueOrDefault($"{info.Width}x{info.Height}") + 1;
                    if (info.PreviewLength == 0) noPreview++;
                    if (info.JpegLength == 0) noJpeg++;
                    else { fs.Position = info.JpegOffset; fs.ReadExactly(head); if (head[0] != 0xFF || head[1] != 0xD8) notJpeg++; }
                }
                catch (Exception ex) { failed++; log.AppendLine($"  parse failed {p.Name}: {ex.Message}"); }
            }
            log.AppendLine($"parsed {n} files spread over the folder in {sw.ElapsedMilliseconds} ms: failed {failed}, no preview {noPreview}, no full JPEG {noJpeg}, full image not a JPEG {notJpeg}");
            log.AppendLine("orientation counts: " + string.Join(", ", orientations.Select(o => $"{o.Key}={o.Value}")));
            log.AppendLine("full sizes: " + string.Join(", ", sizes.Select(o => $"{o.Key}={o.Value}")));

            log.AppendLine("load times for the start sequence (read ms + decode ms -> pixels):");
            for (int i = seq.Start; i < seq.Start + Math.Min(seq.Count, 6); i++)
            {
                var p = st.Photos[i];
                var line = new StringBuilder($"  {p.Name}:");
                foreach (var (level, edge) in new[] { (Level.Thumb, 0), (Level.Preview, 0), (Level.Fit, 2160), (Level.Full, 0) })
                {
                    var bmp = Decoder.Load(p, level, edge);
                    var t = p.Timings[(int)level]!.Value;
                    line.Append($"  {level} {t.Read:0}+{t.Decode:0} -> {bmp.PixelWidth}x{bmp.PixelHeight}");
                }
                log.AppendLine(line.ToString());
            }

            var portrait = st.Photos.FirstOrDefault(p => p.Info is { Rotated: true });
            if (portrait != null)
            {
                foreach (var level in new[] { Level.Thumb, Level.Preview })
                {
                    var bmp = Decoder.Load(portrait, level, 0);
                    var enc = new JpegBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    using var fs = File.Create(Path.Combine(dir, $"portrait-{level}.jpg"));
                    enc.Save(fs);
                    log.AppendLine($"portrait sample {portrait.Name} orientation {portrait.Info!.Orientation}: {level} -> {bmp.PixelWidth}x{bmp.PixelHeight}");
                }
            }
            else log.AppendLine("no portrait photo among the parsed files");
        }
        catch (Exception ex) { log.AppendLine("FAILED: " + ex); }
        File.WriteAllText(Path.Combine(dir, "check.log"), log.ToString());
    }
}
