using PhotoOrganizer.Core.Review;

namespace PhotoOrganizer.Core.Finish;

/// <summary>
/// The clean-up question of the Finish summary: which files Clean-up would send to the Recycle Bin and why, and which
/// it leaves alone and why. Carried out by <see cref="PhotoLibrary.CleanUp"/> exactly as it stands. Only the Session's
/// judged Photos are in it: its Undecided Photos are not, nor are the Copies of its Developed Photos except to be left
/// alone.
/// </summary>
/// <remarks>
/// No file is compared while planning (that would read gigabytes to open a summary). Clean-up compares each file byte
/// for byte just before it removes it, and leaves it where it is if it does not match (ADR 0002).
/// </remarks>
/// <param name="Photos">The judged Photos with at least one file to remove, in capture order.</param>
/// <param name="LeftAlone">Copies of the Session's judged or Developed Photos that Clean-up never removes, each with why.</param>
/// <param name="OutOfReach">Copies Clean-up would remove that cannot be found now (a drive not connected): not removed this time.</param>
/// <param name="WaitsForCopy">
/// True while the question cannot be answered: Finish has not yet copied every Kept Photo of the Session to the Output
/// folder (or has never been run on it).
/// </param>
public sealed record CleanUpPlan(
    IReadOnlyList<PhotoToCleanUp> Photos,
    IReadOnlyList<CopyLeftAlone> LeftAlone,
    IReadOnlyList<CopyOutOfReach> OutOfReach,
    bool WaitsForCopy)
{
    /// <summary>Every file to remove (not counting Sidecars, which go with them).</summary>
    public IReadOnlyList<FileToRemove> Files => Photos.SelectMany(p => p.Files).ToList();

    /// <summary>The files of Rejected Photos.</summary>
    public IReadOnlyList<FileToRemove> RejectedFiles => FilesOf(Decision.Rejected);

    /// <summary>The Source files of Kept Photos, each removed only if it matches the Photo's Copy in the Output folder.</summary>
    public IReadOnlyList<FileToRemove> KeptFiles => FilesOf(Decision.Kept);

    /// <summary>The space Clean-up frees if every file matches: the files and their Sidecars.</summary>
    public long Bytes => Photos.Sum(p => p.Files.Sum(f => f.Bytes));

    /// <summary>How many Sidecars go with the files.</summary>
    public int SidecarCount => Photos.Sum(p => p.Files.Sum(f => f.Sidecars.Count));

    /// <summary>How many Copies are left alone for this reason.</summary>
    public int LeftAloneBecause(LeftAloneReason reason) => LeftAlone.Count(c => c.Reason == reason);

    /// <summary>True when the photographer can answer the question now: the copy has finished and there is something to remove.</summary>
    public bool CanBeAnswered => !WaitsForCopy && Photos.Count > 0;

    /// <summary>
    /// True when Clean-up still has files to remove for this Session: files it would remove now, or that it would remove
    /// once their drive is connected again. (The Session list's "clean-up waiting".)
    /// </summary>
    public bool HasFilesToRemove => Photos.Count > 0 || OutOfReach.Count > 0;

    IReadOnlyList<FileToRemove> FilesOf(Decision decision) => Photos.Where(p => p.Decision == decision).SelectMany(p => p.Files).ToList();
}

/// <summary>
/// A judged Photo whose files Clean-up removes, and the files each one is compared with byte for byte first.
/// </summary>
/// <param name="Decision">Kept or Rejected.</param>
/// <param name="Files">Its Copies on the Sources that Clean-up removes.</param>
/// <param name="CompareWith">
/// The Copies the files must match byte for byte and that stay. For a Kept Photo: its Copy in the Output folder (where
/// Finish puts it, when the copy has not run yet); a file that does not match it stays. For a Rejected Photo: its other
/// known Copies, left alone (on a memory card, say) or out of reach; if any of its Copies that can be read differ from
/// another, or one Clean-up would remove cannot be read when it runs, none of them is removed. A left-alone Copy that
/// cannot be read (a card out of the reader) holds nothing back.
/// </param>
public sealed record PhotoToCleanUp(long PhotoId, Decision Decision, IReadOnlyList<FileToRemove> Files, IReadOnlyList<string> CompareWith);

/// <summary>A file Clean-up sends to the Recycle Bin, with the Sidecars that go with it.</summary>
/// <param name="Bytes">The file's size and its Sidecars'.</param>
public sealed record FileToRemove(string Path, long Bytes, IReadOnlyList<string> Sidecars);

/// <summary>Why Clean-up leaves a Copy alone.</summary>
public enum LeftAloneReason
{
    /// <summary>It is in the Output folder: the chosen Photos.</summary>
    OutputFolder,
    /// <summary>It is in a Developed folder: finished work.</summary>
    DevelopedFolder,
    /// <summary>It is on a memory card, which stays the photographer's backup until it is formatted in the camera.</summary>
    MemoryCard,
    /// <summary>Its Photo is Developed (it has a Copy in a Developed folder): neither Kept nor Rejected by the photographer.</summary>
    DevelopedPhoto,
    /// <summary>It lies in no Source (its folder was removed from the Sources).</summary>
    OutsideSources,
}

/// <summary>A Copy that Clean-up never removes, and why.</summary>
public sealed record CopyLeftAlone(long PhotoId, string Path, LeftAloneReason Reason);

/// <summary>A Copy Clean-up would remove that cannot be found now.</summary>
public sealed record CopyOutOfReach(long PhotoId, string Path);

/// <summary>How far a running Clean-up has got.</summary>
/// <param name="File">The file being compared or removed.</param>
public sealed record CleanUpProgress(int FilesDone, int FilesTotal, string File);

/// <summary>What a Clean-up did.</summary>
/// <param name="NotRemoved">Files of the plan left where they are, each with why (one that does not match its Copy, say).</param>
public sealed record CleanUpResult(int FilesRemoved, int SidecarsRemoved, long BytesFreed, IReadOnlyList<CopyNotRemoved> NotRemoved);

/// <summary>A file of the plan Clean-up left where it is, and why.</summary>
public sealed record CopyNotRemoved(long PhotoId, string Path, string Reason);
