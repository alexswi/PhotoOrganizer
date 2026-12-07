using Microsoft.Data.Sqlite;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Core.Storage;

namespace PhotoOrganizer.Core.Finish;

/// <summary>
/// Carries out the Clean-up part of a <see cref="FinishPlan"/> exactly as planned. The only place in the app that
/// removes files (ADR 0001): each goes to the Recycle Bin, with its Sidecars, and the library forgets it as a Copy at
/// once, so an interrupted Clean-up leaves the library true to the disk.
/// </summary>
/// <remarks>
/// Nothing is removed on a fingerprint match alone (ADR 0002). Just before removing them, every file of a Photo is
/// compared byte for byte:
/// <list type="bullet">
/// <item>a Kept Photo's Source file with its Copy in the Output folder, and its Sidecars with those that travelled
/// with that Copy; a file that does not match stays;</item>
/// <item>a Rejected Photo's files with each other and with every other Copy of it the library knows and can read now
/// (left alone or out of reach); if any differ, none of them is removed, since it is no longer clear which file the
/// photographer judged. One that Clean-up would remove but cannot read now (a disk not connected) also holds back
/// all; one it never removes (a card out of the reader) does not. A Rejected Photo with a single Copy that can be
/// read has nothing to compare it with.</item>
/// </list>
/// Each file must also still have the size and content fingerprint the library knows its Photo by (it was not replaced
/// since the scan). Protection is checked again here, whatever the plan says.
/// </remarks>
sealed class CleanUpRemover(SqliteConnection db, IRecycleBin recycleBin, CleanUpProtection protection)
{
    const int BufferSize = 1 << 20;

