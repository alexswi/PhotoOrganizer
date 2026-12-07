using Microsoft.Data.Sqlite;
using PhotoOrganizer.Core.Cr3;
using PhotoOrganizer.Core.Grouping;
using PhotoOrganizer.Core.Identity;
using PhotoOrganizer.Core.Storage;

namespace PhotoOrganizer.Core.Scanning;

/// <summary>
/// Walks folders for CR3 files and records them as Photos and Copies, then proposes Sessions for new Photos.
/// One instance serves one scan, which may walk several Sources: it counts the files found across all of them for
/// <paramref name="progress"/>. What a walk records is committed, also when it is cancelled, so the library stays
/// consistent and the next scan picks up whatever this one did not reach.
/// </summary>
/// <remarks>
/// A Photo is "first met in the Output folder" when the scan that first finds it finds a Copy of it inside
/// <paramref name="outputFolder"/>, wherever else that scan also finds it. Such a Photo is never proposed for a
/// Session, so it is not offered for review, also when it turns up in a Source later.
/// </remarks>
sealed class Scanner(SqliteConnection db, SkipRules skipRules, string? outputFolder, IProgress<ScanProgress>? progress = null)
{
    /// <summary>How often, at most, progress is reported while files are found inside one folder.</summary>
    static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>Photos this scan added to the library.</summary>
    readonly HashSet<long> newPhotos = [];
    readonly System.Diagnostics.Stopwatch sinceReport = System.Diagnostics.Stopwatch.StartNew();
    int filesFound;
    string folderBeingRead = "";
    /// <summary>Set when the current walk met a folder it could not list.</summary>
    bool folderUnreadable;

    /// <summary>Walks one folder and records what it holds. Copies that are gone are not looked for.</summary>
    public ScanResult Scan(string root, CancellationToken cancellationToken)
    {
        using var tx = db.BeginTransaction();
        var walk = Walk(tx, root, [], cancellationToken);
        ProposeSessions(tx);
        tx.Commit();
        ReportProgress();
        cancellationToken.ThrowIfCancellationRequested();
        return new ScanResult(walk.Present.Count, walk.NewCopies, walk.NewPhotos, walk.Unreadable);
    }

    /// <summary>Tells <c>progress</c> the files found so far and the folder being read.</summary>
    public void ReportProgress()
    {
        progress?.Report(new ScanProgress(filesFound, folderBeingRead));
        sinceReport.Restart();
    }

    /// <summary>What one walk of a folder did. <see cref="Present"/> holds every CR3 file enumerated, read or not.</summary>
    sealed record WalkResult(HashSet<string> Present, int NewCopies, int NewPhotos, List<UnreadableFile> Unreadable, bool Completed);

    /// <param name="otherSources">Sources inside <paramref name="root"/>: they are walked on their own, so not here.</param>
    WalkResult Walk(SqliteTransaction tx, string root, IReadOnlyCollection<string> otherSources, CancellationToken cancellationToken)
    {
        int newCopies = 0, newPhotoCount = 0;
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unreadable = new List<UnreadableFile>();
        bool completed = true;
        folderUnreadable = false;
        foreach (var path in Cr3Files(root, otherSources, cancellationToken))
        {
            if (cancellationToken.IsCancellationRequested) { completed = false; break; }
            present.Add(path);
            filesFound++;
            if (sinceReport.Elapsed >= ProgressInterval) ReportProgress();
            if (Record(tx, path, unreadable) is var (copyIsNew, photoIsNew))
            {
                if (copyIsNew) newCopies++;
                if (photoIsNew) newPhotoCount++;
            }
        }
        if (cancellationToken.IsCancellationRequested || folderUnreadable) completed = false;
        return new WalkResult(present, newCopies, newPhotoCount, unreadable, completed);
    }

