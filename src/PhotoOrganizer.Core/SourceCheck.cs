namespace PhotoOrganizer.Core;

/// <summary>
/// What one re-check of the known Sources found. <see cref="NewFiles"/> counts new Copies, <see cref="NewPhotos"/>
/// those whose content was new; a file moved within a Source is one file gone and one new file, and no new Photo.
/// A Source in <see cref="NotConnected"/> could not be found; its Copies were kept, not treated as gone.
/// </summary>
public sealed record SourceCheck(
    DateTime CheckedAtUtc, int NewFiles, int NewPhotos, int FilesGone, IReadOnlyList<Source> NotConnected, int UnreadableFiles);
