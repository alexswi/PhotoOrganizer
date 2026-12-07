using PhotoOrganizer.Core.Scanning;
using PhotoOrganizer.Core.Storage;

namespace PhotoOrganizer.Core.Finish;

/// <summary>
/// The places Clean-up never touches: the Output folder, the Developed folders, memory cards, and anything outside the
/// Sources. The planner asks it to sort the Copies; the remover asks again just before it removes a file.
/// </summary>
sealed class CleanUpProtection(FinishContext library)
{
    readonly List<(string Path, bool MemoryCard)> sources =
        library.Db.Query(null, "SELECT path, memory_card FROM sources", r => (r.GetString(0), r.GetInt64(1) != 0));

    /// <summary>Why Clean-up must leave the Copy at <paramref name="path"/> alone, or null when it may remove it.</summary>
    /// <remarks>
    /// A memory card is known both from the drive now and from the Sources holding it, which remember whether
    /// it was a card when it was chosen: either is enough.
    /// </remarks>
    public LeftAloneReason? WhyLeftAlone(string path)
    {
        if (Folders.Contains(library.OutputFolder, path)) return LeftAloneReason.OutputFolder;
        if (library.Developed.Contains(path)) return LeftAloneReason.DevelopedFolder;
        var holding = sources.Where(s => Folders.Contains(s.Path, path)).ToList();
        if (library.Drives.IsMemoryCard(path) || holding.Any(s => s.MemoryCard)) return LeftAloneReason.MemoryCard;
        if (holding.Count == 0) return LeftAloneReason.OutsideSources;
        return null;
    }
}