    /// <summary>
    /// Re-checks one known Source. A Source whose folder cannot be found is not connected, and its Copies are kept,
    /// unless <paramref name="missingMeansGone"/>: then its Copies are dropped as gone.
    /// Otherwise new files are recorded, and the Copies under the folder that the walk no longer found are dropped;
    /// their Photos stay. Copies are only dropped after a walk that ran to the end with the folder still there.
    /// </summary>
    /// <param name="otherSources">Sources inside <paramref name="root"/>: walked, and their gone Copies dropped, on their own.</param>
    /// <param name="missingMeansGone">
    /// True when a missing folder was deleted or moved rather than not connected (it is on a drive that is there).
    /// </param>
    public FolderCheck Recheck(string root, IReadOnlyCollection<string> otherSources, bool missingMeansGone, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(root))
        {
            if (!missingMeansGone) return FolderCheck.NotConnected;
            cancellationToken.ThrowIfCancellationRequested();
            using var dropTx = db.BeginTransaction();
            int dropped = DropGoneCopies(dropTx, root, [], otherSources);
            dropTx.Commit();
            return new FolderCheck(true, 0, 0, dropped, 0);
        }

        using var tx = db.BeginTransaction();
        WalkResult walk;
        try
        {
            walk = Walk(tx, root, otherSources, cancellationToken);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The folder went away during the walk (a card pulled out): nothing from this walk is kept.
            return FolderCheck.NotConnected;
        }

        int gone = 0;
        if (walk.Completed && Directory.Exists(root))
            gone = DropGoneCopies(tx, root, walk.Present, otherSources);

