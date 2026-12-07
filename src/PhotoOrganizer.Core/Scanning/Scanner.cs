using Microsoft.Data.Sqlite;
using PhotoOrganizer.Core.Cr3;
using PhotoOrganizer.Core.Grouping;
using PhotoOrganizer.Core.Identity;
using PhotoOrganizer.Core.Storage;

namespace PhotoOrganizer.Core.Scanning;

/// <summary>Walks one folder for CR3 files and records them as Photos and Copies, then proposes Sessions for new Photos.</summary>
sealed class Scanner(SqliteConnection db)
{
    public ScanResult Scan(string folder, CancellationToken cancellationToken)
    {
        var root = NormalizeFolder(folder);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException($"Folder not found: {root}");

        int found = 0, newCopies = 0, newPhotos = 0;
        var unreadable = new List<UnreadableFile>();
        using var tx = db.BeginTransaction();
        db.Execute(tx, "INSERT INTO sources (path, added_at) VALUES ($path, $at) ON CONFLICT(path) DO NOTHING",
            ("$path", root), ("$at", DateTime.UtcNow.ToString("O")));

        foreach (var path in Cr3Files(root))
        {
            if (cancellationToken.IsCancellationRequested) break;
            found++;
            var file = new FileInfo(path);
            var modified = file.LastWriteTimeUtc.ToString("O");
            var known = db.Scalar(tx, "SELECT 1 FROM copies WHERE path = $path AND file_size = $size AND modified_utc = $modified",
                ("$path", path), ("$size", file.Length), ("$modified", modified));
            if (known != null) continue;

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
                continue;
            }

            var (photoId, isNew) = FindOrAddPhoto(tx, fingerprint, cr3);
            if (isNew) newPhotos++;
            if (RecordCopy(tx, path, file.Length, modified, photoId, cr3)) newCopies++;
        }

        ProposeSessions(tx);
        tx.Commit();
        cancellationToken.ThrowIfCancellationRequested();
        return new ScanResult(found, newCopies, newPhotos, unreadable);
    }

    static string NormalizeFolder(string folder)
    {
        var full = Path.GetFullPath(folder);
        var trimmed = Path.TrimEndingDirectorySeparator(full);
        // Keep "D:\" for a drive root rather than "D:".
        return Path.GetPathRoot(full) == full ? full : trimmed;
    }

    static IEnumerable<string> Cr3Files(string root) =>
        Directory.EnumerateFiles(root, "*", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive,
            // Hidden and system entries (such as $RECYCLE.BIN) are skipped for now; #4 owns the skip rules.
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        })
        .Where(p => string.Equals(Path.GetExtension(p), ".cr3", StringComparison.OrdinalIgnoreCase));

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
        var unplaced = db.Query(tx, "SELECT id, capture_time FROM photos WHERE session_id IS NULL",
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
