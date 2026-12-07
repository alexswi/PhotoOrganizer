using Microsoft.Data.Sqlite;
using PhotoOrganizer.Core.Developed;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Core.Scanning;
using PhotoOrganizer.Core.Storage;

namespace PhotoOrganizer.Core.Finish;

/// <summary>
/// Works out a <see cref="FinishPlan"/>: reads the library and the output subfolder, writes nothing.
/// </summary>
sealed class FinishPlanner(SqliteConnection db, IDrives drives, DevelopedFolders developed, string outputFolder)
{
    /// <summary>The kinds of Sidecar: DxO's <c>.dop</c> and the <c>.xmp</c> of Lightroom and others.</summary>
    static readonly string[] SidecarExtensions = [".dop", ".xmp"];

    public FinishPlan Plan(SessionSummary session)
    {
        var subfolder = Path.Combine(outputFolder, OutputSubfolder.NameOf(session));
        var photos = OfferedPhotos(session.Id);
        var counts = new DecisionCounts(
            photos.Count(p => p.Decision == Decision.Kept),
            photos.Count(p => p.Decision == Decision.Rejected),
            photos.Count(p => p.Decision == Decision.Undecided));

        var names = new TakenNames(subfolder);
        var toCopy = new List<PhotoToCopy>();
        var found = new List<FoundCopy>();
        var cannotCopy = new List<KeptPhotoNotCopyable>();
        int alreadyCopied = 0;
        foreach (var photo in photos.Where(p => p.Decision == Decision.Kept))
        {
            var copies = CopiesOf(photo.Id);
            if (copies.Any(c => Folders.Contains(outputFolder, c.Path) && File.Exists(c.Path)))
            {
                alreadyCopied++;
                continue;
            }
            var sources = copies.Where(c => !Folders.Contains(outputFolder, c.Path) && File.Exists(c.Path))
                .Select(c => (c.Path, Sidecars: SidecarsOf(c.Path)))
                .ToList();
            if (sources.Count == 0)
            {
                cannotCopy.Add(new KeptPhotoNotCopyable(photo.Id, copies.Count > 0 ? Path.GetFileName(copies[0].Path) : null,
                    copies.Count == 0 ? "No copy of it is left." : $"{copies[0].Path} cannot be found (a card not in the reader?)."));
                continue;
            }
            // Edits made in a development program travel with their Copy: one that has Sidecars is preferred.
            var (from, sidecars) = sources.FirstOrDefault(s => s.Sidecars.Count > 0, sources[0]);
            switch (names.Place(photo, from, sidecars))
            {
                case Placement.AlreadyThere(var path):
                    found.Add(new FoundCopy(photo.Id, path));
                    alreadyCopied++;
                    break;
                case Placement.Copy(var planned):
                    toCopy.Add(planned);
                    break;
            }
        }
        var copy = new CopyPlan(subfolder, toCopy, alreadyCopied, found, cannotCopy, drives.FreeBytesAt(outputFolder));
        return new FinishPlan(session, counts, copy, new CleanUpPlanner(db, drives, developed, outputFolder).Plan(session, photos, copy));
    }

    internal sealed record OfferedPhoto(long Id, Decision Decision, long Size, string Fingerprint);

    /// <summary>The Session's Photos offered for review (not the Developed ones), in the review's order.</summary>
    List<OfferedPhoto> OfferedPhotos(long sessionId) => db.Query(null, $"""
        SELECT id, state, file_size, fingerprint FROM photos
        WHERE session_id = $session AND id NOT IN (SELECT photo_id FROM {DevelopedFolders.PhotosView})
        ORDER BY capture_time, id
        """,
        r => new OfferedPhoto(r.GetInt64(0), (Decision)r.GetInt32(1), r.GetInt64(2), r.GetString(3)), ("$session", sessionId));

    sealed record KnownCopy(string Path);

    List<KnownCopy> CopiesOf(long photoId) =>
        db.Query(null, "SELECT path FROM copies WHERE photo_id = $photo ORDER BY id", r => new KnownCopy(r.GetString(0)), ("$photo", photoId));

    /// <summary>
    /// The Sidecars of the Copy at <paramref name="path"/>: a <c>.dop</c> or <c>.xmp</c> file in the same folder named
    /// after it, either by its base name (<c>065A0041.xmp</c>) or by its whole name (<c>065A0041.CR3.dop</c>, as DxO
    /// writes them).
    /// </summary>
    internal static List<string> SidecarsOf(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        var stems = new[] { Path.GetFileNameWithoutExtension(path), Path.GetFileName(path) };
        // Listed with the exact name as the pattern, so each comes back with its name as it is on disk.
        return stems.SelectMany(stem => SidecarExtensions.SelectMany(ext => Directory.EnumerateFiles(folder, stem + ext)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    internal abstract record Placement
    {
        public sealed record Copy(PhotoToCopy Planned) : Placement;
        public sealed record AlreadyThere(string Path) : Placement;
    }

    /// <summary>
    /// The names in the output subfolder: those of the files on disk and those given out by this plan so far, compared
    /// ignoring case as Windows does.
    /// </summary>
    sealed class TakenNames(string subfolder)
    {
        readonly HashSet<string> planned = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The names the Photo and its Sidecars arrive under: its camera name, or the first numeric suffix (<c>-2</c>,
        /// <c>-3</c> …) under which neither the Photo nor any of its Sidecars meets a file that is already there or
        /// already planned. A file already there under that name that holds this same Photo (same size and content
        /// fingerprint, ADR 0002) is not a different Photo: it was copied before and only needs recording.
        /// </summary>
        public Placement Place(OfferedPhoto photo, string from, IReadOnlyList<string> sidecars)
        {
            var name = Path.GetFileName(from);
            var stem = Path.GetFileNameWithoutExtension(from);
            var extension = Path.GetExtension(from);
            for (int n = 1; ; n++)
            {
                var newStem = n == 1 ? stem : $"{stem}-{n}";
                var to = Path.Combine(subfolder, newStem + extension);
                var sidecarCopies = sidecars
                    .Select(s => (From: s, To: Path.Combine(subfolder, newStem + Path.GetFileName(s)[stem.Length..])))
                    .ToList();
                if (planned.Contains(to)) continue;
                if (File.Exists(to))
                {
                    if (HoldsPhoto(to, photo)) return new Placement.AlreadyThere(new FileInfo(to).FullName);
                    continue;
                }
                if (sidecarCopies.Any(s => planned.Contains(s.To) || (File.Exists(s.To) && !SameBytes(s.From, s.To)))) continue;

                planned.Add(to);
                // A Sidecar already there with the same bytes (copied just before an interruption) is not copied again.
                var sidecarsToCopy = sidecarCopies.Where(s => !File.Exists(s.To)).ToList();
                foreach (var s in sidecarCopies) planned.Add(s.To);
                return new Placement.Copy(new PhotoToCopy(photo.Id,
                    new FileCopy(from, to, new FileInfo(from).Length),
                    sidecarsToCopy.Select(s => new FileCopy(s.From, s.To, new FileInfo(s.From).Length)).ToList()));
            }
        }

        static bool HoldsPhoto(string path, OfferedPhoto photo)
        {
            try
            {
                var fingerprint = Identity.ContentFingerprint.Of(path);
                return fingerprint.Size == photo.Size && fingerprint.Hash == photo.Fingerprint;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        static bool SameBytes(string a, string b)
        {
            try
            {
                var infoA = new FileInfo(a);
                var infoB = new FileInfo(b);
                return infoA.Length == infoB.Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
