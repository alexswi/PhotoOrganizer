using PhotoOrganizer.Core.Finish;

namespace PhotoOrganizer.Core.Review;

/// <summary>
/// What Recycle (Del in the review) did to one Photo: it is Rejected, and these of its Copies went to the Recycle Bin.
/// The rest stayed where they are: Copies Clean-up leaves alone (with the reason; Clean-up never takes them), Copies
/// that cannot be found now, and files that could have gone but stayed (with why, such as Copies that differ from each
/// other). Another Del, or Clean-up, may take the last two later.
/// </summary>
/// <param name="Recycled">The Copies sent to the Recycle Bin (not counting Sidecars, which went with them).</param>
/// <param name="NotRemoved">Files that could have gone but stayed (and Sidecars that could not be sent), each with why.</param>
/// <param name="Failure">
/// What failed, or null when nothing did: what stopped Recycle before it was done, or that the review could not save
/// its place afterwards. The Copies in <see cref="Recycled"/> went all the same; when it is empty, nothing was sent.
/// </param>
public sealed record RecycleResult(
    long PhotoId,
    IReadOnlyList<string> Recycled,
    int SidecarsRecycled,
    long BytesFreed,
    IReadOnlyList<CopyLeftAlone> LeftAlone,
    IReadOnlyList<CopyOutOfReach> OutOfReach,
    IReadOnlyList<CopyNotRemoved> NotRemoved,
    string? Failure = null)
{
    /// <summary>True when every Copy of the Photo the library knew went to the Recycle Bin, with its Sidecars.</summary>
    public bool EveryFileWent =>
        Recycled.Count > 0 && LeftAlone.Count == 0 && OutOfReach.Count == 0 && NotRemoved.Count == 0 && Failure == null;

    /// <summary>A Recycle that sent nothing: every Copy stayed, for the reasons given, or <paramref name="failure"/> stopped it.</summary>
    internal static RecycleResult NothingSent(long photoId, IReadOnlyList<CopyLeftAlone>? leftAlone = null,
        IReadOnlyList<CopyOutOfReach>? outOfReach = null, string? failure = null) =>
        new(photoId, [], 0, 0, leftAlone ?? [], outOfReach ?? [], [], failure);
}

/// <summary>
/// Recycle refuses this Photo: it is Developed (never reviewed), or a Kept Photo already copied to the Output folder
/// (locked). Nothing was changed, the decision included.
/// </summary>
public sealed class RecycleRefusedException(string message) : InvalidOperationException(message);
