namespace PhotoOrganizer.Core;

/// <summary>
/// What one re-check of the known Sources found. <see cref="NewCopies"/> counts new Copies, <see cref="NewPhotos"/>
/// those whose content was new; a file moved within a Source is one Copy gone and one new Copy, and no new Photo.
/// A Source in <see cref="NotConnected"/> could not be found; its Copies were kept, not treated as gone.
/// <see cref="UnreadableFiles"/> counts CR3 files that could not be read, so are not Copies.
/// </summary>
public sealed record SourceCheck(
    DateTime CheckedAtUtc, int NewCopies, int NewPhotos, int CopiesGone, IReadOnlyList<Source> NotConnected, int UnreadableFiles);
