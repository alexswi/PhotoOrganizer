using PhotoOrganizer.Core.Finish;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Core.Scanning;

namespace PhotoOrganizer.Core.Sessions;

/// <summary>
/// What the detail pane beside the Session list shows for one Session, so the photographer can decide what to do with
/// it before opening it. The Photos are those the review offers (not the Developed ones).
/// </summary>
/// <param name="Session">The Session as its row in the list shows it: dates, name, Photo count and decision counts.</param>
/// <param name="Becomes">The full path of the Output folder's subfolder it becomes, or null while no Output folder is chosen.</param>
/// <param name="SequenceCount">How many Sequences its Photos make.</param>
/// <param name="Stopped">Where the review of the Session stopped.</param>
/// <param name="Folders">"Where its files are": every folder holding a Copy of its Photos, most Photos first (then by path).</param>
/// <param name="PhotosWithNoCopy">How many of its Photos have no Copy left anywhere.</param>
public sealed record SessionDetail(
    SessionSummary Session, string? Becomes, int SequenceCount, WhereStopped Stopped, IReadOnlyList<FilesFolder> Folders, int PhotosWithNoCopy);

/// <summary>
/// "Where you stopped": the Sequence holding the Photo the review is on when the Session is opened, with the Sequences
/// just before and after it. For a Session never opened, its first three Sequences, none of them holding the stop.
/// </summary>
/// <param name="PhotoId">The Photo the review stopped on, or null if the Session was never opened.</param>
/// <param name="Sequences">In capture order.</param>
public sealed record WhereStopped(long? PhotoId, IReadOnlyList<DetailSequence> Sequences);

/// <summary>A Sequence as the pane shows it.</summary>
/// <param name="Number">1 for the first Sequence of the Session, as the review counts them.</param>
/// <param name="Photos">Its Photos in capture order, each with all its Copies so its thumbnail can be read.</param>
/// <param name="HoldsStop">True for the Sequence holding the Photo the review stopped on.</param>
public sealed record DetailSequence(int Number, IReadOnlyList<DetailPhoto> Photos, bool HoldsStop);

/// <summary>A Photo of a <see cref="DetailSequence"/> with its decision.</summary>
/// <param name="IsCopied">True for a Kept Photo that Finish has copied to the Output folder (its decision is locked).</param>
public sealed record DetailPhoto(ReviewPhoto Photo, Decision Decision, bool IsCopied);

/// <summary>A folder holding Copies of a Session's Photos (the folder the files are in, not the Source).</summary>
/// <param name="Path">The folder.</param>
/// <param name="Photos">How many of the Session's Photos have a Copy in it; two Copies of one Photo there count once.</param>
/// <param name="RepeatedAbove">
/// How many of those also have a Copy in a folder listed above it: the same Photos again, shown once in the review.
/// Over the whole list, <see cref="Photos"/> minus <see cref="RepeatedAbove"/> adds up to the Photos that have a Copy.
/// </param>
/// <param name="Source">The Source the folder lies in (the innermost one), or null when no Source holds it any longer.</param>
/// <param name="NotConnected">
/// True when its Source was not connected at the last re-check of the Sources (a card out of the reader). Taken from
/// that check, not from the disk, so that following the selection never waits on a drive.
/// </param>
/// <param name="InOutputFolder">True for a folder in the Output folder, which holds the Kept Photos Finish copied; listed last.</param>
public sealed record FilesFolder(string Path, int Photos, int RepeatedAbove, Source? Source, bool NotConnected, bool InOutputFolder);

/// <summary>Works out a <see cref="SessionDetail"/> from the Session as its review opens. Pure logic: reads nothing.</summary>
static class SessionDetails
{
    /// <param name="review">The Session as <see cref="PhotoLibrary.OpenReview"/> opens it, on the Photo it would open on.</param>
    /// <param name="position">The Photo the review was last left on, as remembered; null if the Session was never opened.</param>
    /// <param name="outputFolder">The Output folder, or null while none is chosen.</param>
    /// <param name="sources">The known Sources.</param>
    /// <param name="notConnected">The Sources the last re-check could not find.</param>
    public static SessionDetail Of(ReviewState review, long? position, string? outputFolder,
        IReadOnlyList<Source> sources, IReadOnlyList<Source> notConnected) =>
        new(review.Session,
            outputFolder == null ? null : Path.Combine(outputFolder, OutputSubfolder.NameOf(review.Session)),
            review.Sequences.Count,
            Stopped(review, opened: position != null),
            FoldersOf(review.Photos, outputFolder, sources, notConnected.Select(s => s.Id).ToHashSet()),
            review.Photos.Count(p => p.Copies.Count == 0));

    static List<FilesFolder> FoldersOf(IReadOnlyList<ReviewPhoto> photos, string? outputFolder,
        IReadOnlyList<Source> sources, HashSet<long> notConnected)
    {
        var folders = photos
            .SelectMany(p => p.Copies.Select(c => (Folder: System.IO.Path.GetDirectoryName(c.Path)!, c.Source, Photo: p.Id)))
            .GroupBy(c => c.Folder, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Path: g.Key, SourcePath: g.First().Source, Photos: g.Select(c => c.Photo).ToHashSet(),
                InOutput: outputFolder != null && Folders.Contains(outputFolder, g.Key)))
            .OrderBy(f => f.InOutput).ThenByDescending(f => f.Photos.Count).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var above = new HashSet<long>();
        var list = new List<FilesFolder>();
        foreach (var folder in folders)
        {
            var source = sources.FirstOrDefault(s => string.Equals(s.Path, folder.SourcePath, StringComparison.OrdinalIgnoreCase));
            list.Add(new FilesFolder(folder.Path, folder.Photos.Count, folder.Photos.Count(above.Contains),
                source, source != null && notConnected.Contains(source.Id), folder.InOutput));
            above.UnionWith(folder.Photos);
        }
        return list;
    }

    static WhereStopped Stopped(ReviewState review, bool opened)
    {
        // The review opens on the remembered Photo, or on the first one when that Photo is no longer offered in it.
        int here = opened ? review.CurrentSequenceIndex : -1;
        int first = opened ? Math.Max(0, here - 1) : 0;
        int last = Math.Min(review.Sequences.Count - 1, opened ? here + 1 : 2);
        var sequences = Enumerable.Range(first, last - first + 1).Select(s =>
        {
            var sequence = review.Sequences[s];
            var photos = Enumerable.Range(sequence.Start, sequence.Count)
                .Select(i => new DetailPhoto(review.Photos[i], review.DecisionOf(i), review.IsCopied(i))).ToList();
            return new DetailSequence(s + 1, photos, HoldsStop: s == here);
        }).ToList();
        return new WhereStopped(opened ? review.CurrentPhoto.Id : null, sequences);
    }
}
