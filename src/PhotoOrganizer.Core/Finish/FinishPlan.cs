using PhotoOrganizer.Core.Review;

namespace PhotoOrganizer.Core.Finish;

/// <summary>
/// What Finish would do for one Session, worked out before anything happens (spec: "a plan is produced first, the
/// summary shows that plan, and the same plan is then carried out"). Producing it writes nothing.
/// </summary>
/// <remarks>
/// Each question the summary asks has its part: <see cref="Copy"/>, then <see cref="CleanUp"/>, which cannot be
/// answered until the copy has finished. After a copy, work the plan out again: its Clean-up part then compares with the
/// Copies actually in the Output folder.
/// </remarks>
/// <param name="Session">The Session as the list shows it.</param>
/// <param name="Counts">Its Photos offered for review (not the Developed ones), by decision.</param>
public sealed record FinishPlan(SessionSummary Session, DecisionCounts Counts, CopyPlan Copy, CleanUpPlan CleanUp);

/// <summary>
/// The copy question: which files are copied where. Carried out by <see cref="PhotoLibrary.Finish"/> exactly as it stands.
/// </summary>
/// <param name="Subfolder">The full path of the Session's subfolder of the Output folder. It may not exist yet.</param>
/// <param name="Photos">One entry per Kept Photo to copy, in capture order.</param>
/// <param name="AlreadyCopied">Kept Photos that already have a Copy in the Output folder: not copied again.</param>
/// <param name="FoundInSubfolder">
/// Kept Photos found already in the subfolder under the name they would get, but not yet known to the library as
/// Copies there (a copy finished just before an interruption). Finish records them; nothing is copied. Counted in
/// <see cref="AlreadyCopied"/>.
/// </param>
/// <param name="CannotCopy">Kept Photos with no Copy that can be read now: not copied this time.</param>
/// <param name="FreeBytes">Free space on the Output folder's drive now, or null when it cannot be read.</param>
public sealed record CopyPlan(
    string Subfolder,
    IReadOnlyList<PhotoToCopy> Photos,
    int AlreadyCopied,
    IReadOnlyList<FoundCopy> FoundInSubfolder,
    IReadOnlyList<KeptPhotoNotCopyable> CannotCopy,
    long? FreeBytes)
{
    /// <summary>Bytes the copy writes, Sidecars included.</summary>
    public long Bytes => Photos.Sum(p => p.Bytes);

    /// <summary>How many Sidecars travel with the Photos copied.</summary>
    public int SidecarCount => Photos.Sum(p => p.Sidecars.Count);

    /// <summary>The Photos that arrive under a suffixed name, because a different Photo already has theirs.</summary>
    public IReadOnlyList<PhotoToCopy> Renamed => Photos.Where(p => p.File.IsRenamed).ToList();

    /// <summary>Free space on the Output folder's drive once the copy is done, or null when it cannot be read.</summary>
    public long? FreeBytesAfter => FreeBytes - Bytes;

    /// <summary>False when the drive is known to have too little room for the copy.</summary>
    public bool Fits => FreeBytesAfter is not < 0;

    /// <summary>True when the copy has nothing to copy and nothing to record.</summary>
    public bool IsEmpty => Photos.Count == 0 && FoundInSubfolder.Count == 0;
}

/// <summary>One file to copy: from a Source, to its full path in the output subfolder.</summary>
public sealed record FileCopy(string From, string To, long Bytes)
{
    /// <summary>True when the file arrives under another name than it has in the Source.</summary>
    public bool IsRenamed => !string.Equals(Path.GetFileName(From), Path.GetFileName(To), StringComparison.OrdinalIgnoreCase);
}

/// <summary>A Kept Photo to copy: one of its Copies, and the Sidecars next to that Copy, which travel with it.</summary>
public sealed record PhotoToCopy(long PhotoId, FileCopy File, IReadOnlyList<FileCopy> Sidecars)
{
    public long Bytes => File.Bytes + Sidecars.Sum(s => s.Bytes);
}

/// <summary>A file already in the output subfolder that holds a Kept Photo, to be recorded as its Copy.</summary>
public sealed record FoundCopy(long PhotoId, string Path);

/// <summary>A Kept Photo that cannot be copied now, and why (no Copy left, or none that can be read: a card not in the reader).</summary>
public sealed record KeptPhotoNotCopyable(long PhotoId, string? FileName, string Reason);

/// <summary>How far a running copy has got.</summary>
/// <param name="File">The file being copied (its name in the output subfolder).</param>
public sealed record FinishProgress(int PhotosDone, int PhotosTotal, long BytesDone, long BytesTotal, string File);

/// <summary>What a Finish copy did.</summary>
public sealed record FinishResult(int PhotosCopied, int SidecarsCopied, long BytesCopied, int CopiesRecorded);