        ProposeSessions(tx);
        tx.Commit();
        cancellationToken.ThrowIfCancellationRequested();
        return new FolderCheck(true, walk.NewCopies, walk.NewPhotos, gone, walk.Unreadable.Count);
    }

    /// <summary>
    /// Drops every Copy under <paramref name="folder"/> whose file is no longer there, without walking it: for the
    /// Output folder, where the photographer drops a copied Photo by deleting it by hand. Returns how many went.
    /// </summary>
    public int DropMissingCopies(string folder, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var tx = db.BeginTransaction();
        var gone = db.Query(tx, "SELECT id, path FROM copies", r => (Id: r.GetInt64(0), Path: r.GetString(1)))
            .Where(c => Folders.Contains(folder, c.Path) && !File.Exists(c.Path))
            .ToList();
        foreach (var copy in gone)
            db.Execute(tx, "DELETE FROM copies WHERE id = $id", ("$id", copy.Id));
        tx.Commit();
        return gone.Count;
    }

    public sealed record FolderCheck(bool Connected, int NewCopies, int NewPhotos, int GoneCopies, int Unreadable)
    {
        public static readonly FolderCheck NotConnected = new(false, 0, 0, 0, 0);
    }

    /// <summary>
    /// Drops every Copy under <paramref name="root"/> that is not in <paramref name="present"/>, leaving those under
    /// <paramref name="otherSources"/> to their own walk. Matched in code, not with SQL LIKE, since paths hold '_'.
    /// </summary>
    int DropGoneCopies(SqliteTransaction tx, string root, HashSet<string> present, IReadOnlyCollection<string> otherSources)
    {
        var gone = db.Query(tx, "SELECT id, path FROM copies", r => (Id: r.GetInt64(0), Path: r.GetString(1)))
            .Where(c => Folders.Contains(root, c.Path) && !present.Contains(c.Path) && !otherSources.Any(s => Folders.Contains(s, c.Path)))
            .ToList();
        foreach (var copy in gone)
            db.Execute(tx, "DELETE FROM copies WHERE id = $id", ("$id", copy.Id));
        return gone.Count;
    }

    /// <summary>Records the file at <paramref name="path"/>. Null when it is unchanged since the last scan or cannot be read.</summary>
    (bool CopyIsNew, bool PhotoIsNew)? Record(SqliteTransaction tx, string path, List<UnreadableFile> unreadable)
    {
        var file = new FileInfo(path);
        var modified = file.LastWriteTimeUtc.ToString("O");
        var known = db.Scalar(tx, "SELECT 1 FROM copies WHERE path = $path AND file_size = $size AND modified_utc = $modified",
            ("$path", path), ("$size", file.Length), ("$modified", modified));
        if (known != null) return null;

        // An online-only file (OneDrive and the like) would be downloaded just to be read: it is left out instead.
        const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;
        if ((file.Attributes & (FileAttributes.Offline | RecallOnDataAccess)) != 0)
        {
            unreadable.Add(new UnreadableFile(path, "Online-only file; not downloaded to be read."));
            return null;
        }

        Cr3Metadata cr3;
        ContentFingerprint fingerprint;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.RandomAccess);
            cr3 = Cr3Reader.Read(stream);
            fingerprint = ContentFingerprint.Of(stream);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            unreadable.Add(new UnreadableFile(path, e.Message));
            return null;
        }

        var (photoId, photoIsNew) = FindOrAddPhoto(tx, fingerprint, cr3);
        if (photoIsNew) newPhotos.Add(photoId);
        if (outputFolder != null && newPhotos.Contains(photoId) && Folders.Contains(outputFolder, path))
            db.Execute(tx, "UPDATE photos SET first_met_in_output = 1 WHERE id = $id", ("$id", photoId));
        var copyIsNew = RecordCopy(db, tx, path, file.Length, modified, photoId, cr3);
        return (copyIsNew, photoIsNew);
    }

    /// <summary>
    /// The CR3 files under <paramref name="root"/>, folder by folder; progress is told each folder as it is read.
    /// Folders the skip rules name, and <paramref name="otherSources"/>, are passed over; hidden and system folders
    /// are walked otherwise, so turning a skip off really scans that folder. Folders that cannot be opened are passed
    /// over. Links (junctions, symbolic links) are not followed, so no folder is walked twice and no walk loops;
    /// a OneDrive folder is a reparse point too but not a link, so it is walked.
    /// </summary>
    IEnumerable<string> Cr3Files(string root, IReadOnlyCollection<string> otherSources, CancellationToken cancellationToken)
    {
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive,
            AttributesToSkip = 0,
        };
        var folders = new Stack<string>();
        folders.Push(root);
        while (folders.Count > 0 && !cancellationToken.IsCancellationRequested)
        {
            var folder = folders.Pop();
            folderBeingRead = folder;
            ReportProgress();
            IEnumerable<string> files, subfolders;
            try
            {
                files = Directory.EnumerateFiles(folder, "*.cr3", options).Order(StringComparer.OrdinalIgnoreCase).ToList();
                subfolders = new DirectoryInfo(folder).EnumerateDirectories("*", options)
                    .Where(d => !d.Attributes.HasFlag(FileAttributes.ReparsePoint) || d.LinkTarget == null)
                    .Select(d => d.FullName)
                    .Order(StringComparer.OrdinalIgnoreCase).Reverse().ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Vanished or locked since its parent was listed: what it holds was not seen, so no Copy may be
                // dropped as gone after this walk.
                folderUnreadable = true;
                continue;
            }
            foreach (var file in files)
                if (string.Equals(Path.GetExtension(file), ".cr3", StringComparison.OrdinalIgnoreCase))   // "*.cr3" also matches "x.cr3x" on Windows
                    yield return file;
            foreach (var subfolder in subfolders)
                if (!skipRules.Skips(subfolder) && !otherSources.Contains(subfolder, StringComparer.OrdinalIgnoreCase))
                    folders.Push(subfolder);
        }
    }

    (long Id, bool IsNew) FindOrAddPhoto(SqliteTransaction tx, ContentFingerprint fingerprint, Cr3Metadata cr3)
    {
        var existing = db.Scalar(tx, "SELECT id FROM photos WHERE file_size = $size AND fingerprint = $hash",
            ("$size", fingerprint.Size), ("$hash", fingerprint.Hash));
        if (existing != null) return (Convert.ToInt64(existing), false);

        var id = db.Scalar(tx, """
            INSERT INTO photos (file_size, fingerprint, capture_time, camera_model, camera_serial, orientation)
            VALUES ($size, $hash, $time, $model, $serial, $orientation)
            RETURNING id
            """,
            ("$size", fingerprint.Size), ("$hash", fingerprint.Hash), ("$time", Db.ToDb(cr3.CaptureTime)),
            ("$model", cr3.Camera.Model), ("$serial", cr3.Camera.SerialNumber), ("$orientation", cr3.Orientation));
        return (Convert.ToInt64(id), true);
    }

    /// <summary>Records or refreshes the Copy at <paramref name="path"/>. True when the path was not known before.</summary>
    /// <remarks>Also how Finish records the files it copies into the Output folder.</remarks>
    internal static bool RecordCopy(SqliteConnection db, SqliteTransaction tx, string path, long size, string modified, long photoId, Cr3Metadata cr3)
    {
        bool isNew = db.Scalar(tx, "SELECT 1 FROM copies WHERE path = $path", ("$path", path)) == null;
        db.Execute(tx, """
            INSERT INTO copies (photo_id, path, file_size, modified_utc,
                thumb_offset, thumb_length, thumb_width, thumb_height,
                preview_offset, preview_length, preview_width, preview_height,
                full_offset, full_length, full_width, full_height)
            VALUES ($photo, $path, $size, $modified, $to, $tl, $tw, $th, $po, $pl, $pw, $ph, $fo, $fl, $fw, $fh)
            ON CONFLICT(path) DO UPDATE SET
                photo_id = excluded.photo_id, file_size = excluded.file_size, modified_utc = excluded.modified_utc,
                thumb_offset = excluded.thumb_offset, thumb_length = excluded.thumb_length,
                thumb_width = excluded.thumb_width, thumb_height = excluded.thumb_height,
                preview_offset = excluded.preview_offset, preview_length = excluded.preview_length,
                preview_width = excluded.preview_width, preview_height = excluded.preview_height,
                full_offset = excluded.full_offset, full_length = excluded.full_length,
                full_width = excluded.full_width, full_height = excluded.full_height
            """,
            ("$photo", photoId), ("$path", path), ("$size", size), ("$modified", modified),
            ("$to", cr3.Thumbnail.Offset), ("$tl", cr3.Thumbnail.Length), ("$tw", cr3.Thumbnail.Width), ("$th", cr3.Thumbnail.Height),
            ("$po", cr3.Preview.Offset), ("$pl", cr3.Preview.Length), ("$pw", cr3.Preview.Width), ("$ph", cr3.Preview.Height),
            ("$fo", cr3.FullSize.Offset), ("$fl", cr3.FullSize.Length), ("$fw", cr3.FullSize.Width), ("$fh", cr3.FullSize.Height));
        return isNew;
    }

    /// <summary>Puts every Photo that has no Session yet into the proposed Session for its shooting day.</summary>
    void ProposeSessions(SqliteTransaction tx)
    {
        var unplaced = db.Query(tx, "SELECT id, capture_time FROM photos WHERE session_id IS NULL AND first_met_in_output = 0",
            r => (Id: r.GetInt64(0), Time: Db.CaptureTimeFromDb(r.GetString(1))));
        foreach (var day in SessionProposal.ByShootingDay(unplaced, p => p.Time))
        {
            var dayText = day.Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var sessionId = db.Scalar(tx, "SELECT id FROM sessions WHERE proposed_day = $day", ("$day", dayText))
                ?? db.Scalar(tx, "INSERT INTO sessions (proposed_day) VALUES ($day) RETURNING id", ("$day", dayText));
            foreach (var photo in day.Photos)
                db.Execute(tx, "UPDATE photos SET session_id = $session WHERE id = $id", ("$session", sessionId), ("$id", photo.Id));
        }
    }
}
