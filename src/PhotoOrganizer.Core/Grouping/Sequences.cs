using PhotoOrganizer.Core.Cr3;

namespace PhotoOrganizer.Core.Grouping;

/// <summary>A Sequence as a range of positions in a Session's Photos, which are in capture order.</summary>
public readonly record struct Sequence(int Start, int Count)
{
    /// <summary>The position just after the last Photo of the Sequence.</summary>
    public int End => Start + Count;

    public bool Contains(int index) => index >= Start && index < End;
}

/// <summary>
/// Finds the Sequences of a Session. Pure logic: no disk, no database, no screen.
/// Sequences are computed every time, never stored.
/// </summary>
public static class Sequences
{
    /// <summary>Photos further apart than this start a new Sequence. Exactly this far apart still belong together.</summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// Splits <paramref name="photos"/>, which must already be in capture order, into Sequences:
    /// runs of consecutive Photos from the same camera with no gap of more than <see cref="MaxGap"/>.
    /// Two bodies of the same model are different cameras.
    /// </summary>
    public static IReadOnlyList<Sequence> Split<T>(IReadOnlyList<T> photos, Func<T, DateTime> captureTime, Func<T, Camera> camera)
    {
        var sequences = new List<Sequence>();
        int start = 0;
        for (int i = 1; i <= photos.Count; i++)
        {
            bool endsHere = i == photos.Count
                || captureTime(photos[i]) - captureTime(photos[i - 1]) > MaxGap
                || camera(photos[i]) != camera(photos[i - 1]);
            if (!endsHere) continue;
            sequences.Add(new Sequence(start, i - start));
            start = i;
        }
        return sequences;
    }
}