    public CleanUpResult Carry(FinishPlan plan, IProgress<CleanUpProgress>? progress, CancellationToken cancellationToken)
    {
        if (plan.CleanUp.WaitsForCopy)
            throw new InvalidOperationException("Clean-up waits until Finish has copied every Kept Photo of the Session.");
        var notRemoved = new List<CopyNotRemoved>();
        int filesTotal = plan.CleanUp.Files.Count, filesDone = 0, removed = 0, sidecarsRemoved = 0;
        long bytesFreed = 0;
        foreach (var photo in plan.CleanUp.Photos)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new CleanUpProgress(filesDone, filesTotal, Path.GetFileName(photo.Files[0].Path)));
            var staying = Compare(photo, cancellationToken);
            foreach (var file in photo.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new CleanUpProgress(filesDone, filesTotal, Path.GetFileName(file.Path)));
                filesDone++;
                if (staying.WhyStays(file.Path) is { } reason)
                {
                    notRemoved.Add(new CopyNotRemoved(photo.PhotoId, file.Path, reason));
                    continue;
                }
                long bytes = new FileInfo(file.Path).Length;
                try
                {
                    recycleBin.Send(file.Path);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    notRemoved.Add(new CopyNotRemoved(photo.PhotoId, file.Path, $"It could not be sent to the Recycle Bin: {e.Message}"));
                    continue;
                }
                db.Execute(null, "DELETE FROM copies WHERE path = $path", ("$path", file.Path));
                removed++;
                bytesFreed += bytes;
                // Then its Sidecars: a Sidecar that cannot go stays beside nothing, which loses nothing.
                foreach (var sidecar in file.Sidecars.Where(File.Exists))
                {
                    long sidecarBytes = new FileInfo(sidecar).Length;
                    try
                    {
                        recycleBin.Send(sidecar);
                        sidecarsRemoved++;
                        bytesFreed += sidecarBytes;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        notRemoved.Add(new CopyNotRemoved(photo.PhotoId, sidecar, $"This Sidecar could not be sent to the Recycle Bin: {e.Message}"));
                    }
                }
            }
        }
        progress?.Report(new CleanUpProgress(filesDone, filesTotal, ""));
        return new CleanUpResult(removed, sidecarsRemoved, bytesFreed, notRemoved);
    }

    /// <summary>The files of a Photo that Clean-up leaves where they are, each with why; the others may be removed.</summary>
    sealed class FilesStaying
    {
        readonly Dictionary<string, string> reasons = new(StringComparer.OrdinalIgnoreCase);

        public void Add(string path, string reason) => reasons[path] = reason;

        /// <summary>Why the file stays, or null when it may be removed.</summary>
        public string? WhyStays(string path) => reasons.GetValueOrDefault(path);
    }

    /// <summary>Which files of the Photo stay, and why.</summary>
    FilesStaying Compare(PhotoToCleanUp photo, CancellationToken cancellationToken)
    {
        var staying = new FilesStaying();
        var (size, fingerprint) = db.Query(null, "SELECT file_size, fingerprint FROM photos WHERE id = $id",
            r => (r.GetInt64(0), r.GetString(1)), ("$id", photo.PhotoId)).Single();
        var present = new List<FileToRemove>();
        foreach (var file in photo.Files)
        {
            var reason =
                protection.WhyLeftAlone(file.Path) is { } kept ? $"Clean-up never removes a file here ({kept})."
                : !File.Exists(file.Path) ? "It is no longer there."
                : !StillThePhoto(file.Path, size, fingerprint) ? "It has changed since it was scanned."
                : null;
            if (reason != null) staying.Add(file.Path, reason);
            else present.Add(file);
        }
        var witnesses = photo.CompareWith.Where(File.Exists).ToList();

        if (photo.Decision == Decision.Kept)
        {
            if (witnesses.Count == 0)
            {
                foreach (var file in present) staying.Add(file.Path, "Its copy in the output folder is not there.");
                return staying;
            }
            var inOutput = witnesses[0];
            foreach (var file in present)
            {
                if (!SameBytes(file.Path, inOutput, cancellationToken))
                    staying.Add(file.Path, $"It differs from its copy in the output folder, {inOutput}.");
                else if (file.Sidecars.FirstOrDefault(s => !SidecarTravelled(s, file.Path, inOutput, cancellationToken)) is { } sidecar)
                    staying.Add(file.Path, $"Its Sidecar {Path.GetFileName(sidecar)} differs from the one in the output folder, or is not there.");
            }
            return staying;
        }

        // The other known Copies that can be read are compared too. One that cannot be read now holds back all if
        // Clean-up would remove it once it is back (a disk not connected); one it never removes (a card out of the
        // reader) does not, so the card workflow is not stuck until the card is put back.
        if (photo.CompareWith.FirstOrDefault(c => !File.Exists(c) && protection.WhyLeftAlone(c) == null) is { } unreadable)
        {
            foreach (var file in present) staying.Add(file.Path, $"Another copy of this photo, {unreadable}, cannot be compared now.");
            return staying;
        }
        var reference = witnesses.Concat(present.Select(f => f.Path)).FirstOrDefault();
        if (reference != null && witnesses.Concat(present.Select(f => f.Path)).Any(other => !SameBytes(reference, other, cancellationToken)))
            foreach (var file in present) staying.Add(file.Path, "The copies of this photo differ from each other.");
        return staying;
    }

    /// <summary>True when the Sidecar of the Source file has a byte-identical counterpart beside its Copy in the Output folder.</summary>
    static bool SidecarTravelled(string sidecar, string source, string inOutput, CancellationToken cancellationToken)
    {
        var stem = Path.GetFileNameWithoutExtension(source);
        var counterpart = Path.Combine(Path.GetDirectoryName(inOutput)!,
            Path.GetFileNameWithoutExtension(inOutput) + Path.GetFileName(sidecar)[stem.Length..]);
        return File.Exists(counterpart) && SameBytes(sidecar, counterpart, cancellationToken);
    }

    static bool StillThePhoto(string path, long size, string fingerprint)
    {
        try
        {
            var now = Identity.ContentFingerprint.Of(path);
            return now.Size == size && now.Hash == fingerprint;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Compares two files byte for byte, a chunk at a time. A file that cannot be read does not match.</summary>
    static bool SameBytes(string a, string b, CancellationToken cancellationToken)
    {
        if (string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            using var fa = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan);
            using var fb = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan);
            if (fa.Length != fb.Length) return false;
            var ba = new byte[BufferSize];
            var bb = new byte[BufferSize];
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int ra = fa.ReadAtLeast(ba, BufferSize, throwOnEndOfStream: false);
                int rb = fb.ReadAtLeast(bb, BufferSize, throwOnEndOfStream: false);
                if (ra != rb || !ba.AsSpan(0, ra).SequenceEqual(bb.AsSpan(0, rb))) return false;
                if (ra < BufferSize) return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
