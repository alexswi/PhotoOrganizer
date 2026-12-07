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
public sealed record Source(long Id, string Path)
{
    /// <summary>True when the Source was on a memory card (a removable drive) when it was chosen.</summary>
    public bool IsMemoryCard { get; init; }
}

/// <summary>A file with a CR3 extension the scan could not read, and why. It is not recorded as a Photo.</summary>
public sealed record UnreadableFile(string Path, string Reason);

/// <summary>What one scan did.</summary>
public sealed record ScanResult(int FilesFound, int NewCopies, int NewPhotos, IReadOnlyList<UnreadableFile> Unreadable)
{
    /// <summary>Sources that were not there to scan, such as a memory card that is not in the reader.</summary>
    public IReadOnlyList<string> NotConnected { get; init; } = [];
}

/// <summary>How far a running scan has got: CR3 files found so far, and the folder being read.</summary>
public sealed record ScanProgress(int FilesFound, string Folder);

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

    PhotoLibrary(string dataDirectory, SqliteConnection db, IDrives drives)
    {
        DataDirectory = dataDirectory;
        this.db = db;
        Drives = drives;
    }

    /// <summary>The folder holding the database. Created if missing.</summary>
    public string DataDirectory { get; }

    /// <summary>The PC's drives, as the first-run screen lists them and as the scan tells memory cards apart.</summary>
    public IDrives Drives { get; }

    /// <summary>Opens (creating and migrating if needed) the library kept in <paramref name="dataDirectory"/>.</summary>
    /// <param name="drives">The PC's drives; tests pass a stand-in that declares temporary folders to be drives and memory cards.</param>
    public static PhotoLibrary Open(string dataDirectory, IDrives? drives = null)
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
        return new PhotoLibrary(dataDirectory, connection, drives ?? new WindowsDrives());
    }

    /// <summary>True until the first Source is added.</summary>
    public bool IsEmpty => Convert.ToInt64(db.Scalar(null, "SELECT COUNT(*) FROM sources")) == 0;

    /// <summary>
    /// Remembers <paramref name="folder"/> as a Source, records every CR3 file in it and its subfolders as a Copy of its Photo,
    /// and proposes Sessions for the new Photos. Files are only read; nothing is written into the folder.
    /// Scanning the same folder again changes nothing unless files changed.
    /// </summary>
    public ScanResult Scan(string folder, CancellationToken cancellationToken = default) =>
        Scan(folder, progress: null, cancellationToken);

    /// <inheritdoc cref="Scan(string, CancellationToken)"/>
    /// <param name="progress">Told the number of files found and the folder being read, from the scanning thread.</param>
    public ScanResult Scan(string folder, IProgress<ScanProgress>? progress, CancellationToken cancellationToken = default)
    {
        var root = Folders.Normalize(folder);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException($"Folder not found: {root}");
        AddSource(root);
        return NewScanner().Scan([root], progress, cancellationToken);
    }

    Scanner NewScanner() =>
        new(db, new SkipRules(Drives, Enum.GetValues<SkippedFolder>().Where(IsSkipped).ToHashSet()), OutputFolder);

    /// <summary>True when scans pass over folders of this kind. Every kind is skipped until the photographer says otherwise.</summary>
    public bool IsSkipped(SkippedFolder folder) => GetSetting(SkipSetting(folder)) != "0";

    /// <summary>Turns skipping folders of this kind on or off for every later scan.</summary>
    public void SetSkipped(SkippedFolder folder, bool skip) => SetSetting(SkipSetting(folder), skip ? "1" : "0");

    static string SkipSetting(SkippedFolder folder) => "skip." + folder;

    /// <summary>
    /// Scans every Source (what the Scan button does). A Source that is not connected is passed over and named in
    /// the result. Cancelling stops the walk, keeps what was found so far and throws <see cref="OperationCanceledException"/>;
    /// a later scan finds whatever the cancelled one did not reach.
    /// </summary>
    public ScanResult ScanSources(IProgress<ScanProgress>? progress = null, CancellationToken cancellationToken = default) =>
        NewScanner().Scan(ListSources().Select(s => s.Path).ToList(), progress, cancellationToken);

    /// <summary>
    /// Lets the app scan <paramref name="folder"/>, a whole drive (<c>G:\</c>) or a folder in one. Nothing is read
    /// until a scan. Adding a Source twice changes nothing.
    /// </summary>
    public void AddSource(string folder)
    {
        var path = Folders.Normalize(folder);
        db.Execute(null, "INSERT INTO sources (path, added_at, memory_card) VALUES ($path, $at, $card) ON CONFLICT(path) DO NOTHING",
            ("$path", path), ("$at", DateTime.UtcNow.ToString("O")), ("$card", Drives.IsMemoryCard(path) ? 1 : 0));
    }

    /// <summary>Stops scanning <paramref name="folder"/>. Photos already found in it stay in the library.</summary>
    public void RemoveSource(string folder) =>
        db.Execute(null, "DELETE FROM sources WHERE path = $path", ("$path", Folders.Normalize(folder)));

    /// <summary>
    /// The folder that receives the Kept Photos, one subfolder per Session. Null until the photographer chooses it
    /// on the first run; the app opens on the first-run screen until then.
    /// </summary>
    public string? OutputFolder => GetSetting(OutputFolderSetting);

    /// <summary>Remembers <paramref name="folder"/> as the Output folder. It does not have to exist yet.</summary>
    public void SetOutputFolder(string folder) => SetSetting(OutputFolderSetting, Folders.Normalize(folder));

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
        db.Query(null, "SELECT id, path, memory_card FROM sources ORDER BY id",
            r => new Source(r.GetInt64(0), r.GetString(1)) { IsMemoryCard = r.GetInt64(2) != 0 });

    const string OutputFolderSetting = "output_folder";

    string? GetSetting(string key) => (string?)db.Scalar(null, "SELECT value FROM settings WHERE key = $key", ("$key", key));

    void SetSetting(string key, string value) => db.Execute(null,
        "INSERT INTO settings (key, value) VALUES ($key, $value) ON CONFLICT(key) DO UPDATE SET value = excluded.value",
        ("$key", key), ("$value", value));

    public void Dispose() => db.Dispose();
}
