using System.Globalization;
using Microsoft.Data.Sqlite;
using PhotoOrganizer.Core.Cr3;
using PhotoOrganizer.Core.Scanning;
using PhotoOrganizer.Core.Storage;

namespace PhotoOrganizer.Core.Finish;

/// <summary>
/// Carries out the copy part of a <see cref="FinishPlan"/> exactly as planned: no name is worked out again here.
/// Files are only read in the Sources (ADR 0001) and nothing in the Output folder is overwritten.
/// </summary>
/// <remarks>
/// Each file is written under a temporary name in the subfolder (<see cref="PartialSuffix"/>, which no scan takes for a
/// CR3 file) and only then given its final name, without overwriting: an interrupted copy never leaves half a file
/// under a camera name. Each Photo is recorded as a Copy as soon as it is in place, so an interrupted Finish keeps
/// what it did; the Session is recorded as finished only when every planned Photo is copied.
/// </remarks>
sealed class FinishCopier(SqliteConnection db)
{
    /// <summary>Added to a file's name while it is being copied. A leftover from an interrupted copy is replaced next time.</summary>
    public const string PartialSuffix = ".photoorganizer-partial";

    const int BufferSize = 1 << 20;

    public FinishResult Carry(FinishPlan plan, IProgress<FinishProgress>? progress, CancellationToken cancellationToken)
    {
        var copy = plan.Copy;
        cancellationToken.ThrowIfCancellationRequested();
        if (!copy.IsEmpty) Directory.CreateDirectory(copy.Subfolder);

        foreach (var found in copy.FoundInSubfolder)
            Record(found.PhotoId, found.Path);

        long bytesTotal = copy.Bytes, bytesDone = 0;
        int photosDone = 0, sidecarsCopied = 0;
        foreach (var photo in copy.Photos)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Sidecars first: once the Photo is in place, the next Finish takes it as copied.
            foreach (var file in photo.Sidecars.Append(photo.File))
            {
                progress?.Report(new FinishProgress(photosDone, copy.Photos.Count, bytesDone, bytesTotal, Path.GetFileName(file.To)));
                CopyFile(file, done => progress?.Report(new FinishProgress(photosDone, copy.Photos.Count, bytesDone + done, bytesTotal, Path.GetFileName(file.To))),
                    cancellationToken);
                bytesDone += file.Bytes;
            }
            Record(photo.PhotoId, photo.File.To);
            sidecarsCopied += photo.Sidecars.Count;
            photosDone++;
        }
        progress?.Report(new FinishProgress(photosDone, copy.Photos.Count, bytesDone, bytesTotal, ""));

        db.Execute(null, "UPDATE sessions SET finished_at = $at WHERE id = $id",
            ("$at", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)), ("$id", plan.Session.Id));
        return new FinishResult(photosDone, sidecarsCopied, bytesDone, copy.FoundInSubfolder.Count);
    }

    /// <summary>Copies one file to a temporary name beside its destination, then gives it its name. Never overwrites.</summary>
    static void CopyFile(FileCopy file, Action<long> copied, CancellationToken cancellationToken)
    {
        var partial = file.To + PartialSuffix;
        try
        {
            var modified = File.GetLastWriteTimeUtc(file.From);
            using (var from = new FileStream(file.From, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan))
            using (var to = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize))
            {
                var buffer = new byte[BufferSize];
                long done = 0;
                int read;
                while ((read = from.Read(buffer)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    to.Write(buffer, 0, read);
                    done += read;
                    copied(done);
                }
                to.Flush(flushToDisk: true);
            }
            File.SetLastWriteTimeUtc(partial, modified);
            // Throws if a file of that name has appeared since the plan was made: it is left as it is.
            File.Move(partial, file.To, overwrite: false);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
    }

    /// <summary>Deletes the temporary file this copy wrote, never anything else.</summary>
    static void TryDelete(string partial)
    {
        try { File.Delete(partial); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Records the file at <paramref name="path"/> in the Output folder as a Copy of the Photo.</summary>
    void Record(long photoId, string path)
    {
        var file = new FileInfo(path);
        var cr3 = Cr3Reader.Read(path);
        using var tx = db.BeginTransaction();
        Scanner.RecordCopy(db, tx, path, file.Length, file.LastWriteTimeUtc.ToString("O"), photoId, cr3);
        tx.Commit();
    }
}
