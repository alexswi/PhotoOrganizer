namespace PhotoOrganizer.Core;

/// <summary>
/// A drive in "Where to look" on the first-run screen, with the folders chosen or marked in it.
/// </summary>
/// <param name="Root">The drive's root, such as <c>D:\</c>.</param>
/// <param name="Drive">The drive as Windows lists it now, or null when it is not connected (a card not in the reader).</param>
/// <param name="WasMemoryCard">True when a Source on it was on a memory card when it was chosen.</param>
/// <param name="IsSource">True when the whole drive is a Source.</param>
/// <param name="Folders">The Sources, Developed folders and other folders to show inside it, in order of path.</param>
public sealed record DrivePlace(string Root, Drive? Drive, bool WasMemoryCard, bool IsSource, IReadOnlyList<FolderPlace> Folders);

/// <summary>A folder in "Where to look": a Source, a Developed folder, or one just unticked.</summary>
public sealed record FolderPlace(string Path, bool IsSource, bool IsDeveloped);

/// <summary>Groups the Sources and Developed folders by drive, as "Where to look" lists them.</summary>
static class PlaceGrouping
{
    /// <summary>
    /// Every connected drive, in drive-letter order, then the drives that hold a Source or a folder but are not
    /// connected. A folder is listed once, under its drive, whether it is a Source, a Developed folder, both, or in
    /// <paramref name="alsoShown"/>.
    /// </summary>
    public static IReadOnlyList<DrivePlace> ByDrive(IDrives drives, IReadOnlyList<Source> sources, IReadOnlyList<string> developed, IEnumerable<string> alsoShown)
    {
        var chosen = sources.Select(s => s.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var isDeveloped = developed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var folders = chosen.Concat(alsoShown).Concat(developed).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var listed = drives.List();
        var roots = listed.Select(d => d.Root)
            .Concat(folders.Select(drives.RootOf))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        return roots.Select(root => new DrivePlace(
                root,
                listed.FirstOrDefault(d => Same(d.Root, root)),
                sources.Any(s => s.IsMemoryCard && Same(drives.RootOf(s.Path), root)),
                chosen.Contains(root),
                folders.Where(f => !Same(f, root) && Same(drives.RootOf(f), root))
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .Select(f => new FolderPlace(f, chosen.Contains(f), isDeveloped.Contains(f)))
                    .ToList()))
            .ToList();
    }

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
