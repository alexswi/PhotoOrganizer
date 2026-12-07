using Microsoft.Data.Sqlite;
using PhotoOrganizer.Core.Developed;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Core.Scanning;
using PhotoOrganizer.Core.Storage;

namespace PhotoOrganizer.Core.Finish;

/// <summary>
/// Works out the <see cref="CleanUpPlan"/> of a Session beside its <see cref="CopyPlan"/>: reads the library and asks
/// whether files exist, writes nothing and compares nothing. Also says, for <see cref="CleanUpRemover"/>, whether a
/// path is one Clean-up must never touch.
/// </summary>
sealed class CleanUpPlanner(SqliteConnection db, IDrives drives, DevelopedFolders developed, string outputFolder)
{
    readonly List<(string Path, bool MemoryCard)> sources =
        db.Query(null, "SELECT path, memory_card FROM sources", r => (r.GetString(0), r.GetInt64(1) != 0));

    public CleanUpPlan Plan(SessionSummary session, IEnumerable<FinishPlanner.OfferedPhoto> photos, CopyPlan copy)
    {
        var planned = copy.Photos.ToDictionary(p => p.PhotoId, p => p.File.To);
        var toCleanUp = new List<PhotoToCleanUp>();
        var leftAlone = new List<CopyLeftAlone>();
        var outOfReach = new List<CopyOutOfReach>();
        foreach (var photo in photos.Where(p => p.Decision is Decision.Kept or Decision.Rejected))
        {
            var files = new List<FileToRemove>();
            var compareWith = new List<string>();
            foreach (var path in CopiesOf(photo.Id))
            {
                if (Protection(path) is { } reason)
                {
                    leftAlone.Add(new CopyLeftAlone(photo.Id, path, reason));
                    compareWith.Add(path);
                }
                else if (!File.Exists(path))
                {
                    outOfReach.Add(new CopyOutOfReach(photo.Id, path));
                    compareWith.Add(path);   // a Rejected Photo's files wait until this one can be compared too
                }
                else
                {
                    var sidecars = FinishPlanner.SidecarsOf(path);
                    files.Add(new FileToRemove(path, new FileInfo(path).Length + sidecars.Sum(s => new FileInfo(s).Length), sidecars));
                }
            }
            if (photo.Decision == Decision.Kept)
            {
                // The Copy in the Output folder is what each Source file must match; before the copy, where it will be.
                compareWith = compareWith.Where(p => Folders.Contains(outputFolder, p) && File.Exists(p)).Take(1).ToList();
                if (compareWith.Count == 0 && planned.TryGetValue(photo.Id, out var to)) compareWith.Add(to);
            }
            if (files.Count > 0) toCleanUp.Add(new PhotoToCleanUp(photo.Id, photo.Decision, files, compareWith));
        }

        // The Developed Photos of the Session are not offered, so neither Kept nor Rejected: every Copy of theirs stays.
        foreach (var (photoId, path) in DevelopedCopiesOf(session.Id))
            leftAlone.Add(new CopyLeftAlone(photoId, path, Protection(path) ?? LeftAloneReason.DevelopedPhoto));

        bool finished = db.Scalar(null, "SELECT finished_at FROM sessions WHERE id = $id", ("$id", session.Id)) is string;
        bool everyKeptPhotoCopied = copy.Photos.Count == 0 && copy.FoundInSubfolder.Count == 0 && copy.CannotCopy.Count == 0;
        return new CleanUpPlan(toCleanUp, leftAlone, outOfReach, WaitsForCopy: !finished || !everyKeptPhotoCopied);
    }

    /// <summary>
    /// <see cref="CleanUpPlan.HasFilesToRemove"/> of the plan holding these Copies of a Session's judged (offered) Photos,
    /// worked out without the disk: <see cref="Plan"/> puts every Copy that is not protected either among the files to
    /// remove or among those out of reach, and both count.
    /// </summary>
    public bool HasFilesToRemove(IEnumerable<string> copiesOfJudgedPhotos) => copiesOfJudgedPhotos.Any(path => Protection(path) == null);

    /// <summary>Why Clean-up must leave the Copy at <paramref name="path"/> alone, or null when it may remove it.</summary>
    /// <remarks>
    /// A memory card is known both from the drive now and from the Sources holding it, which remember whether
    /// it was a card when it was chosen: either is enough.
    /// </remarks>
    public LeftAloneReason? Protection(string path)
    {
        if (Folders.Contains(outputFolder, path)) return LeftAloneReason.OutputFolder;
        if (developed.Contains(path)) return LeftAloneReason.DevelopedFolder;
        var holding = sources.Where(s => Folders.Contains(s.Path, path)).ToList();
        if (drives.IsMemoryCard(path) || holding.Any(s => s.MemoryCard)) return LeftAloneReason.MemoryCard;
        if (holding.Count == 0) return LeftAloneReason.OutsideSources;
        return null;
    }

    List<string> CopiesOf(long photoId) =>
        db.Query(null, "SELECT path FROM copies WHERE photo_id = $photo ORDER BY id", r => r.GetString(0), ("$photo", photoId));

    List<(long PhotoId, string Path)> DevelopedCopiesOf(long sessionId) => db.Query(null, $"""
        SELECT c.photo_id, c.path FROM copies c JOIN photos p ON p.id = c.photo_id
        WHERE p.session_id = $session AND p.id IN (SELECT photo_id FROM {DevelopedFolders.PhotosView})
        ORDER BY p.capture_time, p.id, c.id
        """,
        r => (r.GetInt64(0), r.GetString(1)), ("$session", sessionId));
}
