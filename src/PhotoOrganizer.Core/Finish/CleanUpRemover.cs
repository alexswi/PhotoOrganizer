using Microsoft.Data.Sqlite;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Core.Storage;

namespace PhotoOrganizer.Core.Finish;

/// <summary>
/// Carries out the Clean-up part of a <see cref="FinishPlan"/> exactly as planned, and Recycle of one Rejected Photo
/// by the same rules. The only place in the app that removes files (ADR 0003): each goes to the Recycle Bin, with its
/// Sidecars, and the library forgets it as a Copy at once, so an interrupted Clean-up leaves the library true to the disk.
/// </summary>
/// <remarks>
/// Nothing is removed on a fingerprint match alone (ADR 0002). Just before removing them, every file of a Photo is
/// compared byte for byte:
/// <list type="bullet">
/// <item>a Kept Photo's Source file with its Copy in the Output folder, and its Sidecars with those that travelled
/// with that Copy; a file that does not match stays;</item>
/// <item>a Rejected Photo's files with each other and with every other Copy of it the library knows and can read now
/// (left alone or out of reach); if any differ, none of them is removed, since it is no longer clear which file the
/// photographer judged. One that cannot be read now (a disk not connected) also holds back all, unless it is on a
/// memory card (a card out of the reader). A Rejected Photo with a single Copy that can be read has nothing to compare
/// it with.</item>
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
        var tally = new Tally(plan.CleanUp.Files.Count);
        foreach (var photo in plan.CleanUp.Photos) Remove(photo, tally, progress, cancellationToken);
        progress?.Report(new CleanUpProgress(tally.FilesDone, tally.FilesTotal, ""));
        return tally.Result;
    }

    /// <summary>
    /// Recycle (Del in the review): removes one Rejected Photo's files exactly as Clean-up would, without waiting for
    /// Finish, which a Rejected Photo does not need. <paramref name="leftAlone"/> and <paramref name="outOfReach"/> are
    /// the planner's, carried into the result.
    /// </summary>
    /// <remarks>
    /// Once a file has gone it does not throw: whatever stops it then, the result still lists every file that went, with
    /// <see cref="RecycleResult.Failure"/> saying what stopped it, so the review never takes a Photo whose file is in the
    /// Recycle Bin for one it can still undo. An exception before any file went comes out as it is: nothing went.
    /// </remarks>
    public RecycleResult Recycle(PhotoToCleanUp photo, IReadOnlyList<CopyLeftAlone> leftAlone, IReadOnlyList<CopyOutOfReach> outOfReach)
    {
        if (photo.Decision != Decision.Rejected) throw new InvalidOperationException("Only a Rejected Photo is recycled.");
        var tally = new Tally(photo.Files.Count);
        string? failure = null;
        try
        {
            Remove(photo, tally, progress: null, CancellationToken.None);
        }
        catch (Exception e) when (tally.Removed.Count > 0)
        {
            failure = e.Message;
        }
        return new RecycleResult(photo.PhotoId, tally.Removed, tally.SidecarsRemoved, tally.BytesFreed, leftAlone, outOfReach,
            tally.NotRemoved, failure);
    }

    /// <summary>What a run has done so far.</summary>
    sealed class Tally(int filesTotal)
    {
        public int FilesTotal { get; } = filesTotal;
        public int FilesDone, SidecarsRemoved;
        public long BytesFreed;
        public List<string> Removed { get; } = [];
        public List<CopyNotRemoved> NotRemoved { get; } = [];
        public CleanUpResult Result => new(Removed.Count, SidecarsRemoved, BytesFreed, NotRemoved);
    }

    /// <summary>Compares the files of one Photo, then sends to the Recycle Bin those that may go, each with its Sidecars.</summary>
    void Remove(PhotoToCleanUp photo, Tally tally, IProgress<CleanUpProgress>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new CleanUpProgress(tally.FilesDone, tally.FilesTotal, Path.GetFileName(photo.Files[0].Path)));
        var staying = Compare(photo, cancellationToken);
        foreach (var file in photo.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new CleanUpProgress(tally.FilesDone, tally.FilesTotal, Path.GetFileName(file.Path)));
            tally.FilesDone++;
            if (staying.WhyStays(file.Path) is { } reason)
            {
                tally.NotRemoved.Add(new CopyNotRemoved(photo.PhotoId, file.Path, reason));
                continue;
            }
            long bytes;
            try
            {
                bytes = new FileInfo(file.Path).Length;   // in here: the file may have gone since it was compared
                recycleBin.Send(file.Path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                tally.NotRemoved.Add(new CopyNotRemoved(photo.PhotoId, file.Path, $"It could not be sent to the Recycle Bin: {e.Message}"));
                continue;
            }
            // Counted as soon as it is in the Recycle Bin, before anything else can fail, so the tally never misses it.
            tally.Removed.Add(file.Path);
            tally.BytesFreed += bytes;
            db.Execute(null, "DELETE FROM copies WHERE path = $path", ("$path", file.Path));
            // Then its Sidecars: a Sidecar that cannot go stays beside nothing, which loses nothing.
            foreach (var sidecar in file.Sidecars.Where(File.Exists))
            {
                try
                {
                    long sidecarBytes = new FileInfo(sidecar).Length;
                    recycleBin.Send(sidecar);
                    tally.SidecarsRemoved++;
                    tally.BytesFreed += sidecarBytes;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    tally.NotRemoved.Add(new CopyNotRemoved(photo.PhotoId, sidecar, $"This Sidecar could not be sent to the Recycle Bin: {e.Message}"));
                }
            }
        }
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
                protection.WhyLeftAlone(file.Path) is { } kept ? $"Clean-up and Recycle never remove a file here ({kept})."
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

        // The other known Copies that can be read are compared too. One that cannot be read now holds back all, except
        // on a memory card (a card out of the reader): Clean-up never touches it, and the card workflow must not be
        // stuck until the card is put back.
        if (photo.CompareWith.FirstOrDefault(c => !File.Exists(c) && protection.WhyLeftAlone(c) != LeftAloneReason.MemoryCard) is { } unreadable)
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
