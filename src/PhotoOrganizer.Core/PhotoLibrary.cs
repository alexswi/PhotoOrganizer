using System.Globalization;
using Microsoft.Data.Sqlite;
using PhotoOrganizer.Core.Cr3;
using PhotoOrganizer.Core.Developed;
using PhotoOrganizer.Core.Finish;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Core.Scanning;
using PhotoOrganizer.Core.Sessions;
using PhotoOrganizer.Core.Storage;

namespace PhotoOrganizer.Core;

/// <summary>A Session as the Session list shows it. <see cref="Date"/> is the day of its first Photo.</summary>
public sealed record SessionSummary(long Id, string? Name, DateTime FirstCapture, DateTime LastCapture, int PhotoCount)
{
    public DateOnly Date => DateOnly.FromDateTime(FirstCapture);

    /// <summary>The day of its last Photo; later than <see cref="Date"/> for a Session that spans several days.</summary>
    public DateOnly LastDate => DateOnly.FromDateTime(LastCapture);

    /// <summary>How many of the Photos it offers for review are Kept, Rejected and Undecided (Developed ones are not counted).</summary>
    public DecisionCounts Counts { get; init; } = new(0, 0, PhotoCount);
}

/// <summary>A drive or folder the photographer lets the app scan.</summary>
public sealed record Source(long Id, string Path)
{
    /// <summary>True when the Source was on a memory card (a removable drive) when it was chosen.</summary>
    public bool IsMemoryCard { get; init; }
}

/// <summary>A file with a CR3 extension the scan could not read, and why. It is not recorded as a Photo.</summary>
public sealed record UnreadableFile(string Path, string Reason);

