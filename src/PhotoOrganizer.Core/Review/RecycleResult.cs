using PhotoOrganizer.Core.Finish;

namespace PhotoOrganizer.Core.Review;

/// <summary>
/// What Recycle (Del in the review) did to one Photo: it is Rejected, and these of its Copies went to the Recycle Bin.
/// Copies that Clean-up would leave alone, that cannot be found now, or that it would keep (they differ from each
/// other, say) stayed where they are, each with why; Clean-up takes them later if it can.
/// </summary>
/// <param name="Recycled">The Copies sent to the Recycle Bin (not counting Sidecars, which went with them).</param>
/// <param name="NotRemoved">Files that could have gone but stayed (and Sidecars that could not be sent), each with why.</param>
public sealed record RecycleResult(
    long PhotoId,
    IReadOnlyList<string> Recycled,
    int SidecarsRecycled,
    long BytesFreed,
    IReadOnlyList<CopyLeftAlone> LeftAlone,
    IReadOnlyList<CopyOutOfReach> OutOfReach,
    IReadOnlyList<CopyNotRemoved> NotRemoved)
{
    /// <summary>True when every Copy of the Photo the library knew went to the Recycle Bin, with its Sidecars.</summary>
    public bool EveryFileWent => Recycled.Count > 0 && LeftAlone.Count == 0 && OutOfReach.Count == 0 && NotRemoved.Count == 0;
}
