using System.Globalization;
using Microsoft.Data.Sqlite;
using PhotoOrganizer.Core.Scanning;
using PhotoOrganizer.Core.Storage;

namespace PhotoOrganizer.Core;

/// <summary>A Session as the Session list shows it. <see cref="Date"/> is the day of its first Photo.</summary>
public sealed record SessionSummary(long Id, string? Name, DateTime FirstCapture, DateTime LastCapture, int PhotoCount)
{
    public DateOnly Date => DateOnly.FromDateTime(FirstCapture);
}

/// <summary>A drive or folder the photographer lets the app scan.</summary>
public sealed record Source(long Id, string Path);

/// <summary>A file with a CR3 extension the scan could not read, and why. It is not recorded as a Photo.</summary>
public sealed record UnreadableFile(string Path, string Reason);

/// <summary>What one scan did.</summary>
public sealed record ScanResult(int FilesFound, int NewCopies, int NewPhotos, IReadOnlyList<UnreadableFile> Unreadable);

/// <summary>
/// The library below the screens: every operation the screens call, over one SQLite database.
/// This is the main test seam: tests open a library on a temporary data directory, scan temporary folders,
/// and check what is listed.
/// </summary>
/// <remarks>
/// The data directory is always passed in. Deciding where it is (the user's %LOCALAPPDATA%\PhotoOrganizer,
/// or an override) is the app's job at start-up, so no test can reach the real library.
/// Not thread-safe: one caller at a time.
/// </remarks>
public sealed class PhotoLibrary : IDisposable
{
    public const string DatabaseFileName = "library.db";

    readonly SqliteConnection db;

    PhotoLibrary(string dataDirectory, SqliteConnection db)
    {
        DataDirectory = dataDirectory;
        this.db = db;
    }

    /// <summary>The folder holding the database. Created if missing.</summary>
    public string DataDirectory { get; }

    /// <summary>Opens (creating and migrating if needed) the library kept in <paramref name="dataDirectory"/>.</summary>
    public static PhotoLibrary Open(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        dataDirectory = Path.GetFullPath(dataDirectory);
        Directory.CreateDirectory(dataDirectory);
        var connection = Db.Open(Path.Combine(dataDirectory, DatabaseFileName));
        try
        {
            Migrator.Apply(connection);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
        return new PhotoLibrary(dataDirectory, connection);
    }

    /// <summary>True until the first Source is added.</summary>
    public bool IsEmpty => Convert.ToInt64(db.Scalar(null, "SELECT COUNT(*) FROM sources")) == 0;

    /// <summary>
    /// Remembers <paramref name="folder"/> as a Source, records every CR3 file in it and its subfolders as a Copy of its Photo,
    /// and proposes Sessions for the new Photos. Files are only read; nothing is written into the folder.
    /// Scanning the same folder again changes nothing unless files changed.
    /// </summary>
    public ScanResult Scan(string folder, CancellationToken cancellationToken = default) =>
        new Scanner(db).Scan(folder, cancellationToken);

    /// <summary>
    /// Re-checks every known Source once, as the app does when it starts: new files become Copies (and Photos, placed in
    /// the Session of their shooting day), files that are gone are no longer Copies (their Photos and everything recorded
    /// about them stay), and a Source that cannot be found is reported as not connected with its Copies kept.
    /// Nothing watches the disk afterwards.
    /// </summary>
    public SourceCheck RecheckSources(CancellationToken cancellationToken = default)
    {
        var scanner = new Scanner(db);
        int newFiles = 0, newPhotos = 0, gone = 0, unreadable = 0;
        var notConnected = new List<Source>();
        foreach (var source in ListSources())
        {
            var found = scanner.Recheck(source.Path, cancellationToken);
            if (!found.Connected) notConnected.Add(source);
            newFiles += found.NewCopies;
            newPhotos += found.NewPhotos;
            gone += found.GoneCopies;
            unreadable += found.Unreadable;
        }
        var check = new SourceCheck(DateTime.UtcNow, newFiles, newPhotos, gone, notConnected, unreadable);
        Remember(check);
        return check;
    }

    void Remember(SourceCheck check)
    {
        using var tx = db.BeginTransaction();
        var id = db.Scalar(tx, """
            INSERT INTO source_checks (checked_at, new_files, new_photos, files_gone, unreadable_files)
            VALUES ($at, $new, $photos, $gone, $unreadable)
            RETURNING id
            """,
            ("$at", check.CheckedAtUtc.ToString("O", CultureInfo.InvariantCulture)), ("$new", check.NewFiles),
            ("$photos", check.NewPhotos), ("$gone", check.FilesGone), ("$unreadable", check.UnreadableFiles));
        foreach (var source in check.NotConnected)
            db.Execute(tx, "INSERT INTO source_check_not_connected (check_id, source_id) VALUES ($check, $source)",
                ("$check", id), ("$source", source.Id));
        tx.Commit();
    }

    /// <summary>The last re-check of the Sources, or null if they were never re-checked.</summary>
    public SourceCheck? LastSourceCheck()
    {
        var last = db.Query(null, """
            SELECT id, checked_at, new_files, new_photos, files_gone, unreadable_files
            FROM source_checks ORDER BY id DESC LIMIT 1
            """,
            r => (Id: r.GetInt64(0),
                At: DateTime.Parse(r.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                New: r.GetInt32(2), Photos: r.GetInt32(3), Gone: r.GetInt32(4), Unreadable: r.GetInt32(5)))
            .SingleOrDefault();
        if (last.Id == 0) return null;
        var notConnected = db.Query(null, """
            SELECT s.id, s.path FROM source_check_not_connected n JOIN sources s ON s.id = n.source_id
            WHERE n.check_id = $check ORDER BY s.id
            """,
            r => new Source(r.GetInt64(0), r.GetString(1)), ("$check", last.Id));
        return new SourceCheck(last.At, last.New, last.Photos, last.Gone, notConnected, last.Unreadable);
    }

    /// <summary>How many Photos and Sessions are shown, how many files are known and how many Duplicates are hidden.</summary>
    public LibraryTotals Totals() => db.Query(null, """
        SELECT
            (SELECT COUNT(*) FROM photos WHERE session_id IS NOT NULL),
            (SELECT COUNT(DISTINCT session_id) FROM photos WHERE session_id IS NOT NULL),
            (SELECT COUNT(*) FROM copies),
            (SELECT COUNT(DISTINCT photo_id) FROM copies)
        """,
        r => (Photos: r.GetInt32(0), Sessions: r.GetInt32(1), Files: r.GetInt32(2), PhotosWithAFile: r.GetInt32(3)))
        .Select(c => new LibraryTotals(c.Photos, c.Sessions, c.Files, c.Files - c.PhotosWithAFile))
        .Single();

    /// <summary>The Sessions, newest first.</summary>
    public IReadOnlyList<SessionSummary> ListSessions() => db.Query(null, """
        SELECT s.id, s.name, MIN(p.capture_time), MAX(p.capture_time), COUNT(*)
        FROM sessions s JOIN photos p ON p.session_id = s.id
        GROUP BY s.id
        ORDER BY MIN(p.capture_time) DESC, s.id DESC
        """,
        r => new SessionSummary(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1),
            Db.CaptureTimeFromDb(r.GetString(2)), Db.CaptureTimeFromDb(r.GetString(3)), r.GetInt32(4)));

    /// <summary>The Sources, in the order they were added.</summary>
    public IReadOnlyList<Source> ListSources() =>
        db.Query(null, "SELECT id, path FROM sources ORDER BY id", r => new Source(r.GetInt64(0), r.GetString(1)));

    public void Dispose() => db.Dispose();
}
