// PROTOTYPE. Everything the review screen knows, held in memory only. Nothing is written anywhere.
using System.IO;
using System.Windows;

namespace ReviewPrototype;

enum Decision { Undecided, Kept, Rejected }

class Photo
{
    public required string Path;
    public required string Name;
    public DateTime Time;
    public int Index, Seq;
    public Decision Decision;
    public volatile Cr3Info? Info;
    public string? Error;
    public readonly (double Read, double Decode)?[] Timings = new (double, double)?[4];
}

record Sequence(int Start, int Count);

class ReviewState
{
    public readonly List<Photo> Photos = new();
    public readonly List<Sequence> Sequences = new();
    public int Current;
    public int Direction = 1;
    public bool Zoom;
    public Point Spot = new(0.5, 0.5);   // the place being inspected, as a fraction of the photo
    readonly Stack<(int Current, List<(int Index, Decision Old)> Changes)> undo = new();
    public event Action? Changed;

    public Photo Photo => Photos[Current];
    public Sequence Sequence => Sequences[Photo.Seq];
    public int UndoDepth => undo.Count;
    public int Count(Decision d) => Photos.Count(p => p.Decision == d);

    public double LoadMs; public int WithoutCaptureTime;

    /// <summary>
    /// Order and sequences come from the capture time the camera wrote into each file (to a fraction of a second).
    /// A new sequence starts when two frames are more than <paramref name="gapSeconds"/> apart.
    /// PROTOTYPE SHORTCUT: every file comes from one folder, so "same camera" is not checked.
    /// </summary>
    public static ReviewState Load(string folder, double gapSeconds)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var st = new ReviewState();
        var found = new DirectoryInfo(folder).EnumerateFiles("*.cr3")
            .Select(f => new Photo { Path = f.FullName, Name = f.Name, Time = f.LastWriteTime }).ToArray();
        Parallel.ForEach(found, new ParallelOptions { MaxDegreeOfParallelism = 8 }, p =>
        {
            try
            {
                using var fs = new FileStream(p.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.RandomAccess);
                p.Info = Cr3.Parse(fs);
                if (p.Info.CaptureTime is { } t) p.Time = t;
            }
            catch (Exception ex) { p.Error = ex.Message; }
        });
        st.WithoutCaptureTime = found.Count(p => p.Info?.CaptureTime == null);
        var files = found.OrderBy(p => p.Time).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        int start = 0;
        for (int i = 0; i < files.Count; i++)
        {
            if (i > 0 && (files[i].Time - files[i - 1].Time).TotalSeconds > gapSeconds)
            {
                st.Sequences.Add(new Sequence(start, i - start));
                start = i;
            }
            files[i].Index = i; files[i].Seq = st.Sequences.Count;
            st.Photos.Add(files[i]);
        }
        if (files.Count > 0) st.Sequences.Add(new Sequence(start, files.Count - start));
        st.LoadMs = sw.Elapsed.TotalMilliseconds;
        var first = st.Sequences.FirstOrDefault(s => s.Count >= 6) ?? st.Sequences.FirstOrDefault();
        st.Current = first?.Start ?? 0;
        return st;
    }

    void Raise() => Changed?.Invoke();

    public void GoTo(int index)
    {
        index = Math.Clamp(index, 0, Photos.Count - 1);
        if (index != Current) Direction = index > Current ? 1 : -1;
        Current = index;
        Raise();
    }

    public void Move(int delta) => GoTo(Current + delta);

    public void JumpSequence(int delta)
    {
        if (delta < 0 && Current != Sequence.Start) { GoTo(Sequence.Start); return; }
        int s = Math.Clamp(Photo.Seq + delta, 0, Sequences.Count - 1);
        GoTo(Sequences[s].Start);
    }

    public void Decide(Decision d)
    {
        undo.Push((Current, new() { (Current, Photo.Decision) }));
        Photo.Decision = d;
        Direction = 1;
        Current = Math.Min(Current + 1, Photos.Count - 1);
        Raise();
    }

    public void KeepThisRejectRest()
    {
        var s = Sequence;
        var changes = new List<(int, Decision)>();
        for (int i = s.Start; i < s.Start + s.Count; i++)
        {
            changes.Add((i, Photos[i].Decision));
            Photos[i].Decision = i == Current ? Decision.Kept : Decision.Rejected;
        }
        undo.Push((Current, changes));
        Direction = 1;
        Current = Math.Min(s.Start + s.Count, Photos.Count - 1);
        Raise();
    }

    public void Undo()
    {
        if (undo.Count == 0) return;
        var (current, changes) = undo.Pop();
        foreach (var (index, old) in changes) Photos[index].Decision = old;
        Current = current;
        Raise();
    }

    public void ToggleZoom() { Zoom = !Zoom; Raise(); }
    public void ZoomAt(Point spot) { Spot = Clamp(spot); Zoom = true; Raise(); }
    public void SetSpot(Point spot) { Spot = Clamp(spot); Raise(); }
    static Point Clamp(Point p) => new(Math.Clamp(p.X, 0, 1), Math.Clamp(p.Y, 0, 1));
}
