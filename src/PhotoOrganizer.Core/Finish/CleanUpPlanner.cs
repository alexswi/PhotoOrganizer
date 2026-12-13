using Microsoft.Data.Sqlite;
using PhotoOrganizer.Core.Developed;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Core.Scanning;
using PhotoOrganizer.Core.Storage;

namespace PhotoOrganizer.Core.Finish;

/// <summary>
/// Works out the <see cref="CleanUpPlan"/> of a Session beside its <see cref="CopyPlan"/>, and, through
/// <see cref="PlanPhoto"/>, one Rejected Photo's part for Recycle: reads the library and asks whether files exist,
/// writes nothing and compares nothing.
/// </summary>
sealed class CleanUpPlanner(FinishContext library)
{
    readonly CleanUpProtection protection = new(library);
    readonly SqliteConnection db = library.Db;

    public CleanUpPlan Plan(SessionSummary session, IEnumerable<FinishPlanner.OfferedPhoto> photos, CopyPlan copy)
    {
        var planned = copy.Photos.ToDictionary(p => p.PhotoId, p => p.File.To);
        var toCleanUp = new List<PhotoToCleanUp>();
        var leftAlone = new List<CopyLeftAlone>();
        var outOfReach = new List<CopyOutOfReach>();
        foreach (var photo in photos.Where(p => p.Decision is Decision.Kept or Decision.Rejected))
            if (PlanPhoto(photo.Id, photo.Decision, planned.GetValueOrDefault(photo.Id), leftAlone, outOfReach) is { } toRemove)
                toCleanUp.Add(toRemove);

        // The Developed Photos of the Session are not offered, so neither Kept nor Rejected: every Copy of theirs stays.
        foreach (var (photoId, path) in DevelopedCopiesOf(session.Id))
            leftAlone.Add(new CopyLeftAlone(photoId, path, protection.WhyLeftAlone(path) ?? LeftAloneReason.DevelopedPhoto));

        bool finished = db.Scalar(null, "SELECT finished_at FROM sessions WHERE id = $id", ("$id", session.Id)) is string;
        bool everyKeptPhotoCopied = copy.Photos.Count == 0 && copy.FoundInSubfolder.Count == 0 && copy.CannotCopy.Count == 0;
        return new CleanUpPlan(toCleanUp, leftAlone, outOfReach, WaitsForCopy: !finished || !everyKeptPhotoCopied);
    }

    /// <summary>
    /// One judged Photo's part of the plan: sorts its Copies into files to remove, Copies left alone and Copies out of
    /// reach (added to <paramref name="leftAlone"/> and <paramref name="outOfReach"/>), and says what the files are
    /// compared with. Null when no file of it is to be removed now. Recycle (Del in the review) asks it for one
    /// Rejected Photo, so it follows exactly the rules of Clean-up.
    /// </summary>
    /// <param name="plannedInOutput">For a Kept Photo not yet copied: where Finish will put it.</param>
    public PhotoToCleanUp? PlanPhoto(long photoId, Decision decision, string? plannedInOutput,
        List<CopyLeftAlone> leftAlone, List<CopyOutOfReach> outOfReach)
    {
        var files = new List<FileToRemove>();
        var compareWith = new List<string>();
        foreach (var path in library.CopiesOf(photoId))
        {
            if (protection.WhyLeftAlone(path) is { } reason)
            {
                leftAlone.Add(new CopyLeftAlone(photoId, path, reason));
                compareWith.Add(path);
            }
            else if (!File.Exists(path))
            {
                outOfReach.Add(new CopyOutOfReach(photoId, path));
                compareWith.Add(path);   // a Rejected Photo's files wait until this one can be compared too
            }
            else
            {
                var sidecars = FinishPlanner.SidecarsOf(path);
                files.Add(new FileToRemove(path, new FileInfo(path).Length + sidecars.Sum(s => new FileInfo(s).Length), sidecars));
            }
        }
        if (decision == Decision.Kept)
        {
            // The Copy in the Output folder is what each Source file must match; before the copy, where it will be.
            compareWith = compareWith.Where(p => Folders.Contains(library.OutputFolder, p) && File.Exists(p)).Take(1).ToList();
            if (compareWith.Count == 0 && plannedInOutput != null) compareWith.Add(plannedInOutput);
        }
        return files.Count > 0 ? new PhotoToCleanUp(photoId, decision, files, compareWith) : null;
    }

    /// <summary>
    /// <see cref="CleanUpPlan.HasFilesToRemove"/> of the plan holding these Copies of a Session's judged (offered) Photos,
    /// worked out without the disk: <see cref="Plan"/> puts every Copy that is not protected either among the files to
    /// remove or among those out of reach, and both count.
    /// </summary>
    public bool HasFilesToRemove(IEnumerable<string> copiesOfJudgedPhotos) => copiesOfJudgedPhotos.Any(path => protection.WhyLeftAlone(path) == null);

    List<(long PhotoId, string Path)> DevelopedCopiesOf(long sessionId) => db.Query(null, $"""
        SELECT c.photo_id, c.path FROM copies c JOIN photos p ON p.id = c.photo_id
        WHERE p.session_id = $session AND p.id IN (SELECT photo_id FROM {DevelopedFolders.PhotosView})
        ORDER BY p.capture_time, p.id, c.id
        """,
        r => (r.GetInt64(0), r.GetString(1)), ("$session", sessionId));
}