/// <summary>
/// What one scan did. <see cref="FilesFound"/> counts the CR3 files met, read or not; those read are Copies.
/// </summary>
public sealed record ScanResult(int FilesFound, int NewCopies, int NewPhotos, IReadOnlyList<UnreadableFile> Unreadable);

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
    readonly DevelopedFolders developed;
    readonly IRecycleBin? recycleBin;

    PhotoLibrary(string dataDirectory, SqliteConnection db, IDrives drives, IRecycleBin? recycleBin)
    {
        DataDirectory = dataDirectory;
        this.db = db;
        Drives = drives;
        this.recycleBin = recycleBin;
        developed = new DevelopedFolders(db);
    }

    /// <summary>The folder holding the database. Created if missing.</summary>
    public string DataDirectory { get; }

    /// <summary>The PC's drives, as the first-run screen lists them and as the scan tells memory cards apart.</summary>
    public IDrives Drives { get; }

    /// <summary>Opens (creating and migrating if needed) the library kept in <paramref name="dataDirectory"/>.</summary>
    /// <param name="drives">The PC's drives; tests pass a stand-in that declares temporary folders to be drives and memory cards.</param>
    /// <param name="recycleBin">
    /// Where <see cref="CleanUp"/> sends the files it removes. There is no default: the app passes the real Recycle Bin,
    /// tests a stand-in that records what would be removed. Without one, Clean-up cannot be carried out.
    /// </param>
    public static PhotoLibrary Open(string dataDirectory, IDrives? drives = null, IRecycleBin? recycleBin = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        dataDirectory = Path.GetFullPath(dataDirectory);
        Directory.CreateDirectory(dataDirectory);
        var connection = Db.Open(Path.Combine(dataDirectory, DatabaseFileName));
        try
        {
            Migrator.Apply(connection);
            return new PhotoLibrary(dataDirectory, connection, drives ?? new WindowsDrives(), recycleBin);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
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
        return NewScanner(progress).Scan(root, cancellationToken);
    }

    Scanner NewScanner(IProgress<ScanProgress>? progress) =>
        new(db, new SkipRules(Drives, Enum.GetValues<SkippedFolder>().Where(IsSkipped).ToHashSet()), OutputFolder, progress);

    /// <summary>True when scans pass over folders of this kind. Every kind is skipped until the photographer says otherwise.</summary>
    public bool IsSkipped(SkippedFolder folder) => GetSetting(SkipSetting(folder)) != "0";

    /// <summary>Turns skipping folders of this kind on or off for every later scan.</summary>
    public void SetSkipped(SkippedFolder folder, bool skip) => SetSetting(SkipSetting(folder), skip ? "1" : "0");

    static string SkipSetting(SkippedFolder folder) => "skip." + folder;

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

    /// <summary>The Developed folders, ordered by path.</summary>
    public IReadOnlyList<string> ListDevelopedFolders() => developed.List();

    /// <summary>
    /// "Where to look" on the first-run screen: every drive with the Sources and Developed folders inside it. A Source
    /// on a drive that is not connected (a card not in the reader) is listed under that drive, so it can still be
    /// unticked; a Developed folder is listed whether it is a Source or not, so it can always be unmarked.
    /// </summary>
    /// <param name="alsoShown">Other folders to list under their drive, such as those unticked on this visit.</param>
    public IReadOnlyList<DrivePlace> WhereToLook(IEnumerable<string> alsoShown) =>
        PlaceGrouping.ByDrive(Drives, ListSources(), ListDevelopedFolders(), alsoShown);

    /// <summary>
    /// Marks <paramref name="folder"/> as a Developed folder, or unmarks it, and remembers that. Every Photo with a Copy
    /// in it (or in a subfolder of it) is Developed from then on: not offered for review and not counted in its Session,
    /// wherever its other Copies lie. The list changes at once, without a scan. The folder need not be a Source.
    /// </summary>
    public void SetDevelopedFolder(string folder, bool developed) => this.developed.Set(folder, developed);

    /// <summary>True when <paramref name="path"/> (a file or a folder) is a Developed folder or lies inside one.</summary>
    public bool IsInDevelopedFolder(string path) => developed.Contains(path);

    /// <summary>True when the Photo has a Copy in a Developed folder: it is not offered for review.</summary>
    public bool IsDeveloped(long photoId) => developed.IsDeveloped(photoId);

    /// <summary>
    /// The folder that receives the Kept Photos, one subfolder per Session. Null until the photographer chooses it
    /// on the first run; the app opens on the first-run screen until then.
    /// </summary>
    public string? OutputFolder => GetSetting(OutputFolderSetting);

    /// <summary>Remembers <paramref name="folder"/> as the Output folder. It does not have to exist yet.</summary>
    public void SetOutputFolder(string folder) => SetSetting(OutputFolderSetting, Folders.Normalize(folder));

    /// <summary>
    /// Re-checks every known Source once, as the app does when it starts: new files become Copies (and Photos, placed in
    /// the Session of their shooting day), files that are gone are no longer Copies (their Photos and everything recorded
    /// about them stay), and a Source that cannot be found is reported as not connected with its Copies kept, unless
    /// its drive is connected and ready and not a memory card: then the folder was deleted or moved, and its Copies are
    /// gone. A Copy in the Output folder whose file was deleted by hand is gone too, so its Photo is no longer copied
    /// (nor locked in the review). Nothing watches the disk afterwards.
    /// </summary>
    public SourceCheck RecheckSources(CancellationToken cancellationToken = default) => RecheckSources(progress: null, cancellationToken);

    /// <summary>
    /// <inheritdoc cref="RecheckSources(CancellationToken)"/>
    /// This is also what the Scan button does, on the first run and from the Session list. A folder that is a Source
    /// inside another Source is read once. Cancelling stops the walk, keeps what was found so far (dropping no Copy)
    /// and throws <see cref="OperationCanceledException"/>; the next scan finds whatever the cancelled one did not reach.
    /// </summary>
    /// <param name="progress">Told the number of files found and the folder being read, from the scanning thread.</param>
    public SourceCheck RecheckSources(IProgress<ScanProgress>? progress, CancellationToken cancellationToken = default)
    {
        var scanner = NewScanner(progress);
        int newCopies = 0, newPhotos = 0, gone = 0, unreadable = 0;
        var notConnected = new List<Source>();
        var sources = ListSources();
        foreach (var source in sources)
        {
            var inside = sources.Where(s => s.Id != source.Id && Folders.Contains(source.Path, s.Path) && !Folders.Contains(s.Path, source.Path))
                .Select(s => s.Path).ToList();
            var found = scanner.Recheck(source.Path, inside, MissingMeansGone(source.Path, source.IsMemoryCard), cancellationToken);
            if (!found.Connected) notConnected.Add(source);
            newCopies += found.NewCopies;
            newPhotos += found.NewPhotos;
            gone += found.GoneCopies;
            unreadable += found.Unreadable;
        }
        // The Output folder is checked too, Source or not: a Photo dropped from it by hand is no longer copied there.
        if (OutputFolder is { } output && (Directory.Exists(output) || MissingMeansGone(output, onMemoryCard: false)))
            gone += scanner.DropMissingCopies(output, cancellationToken);
        scanner.ReportProgress();
        var check = new SourceCheck(DateTime.UtcNow, newCopies, newPhotos, gone, notConnected, unreadable);
        Remember(check);
        return check;
    }

    /// <summary>
    /// True when <paramref name="folder"/>, if missing, was deleted or moved: its drive is connected and ready. A folder
    /// on a memory card is never taken for gone, since another card may be in the reader.
    /// </summary>
    bool MissingMeansGone(string folder, bool onMemoryCard) =>
        !onMemoryCard && !Drives.IsMemoryCard(folder) && Drives.IsReady(folder);

    void Remember(SourceCheck check)
    {
        using var tx = db.BeginTransaction();
        var id = db.Scalar(tx, """
            INSERT INTO source_checks (checked_at, new_files, new_photos, files_gone, unreadable_files)
            VALUES ($at, $new, $photos, $gone, $unreadable)
            RETURNING id
            """,
            ("$at", check.CheckedAtUtc.ToString("O", CultureInfo.InvariantCulture)), ("$new", check.NewCopies),
            ("$photos", check.NewPhotos), ("$gone", check.CopiesGone), ("$unreadable", check.UnreadableFiles));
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
            SELECT s.id, s.path, s.memory_card FROM source_check_not_connected n JOIN sources s ON s.id = n.source_id
            WHERE n.check_id = $check ORDER BY s.id
            """,
            r => new Source(r.GetInt64(0), r.GetString(1)) { IsMemoryCard = r.GetInt64(2) != 0 }, ("$check", last.Id));
        return new SourceCheck(last.At, last.New, last.Photos, last.Gone, notConnected, last.Unreadable);
    }

    /// <summary>
    /// How many Photos and Sessions are shown (as <see cref="ListSessions"/> shows them, so not the Developed Photos),
    /// how many Copies are known and how many Duplicates are hidden among the Photos shown.
    /// </summary>
    public LibraryTotals Totals()
    {
        var (photos, sessions, copies) = db.Query(null, $"""
            WITH shown AS (SELECT session_id FROM photos
                           WHERE session_id IS NOT NULL AND {DevelopedFolders.NotDeveloped("id")})
            SELECT (SELECT COUNT(*) FROM shown), (SELECT COUNT(DISTINCT session_id) FROM shown), (SELECT COUNT(*) FROM copies)
            """,
            r => (r.GetInt32(0), r.GetInt32(1), r.GetInt32(2))).Single();
        // A Duplicate is a second Copy of a Photo shown, on the Sources: the Output folder holds the chosen Photos, not
        // Duplicates. Matched in code, not with SQL LIKE, since paths hold '_'.
        var output = OutputFolder;
        var copiesOfShownPhotos = db.Query(null, $"""
            SELECT c.photo_id, c.path FROM copies c JOIN photos p ON p.id = c.photo_id
            WHERE p.session_id IS NOT NULL AND {DevelopedFolders.NotDeveloped("p.id")}
            """,
            r => (PhotoId: r.GetInt64(0), Path: r.GetString(1)))
            .Where(c => output == null || !Folders.Contains(output, c.Path))
            .ToList();
        int duplicates = copiesOfShownPhotos.Count - copiesOfShownPhotos.Select(c => c.PhotoId).Distinct().Count();
        return new LibraryTotals(photos, sessions, copies, duplicates);
    }

    /// <summary>
    /// The Sessions, newest first, with the Photos they offer for review: Developed Photos are not counted, and a Session
    /// whose Photos are all Developed is not listed.
    /// </summary>
    public IReadOnlyList<SessionSummary> ListSessions() => db.Query(null, $"""
        SELECT s.id, s.name, MIN(p.capture_time), MAX(p.capture_time), COUNT(*),
               SUM(p.state = {(int)Decision.Kept}), SUM(p.state = {(int)Decision.Rejected}), SUM(p.state = {(int)Decision.Undecided})
        FROM sessions s JOIN photos p ON p.session_id = s.id
        WHERE {DevelopedFolders.NotDeveloped("p.id")}
        GROUP BY s.id
        ORDER BY MIN(p.capture_time) DESC, s.id DESC
        """,
        r => new SessionSummary(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1),
            Db.CaptureTimeFromDb(r.GetString(2)), Db.CaptureTimeFromDb(r.GetString(3)), r.GetInt32(4))
        {
            Counts = new DecisionCounts(Kept: r.GetInt32(5), Rejected: r.GetInt32(6), Undecided: r.GetInt32(7)),
        });

    /// <summary>
    /// Opens a Session for review: the Photos it offers (not the Developed ones) in capture order, split into Sequences,
    /// with their decisions, on the Photo where the review of this Session was last left (its first Photo if never
    /// reviewed, or if that Photo is no longer offered in it). Every decision and move in the review is saved to this
    /// library as it is made, on the screen's thread; the Photos and Copies are a snapshot, so the review can read image
    /// files from other threads. A Kept Photo already copied to the Output folder (<see cref="IsCopiedToOutputFolder"/>)
    /// stays in the review, locked (<see cref="ReviewState.IsCopied"/>); a review open during a Finish does not learn of it.
    /// So is a Rejected Photo with no Copy left (<see cref="ReviewState.HasNoFileLeft"/>). Del in the review is
    /// <see cref="RecyclePhoto"/>.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There is no Session with this id, or it offers no Photo for review.</exception>
    public ReviewState OpenReview(long sessionId)
    {
        var session = ListSessions().FirstOrDefault(s => s.Id == sessionId)
            ?? throw new KeyNotFoundException($"There is no Session {sessionId}.");
        var sources = ListSources().Select(s => s.Path).ToList();
        var photos = new Dictionary<long, (DateTime Time, Camera Camera, int Orientation, List<PhotoCopy> Copies)>();
        var decisions = new Dictionary<long, Decision>();
        foreach (var row in db.Query(null, $"""
            SELECT p.id, p.capture_time, p.camera_model, p.camera_serial, p.orientation, p.state,
                   c.path, c.thumb_offset, c.thumb_length, c.thumb_width, c.thumb_height,
                   c.preview_offset, c.preview_length, c.preview_width, c.preview_height,
                   c.full_offset, c.full_length, c.full_width, c.full_height
            FROM photos p LEFT JOIN copies c ON c.photo_id = p.id
            WHERE p.session_id = $session AND {DevelopedFolders.NotDeveloped("p.id")}
            ORDER BY p.id, c.id
            """,
            r => (Id: r.GetInt64(0), Time: Db.CaptureTimeFromDb(r.GetString(1)),
                  Camera: new Camera(r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)), Orientation: r.GetInt32(4),
                  Decision: (Decision)r.GetInt32(5),
                  Copy: r.IsDBNull(6) ? null : new PhotoCopy(r.GetString(6),
                      new EmbeddedJpeg(r.GetInt64(7), r.GetInt32(8), r.GetInt32(9), r.GetInt32(10)),
                      new EmbeddedJpeg(r.GetInt64(11), r.GetInt32(12), r.GetInt32(13), r.GetInt32(14)),
                      new EmbeddedJpeg(r.GetInt64(15), r.GetInt32(16), r.GetInt32(17), r.GetInt32(18)),
                      SourceOf(r.GetString(6), sources))),
            ("$session", sessionId)))
        {
            if (!photos.TryGetValue(row.Id, out var photo)) photos[row.Id] = photo = (row.Time, row.Camera, row.Orientation, []);
            decisions[row.Id] = row.Decision;
            if (row.Copy != null) photo.Copies.Add(row.Copy);
        }
        return new ReviewState(session, photos.Select(p => new ReviewPhoto(p.Key, p.Value.Time, p.Value.Camera, p.Value.Orientation, p.Value.Copies)),
            decisions: decisions, store: new LibraryReviewStore(db, sessionId), recycle: RecyclePhoto, startPhoto: LibraryReviewStore.PositionOf(db, sessionId),
            // As IsCopiedToOutputFolder, from the Copies just read rather than a query per Photo.
            copied: OutputFolder is { } output
                ? photos.Where(p => p.Value.Copies.Any(c => Folders.Contains(output, c.Path))).Select(p => p.Key)
                : [],
            // Their files went to the Recycle Bin (by Del or Clean-up) or are otherwise gone: nothing is left to keep.
            noFileLeft: photos.Where(p => p.Value.Copies.Count == 0 && decisions[p.Key] == Decision.Rejected).Select(p => p.Key));
    }

    /// <summary>
    /// What the detail pane beside the Session list shows for a Session: its counts, the subfolder it becomes, where its
    /// review stopped and which folders hold its files. Reads the library only, never the disk; writes nothing.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There is no Session with this id, or it offers no Photo for review.</exception>
    public SessionDetail DetailOf(long sessionId) =>
        SessionDetails.Of(OpenReview(sessionId), LibraryReviewStore.PositionOf(db, sessionId), OutputFolder,
            ListSources(), LastSourceCheck()?.NotConnected ?? []);

    /// <summary>
    /// Splits a Session at a Photo, as the split key of the review does: that Photo and every later one (in the review's
    /// order) become a new, unnamed Session; the earlier ones stay in the original, which keeps its name. Decisions are
    /// not touched. Neither Session is ever changed back by a later scan: new Photos of that day arrive as a Session of
    /// their own. Returns the new Session, or null on the first Photo of the Session, where the split does nothing.
    /// </summary>
    /// <exception cref="KeyNotFoundException">The Photo is not in that Session.</exception>
    public SessionSummary? SplitSession(long sessionId, long photoId) =>
        new SessionEdits(db).Split(sessionId, photoId) is { } newSession
            ? ListSessions().Single(s => s.Id == newSession)
            : null;

    /// <summary>
    /// Works out what Finish would do for a Session, as its summary shows it: which Kept Photos are copied, with their
    /// Sidecars, under which names into the Session's subfolder of the Output folder, which are there already, and the
    /// Session's counts. Writes nothing, on disk or in the library. <see cref="Finish"/> carries out this plan.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There is no Session with this id, or it offers no Photo for review.</exception>
    /// <exception cref="InvalidOperationException">No Output folder has been chosen.</exception>
    public FinishPlan PlanFinish(long sessionId)
    {
        var session = ListSessions().FirstOrDefault(s => s.Id == sessionId)
            ?? throw new KeyNotFoundException($"There is no Session {sessionId}.");
        var output = OutputFolder ?? throw new InvalidOperationException("No Output folder has been chosen.");
        return new FinishPlanner(FinishContextFor(output)).Plan(session);
    }

    /// <summary>
    /// Finish's copy, as the photographer agreed to it in the summary: carries out <paramref name="plan"/> exactly.
    /// Each Kept Photo is copied, with its Sidecars, under the name the plan gave it, and recorded as a Copy in the Output
    /// folder as soon as it is in place. Source files are only read (ADR 0003); nothing in the Output folder is
    /// overwritten. When every planned Photo is copied, the Session is recorded as finished (<see cref="FinishedAt"/>),
    /// also when the plan had nothing to copy. A copy that is cancelled or fails is not recorded as finished; what it
    /// copied stays recorded, and the next plan holds the rest.
    /// </summary>
    /// <param name="progress">Told how far the copy has got, from the copying thread.</param>
    /// <exception cref="OperationCanceledException">The copy was cancelled.</exception>
    /// <exception cref="IOException">A file could not be read or written, or one with a planned name has appeared since.</exception>
    public FinishResult Finish(FinishPlan plan, IProgress<FinishProgress>? progress = null, CancellationToken cancellationToken = default) =>
        new FinishCopier(db).Carry(plan, progress, cancellationToken);

    /// <summary>
    /// Clean-up, as the photographer agreed to it in the Finish summary: carries out the Clean-up part of
    /// <paramref name="plan"/> exactly. One of the two operations that remove files (ADR 0003); the other is
    /// <see cref="RecyclePhoto"/>, which follows the same rules for one Rejected Photo.
    /// </summary>
    /// <exception cref="InvalidOperationException">The library was opened without a Recycle Bin.</exception>
    public CleanUpResult CleanUp(FinishPlan plan, IProgress<CleanUpProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var bin = recycleBin ?? throw new InvalidOperationException("This library was opened without a Recycle Bin: Clean-up cannot remove anything.");
        var output = OutputFolder ?? throw new InvalidOperationException("No Output folder has been chosen.");
        return new CleanUpRemover(db, bin, new CleanUpProtection(FinishContextFor(output))).Carry(plan, progress, cancellationToken);
    }

    /// <summary>
    /// Recycle, as Del does in the review: marks the Photo Rejected and at once sends to the Recycle Bin, with their
    /// Sidecars, those of its Copies that Clean-up would remove from a Rejected Photo, after the same checks (ADR 0003):
    /// nothing on a memory card, in a Developed folder, in the Output folder or outside the Sources; each file still the
    /// one scanned; and if its Copies differ from each other, or one cannot be compared now (other than a Copy on a
    /// memory card out of the reader), none of them goes. What stays is left to Clean-up. The removed Copies are
    /// forgotten at once; the Photo and its decision are not.
    /// </summary>
    /// <remarks>
    /// Runs on the caller's thread, reading every Copy of the Photo byte for byte when it has more than one. Once a file
    /// has gone it no longer throws: the result lists what went, and <see cref="RecycleResult.Failure"/> what stopped it.
    /// </remarks>
    /// <exception cref="RecycleRefusedException">
    /// The Photo is Developed, or a Kept Photo already copied to the Output folder (locked). Nothing is changed.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The library was opened without a Recycle Bin, or no Output folder has been chosen. Nothing is changed.
    /// </exception>
    /// <exception cref="KeyNotFoundException">There is no Photo with this id.</exception>
    public RecycleResult RecyclePhoto(long photoId)
    {
        var bin = recycleBin ?? throw new InvalidOperationException("This library was opened without a Recycle Bin: nothing can be recycled.");
        var output = OutputFolder ?? throw new InvalidOperationException("No Output folder has been chosen.");
        var state = db.Scalar(null, "SELECT state FROM photos WHERE id = $id", ("$id", photoId))
            ?? throw new KeyNotFoundException($"There is no Photo {photoId}.");
        if (IsDeveloped(photoId)) throw new RecycleRefusedException("A Developed Photo is not reviewed, so it is never recycled.");
        if ((Decision)Convert.ToInt32(state, CultureInfo.InvariantCulture) == Decision.Kept && IsCopiedToOutputFolder(photoId))
            throw new RecycleRefusedException("A Kept Photo already copied to the Output folder is locked.");

        db.Execute(null, "UPDATE photos SET state = $state WHERE id = $id", ("$state", (int)Decision.Rejected), ("$id", photoId));
        var context = FinishContextFor(output);
        var leftAlone = new List<CopyLeftAlone>();
        var outOfReach = new List<CopyOutOfReach>();
        return new CleanUpPlanner(context).PlanPhoto(photoId, Decision.Rejected, plannedInOutput: null, leftAlone, outOfReach) is { } toRemove
            ? new CleanUpRemover(db, bin, new CleanUpProtection(context)).Recycle(toRemove, leftAlone, outOfReach)
            : RecycleResult.NothingSent(photoId, leftAlone, outOfReach);
    }

    FinishContext FinishContextFor(string outputFolder) => new(db, Drives, developed, outputFolder);

    /// <summary>
    /// True when the Photo has a Copy in the Output folder that the library knows of, such as one Finish copied there.
    /// Worked out from the Copies, not stored.
    /// </summary>
    public bool IsCopiedToOutputFolder(long photoId) =>
        OutputFolder is { } output
        && db.Query(null, "SELECT path FROM copies WHERE photo_id = $photo", r => r.GetString(0), ("$photo", photoId))
            .Any(path => Folders.Contains(output, path));

    /// <summary>When a Finish of the Session last copied everything it planned (UTC), or null if none ever did.</summary>
    public DateTime? FinishedAt(long sessionId) =>
        db.Scalar(null, "SELECT finished_at FROM sessions WHERE id = $id", ("$id", sessionId)) is string at
            ? DateTime.Parse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            : null;

    /// <summary>
    /// How far along each listed Session is (<see cref="SessionState"/>), by Session id, as the Session list shows it.
    /// Only the Photos offered for review count, as in <see cref="ListSessions"/>. Whether Clean-up still has files to
    /// remove is asked of the same rule its plan uses (<see cref="CleanUpPlan.HasFilesToRemove"/>): a Copy of a judged
    /// Photo that Clean-up does not leave alone (memory card, Developed folder, Output folder, outside the Sources) is a
    /// file to remove, whether it can be found now or not.
    /// </summary>
    /// <remarks>
    /// Reads the library only, never the disk, so the list can ask it on every refresh: "copied" is a Copy in the Output
    /// folder that the library knows of (<see cref="IsCopiedToOutputFolder"/>, as the copied lock), where the Finish plan
    /// also looks whether that file is still there.
    /// </remarks>
    public IReadOnlyDictionary<long, SessionState> SessionStates()
    {
        var output = OutputFolder;
        var sessions = db.Query(null, $"""
            SELECT s.id, s.finished_at IS NOT NULL,
                   SUM(p.state = {(int)Decision.Kept}), SUM(p.state = {(int)Decision.Rejected}), SUM(p.state = {(int)Decision.Undecided})
            FROM sessions s JOIN photos p ON p.session_id = s.id
            WHERE {DevelopedFolders.NotDeveloped("p.id")}
            GROUP BY s.id
            """,
            r => (Id: r.GetInt64(0), Finished: r.GetInt64(1) != 0, Counts: new DecisionCounts(r.GetInt32(2), r.GetInt32(3), r.GetInt32(4))));

        // The Copies are read only when some Session may be finished (which needs an Output folder), and all in one
        // statement: every pass over the Developed Photos reads every Copy.
        var judged = output != null && sessions.Any(s => s.Finished && s.Counts.Undecided == 0)
            ? JudgedCopiesOfFinishedSessions()
            : Enumerable.Empty<(long PhotoId, Decision Decision, string? Path)>().ToLookup(_ => 0L);
        var cleanUp = output != null ? new CleanUpPlanner(FinishContextFor(output)) : null;
        return sessions.ToDictionary(s => s.Id, s => SessionStateRule.Of(s.Counts, s.Finished && output != null,
            everyKeptPhotoCopied: () => judged[s.Id].Where(c => c.Decision == Decision.Kept).GroupBy(c => c.PhotoId)
                .All(photo => photo.Any(c => c.Path != null && Folders.Contains(output!, c.Path))),
            hasFilesToRemove: () => cleanUp!.HasFilesToRemove(judged[s.Id].Where(c => c.Path != null).Select(c => c.Path!))));
    }

    /// <summary>
    /// For each finished Session, its Kept and Rejected Photos offered for review, each with every Copy it has (a null
    /// path for one with none).
    /// </summary>
    ILookup<long, (long PhotoId, Decision Decision, string? Path)> JudgedCopiesOfFinishedSessions() => db.Query(null, $"""
        SELECT p.session_id, p.id, p.state, c.path
        FROM sessions s JOIN photos p ON p.session_id = s.id LEFT JOIN copies c ON c.photo_id = p.id
        WHERE s.finished_at IS NOT NULL AND p.state IN ({(int)Decision.Kept}, {(int)Decision.Rejected})
          AND {DevelopedFolders.NotDeveloped("p.id")}
        """,
        r => (Session: r.GetInt64(0), Copy: (PhotoId: r.GetInt64(1), Decision: (Decision)r.GetInt32(2), Path: r.IsDBNull(3) ? null : r.GetString(3))))
        .ToLookup(c => c.Session, c => c.Copy);

    /// <summary>
    /// Names a Session, as F2 in the Session list or in the Finish summary does. Spaces around the name are dropped; a name that cannot be part
    /// of a Windows folder name is refused (see <see cref="SessionName.Problem"/>), because it becomes the end of the
    /// Session's output subfolder. A renamed Session is never changed by a later scan: new Photos of its days arrive as
    /// a Session of their own.
    /// </summary>
    /// <exception cref="ArgumentException">The name is refused; the message says why, in words for the photographer.</exception>
    /// <exception cref="KeyNotFoundException">There is no Session with this id, or it offers no Photo for review.</exception>
    public SessionSummary RenameSession(long sessionId, string name)
    {
        new SessionEdits(db).Rename(sessionId, name);
        return ListSessions().FirstOrDefault(s => s.Id == sessionId)
            ?? throw new KeyNotFoundException($"There is no Session {sessionId}.");
    }

    /// <summary>
    /// Merges a Session with the one below it in <see cref="ListSessions"/> (the next older one), as M in the Session list
    /// does, so a trip of several days becomes one Session. The merged Session holds the Photos of both, keeps the id,
    /// the name and the review position of <paramref name="sessionId"/> (taking the other's name or position where it has
    /// none), and starts on the earlier date. Decisions are not touched; the merged Session is no longer finished
    /// (<see cref="FinishedAt"/> is null), as Finish has not yet run on both together. Neither day is ever changed back by a later
    /// scan: new Photos of those days arrive as Sessions of their own. Returns the merged Session, or null when
    /// <paramref name="sessionId"/> is the last in the list and there is nothing below it.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There is no Session with this id in the list.</exception>
    public SessionSummary? MergeWithSessionBelow(long sessionId)
    {
        var sessions = ListSessions().ToList();
        var at = sessions.FindIndex(s => s.Id == sessionId);
        if (at < 0) throw new KeyNotFoundException($"There is no Session {sessionId}.");
        if (at == sessions.Count - 1) return null;
        new SessionEdits(db).Merge(sessionId, sessions[at + 1].Id);
        return ListSessions().Single(s => s.Id == sessionId);
    }

    /// <summary>
    /// For every listed Session, the few Photos its row shows as thumbnails: up to <paramref name="perSession"/>, spread
    /// evenly from its first to its last Photo in capture order. Rejected Photos are passed over unless every Photo is
    /// Rejected; Developed ones are never shown. Each carries all its Copies, so the screen can read the thumbnail from
    /// another Copy when one cannot be read. A snapshot: the images can be read from any thread.
    /// </summary>
    public IReadOnlyDictionary<long, IReadOnlyList<ReviewPhoto>> ListThumbnails(int perSession)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(perSession);
        var chosen = db.Query(null, $"""
                SELECT p.session_id, p.id, p.state FROM photos p
                WHERE p.session_id IS NOT NULL AND {DevelopedFolders.NotDeveloped("p.id")}
                ORDER BY p.session_id, p.capture_time, p.id
                """,
                r => (Session: r.GetInt64(0), Id: r.GetInt64(1), Rejected: (Decision)r.GetInt32(2) == Decision.Rejected))
            .GroupBy(p => p.Session)
            .ToDictionary(g => g.Key, g =>
            {
                var shown = g.Where(p => !p.Rejected).Select(p => p.Id).ToList();
                return SessionThumbnails.Spread(shown.Count > 0 ? shown : g.Select(p => p.Id).ToList(), perSession);
            });
        var photos = ReviewPhotos(chosen.Values.SelectMany(ids => ids));
        return chosen.ToDictionary(c => c.Key, c => (IReadOnlyList<ReviewPhoto>)c.Value.Select(id => photos[id]).ToList());
    }

    /// <summary>The Photos with these ids, each with all its Copies.</summary>
    Dictionary<long, ReviewPhoto> ReviewPhotos(IEnumerable<long> ids)
    {
        var sources = ListSources().Select(s => s.Path).ToList();
        var photos = new Dictionary<long, (DateTime Time, Camera Camera, int Orientation, List<PhotoCopy> Copies)>();
        foreach (var batch in ids.Chunk(500))
        {
            foreach (var row in db.Query(null, $"""
                SELECT p.id, p.capture_time, p.camera_model, p.camera_serial, p.orientation,
                       c.path, c.thumb_offset, c.thumb_length, c.thumb_width, c.thumb_height,
                       c.preview_offset, c.preview_length, c.preview_width, c.preview_height,
                       c.full_offset, c.full_length, c.full_width, c.full_height
                FROM photos p LEFT JOIN copies c ON c.photo_id = p.id
                WHERE p.id IN ({string.Join(",", batch)})
                ORDER BY p.id, c.id
                """,
                r => (Id: r.GetInt64(0), Time: Db.CaptureTimeFromDb(r.GetString(1)),
                      Camera: new Camera(r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)), Orientation: r.GetInt32(4),
                      Copy: r.IsDBNull(5) ? null : new PhotoCopy(r.GetString(5),
                          new EmbeddedJpeg(r.GetInt64(6), r.GetInt32(7), r.GetInt32(8), r.GetInt32(9)),
                          new EmbeddedJpeg(r.GetInt64(10), r.GetInt32(11), r.GetInt32(12), r.GetInt32(13)),
                          new EmbeddedJpeg(r.GetInt64(14), r.GetInt32(15), r.GetInt32(16), r.GetInt32(17)),
                          SourceOf(r.GetString(5), sources)))))
            {
                if (!photos.TryGetValue(row.Id, out var photo)) photos[row.Id] = photo = (row.Time, row.Camera, row.Orientation, []);
                if (row.Copy != null) photo.Copies.Add(row.Copy);
            }
        }
        return photos.ToDictionary(p => p.Key, p => new ReviewPhoto(p.Key, p.Value.Time, p.Value.Camera, p.Value.Orientation, p.Value.Copies));
    }

    /// <summary>The innermost Source folder holding <paramref name="path"/>, or null.</summary>
    static string? SourceOf(string path, List<string> sources) =>
        sources
            .Where(s => Folders.Contains(s, path))
            .MaxBy(s => s.Length);

    /// <summary>The device name of the monitor the window was last on, or null before the window was first placed.</summary>
    public string? LastMonitor
    {
        get => db.Scalar(null, "SELECT monitor FROM window_placement WHERE id = 1") as string;
        set
        {
            if (value == null) db.Execute(null, "DELETE FROM window_placement");
            else db.Execute(null, "INSERT INTO window_placement (id, monitor) VALUES (1, $m) ON CONFLICT(id) DO UPDATE SET monitor = excluded.monitor", ("$m", value));
        }
    }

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
