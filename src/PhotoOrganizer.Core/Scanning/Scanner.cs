using Microsoft.Data.Sqlite;
using PhotoOrganizer.Core.Cr3;
using PhotoOrganizer.Core.Grouping;
using PhotoOrganizer.Core.Identity;
using PhotoOrganizer.Core.Storage;

namespace PhotoOrganizer.Core.Scanning;

/// <summary>
/// Walks the Sources for CR3 files and records them as Photos and Copies, then proposes Sessions for new Photos.
/// Everything one scan records is committed together, also when it is cancelled, so the library stays consistent and
/// the next scan picks up whatever this one did not reach.
/// </summary>
/// <remarks>
/// A Photo is "first met in the Output folder" when the scan that first finds it finds a Copy of it inside
/// <paramref name="outputFolder"/>, wherever else that scan also finds it. Such a Photo is never proposed for a
/// Session, so it is not offered for review, also when it turns up in a Source later.
/// </remarks>
sealed class Scanner(SqliteConnection db, SkipRules skipRules, string? outputFolder)
{
    /// <summary>Photos this scan added to the library.</summary>
    readonly HashSet<long> newPhotos = [];

    /// <summary>How often, at most, progress is reported while files are found inside one folder.</summary>
    static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);

    /// <param name="roots">Normalized folders to walk. A root that does not exist is reported as not connected.</param>
    public ScanResult Scan(IReadOnlyList<string> roots, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        int found = 0, newCopies = 0, newPhotoCount = 0;
        var unreadable = new List<UnreadableFile>();
        var notConnected = new List<string>();
        var lastReport = System.Diagnostics.Stopwatch.StartNew();
        var lastFolder = "";
        using var tx = db.BeginTransaction();

        foreach (var root in OutermostOnly(roots))
        {
            if (cancellationToken.IsCancellationRequested) break;
            if (!Directory.Exists(root))
            {
                notConnected.Add(root);
                continue;
            }
            foreach (var path in Cr3Files(root, folder => progress?.Report(new ScanProgress(found, lastFolder = folder)), cancellationToken))
            {
                if (cancellationToken.IsCancellationRequested) break;
                found++;
                if (lastReport.Elapsed >= ProgressInterval)
                {
                    progress?.Report(new ScanProgress(found, lastFolder));
                    lastReport.Restart();
                }
                if (Record(tx, path, unreadable) is var (copyIsNew, photoIsNew))
                {
                    if (copyIsNew) newCopies++;
                    if (photoIsNew) newPhotoCount++;
                }
            }
        }
        progress?.Report(new ScanProgress(found, lastFolder));

        ProposeSessions(tx);
        tx.Commit();
        cancellationToken.ThrowIfCancellationRequested();
        return new ScanResult(found, newCopies, newPhotoCount, unreadable) { NotConnected = notConnected };
    }

    /// <summary>Drops a root that lies inside another root, so no folder is walked twice.</summary>
    static IEnumerable<string> OutermostOnly(IReadOnlyList<string> roots) =>
        roots.Where(r => !roots.Any(other => !string.Equals(other, r, StringComparison.OrdinalIgnoreCase) && Folders.Contains(other, r)))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Records the file at <paramref name="path"/>. Null when it is unchanged since the last scan or cannot be read.</summary>
    (bool CopyIsNew, bool PhotoIsNew)? Record(SqliteTransaction tx, string path, List<UnreadableFile> unreadable)
    {
        var file = new FileInfo(path);
        var modified = file.LastWriteTimeUtc.ToString("O");
        var known = db.Scalar(tx, "SELECT 1 FROM copies WHERE path = $path AND file_size = $size AND modified_utc = $modified",
            ("$path", path), ("$size", file.Length), ("$modified", modified));
        if (known != null) return null;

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
        var copyIsNew = RecordCopy(tx, path, file.Length, modified, photoId, cr3);
        return (copyIsNew, photoIsNew);
    }

    /// <summary>
    /// The CR3 files under <paramref name="root"/>, folder by folder. <paramref name="entering"/> is told each folder
    /// as it is read. Folders the skip rules name are passed over; hidden and system folders are walked otherwise,
    /// so turning a skip off really scans that folder. Folders that cannot be opened are passed over.
    /// Links (junctions, symbolic links) are not followed, so no folder is walked twice and no walk loops.
    /// </summary>
    IEnumerable<string> Cr3Files(string root, Action<string> entering, CancellationToken cancellationToken)
    {
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        var folders = new Stack<string>();
        folders.Push(root);
        while (folders.Count > 0 && !cancellationToken.IsCancellationRequested)
        {
            var folder = folders.Pop();
            entering(folder);
            IEnumerable<string> files, subfolders;
            try
            {
                files = Directory.EnumerateFiles(folder, "*.cr3", options).Order(StringComparer.OrdinalIgnoreCase).ToList();
                subfolders = Directory.EnumerateDirectories(folder, "*", options).Order(StringComparer.OrdinalIgnoreCase).Reverse().ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;   // vanished or locked since its parent was listed
            }
            foreach (var file in files)
                if (string.Equals(Path.GetExtension(file), ".cr3", StringComparison.OrdinalIgnoreCase))   // "*.cr3" also matches "x.cr3x" on Windows
                    yield return file;
            foreach (var subfolder in subfolders)
                if (!skipRules.Skips(subfolder)) folders.Push(subfolder);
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
    bool RecordCopy(SqliteTransaction tx, string path, long size, string modified, long photoId, Cr3Metadata cr3)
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
