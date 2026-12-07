using PhotoOrganizer.Core;

namespace PhotoOrganizer.Tests.Support;

/// <summary>
/// Stands in for the PC's drives: tests declare temporary folders to be drives, some of them memory cards.
/// A path outside every declared drive is on a fixed drive whose root is its real one.
/// </summary>
public sealed class FakeDrives : IDrives
{
    readonly List<(string Root, bool MemoryCard)> declared = [];

    /// <summary>Declares <paramref name="folder"/> to be the root of a drive.</summary>
    public void Declare(string folder, bool memoryCard) =>
        declared.Add((Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), memoryCard));

    /// <summary>Stops declaring <paramref name="folder"/> a drive, as if Windows no longer saw it as one.</summary>
    public void Undeclare(string folder) =>
        declared.RemoveAll(d => d.Root.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), StringComparison.OrdinalIgnoreCase));

    public string RootOf(string path)
    {
        var full = Path.GetFullPath(path);
        return declared
            .Where(d => full.Equals(d.Root, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(d.Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(d => d.Root.Length)
            .Select(d => d.Root)
            .FirstOrDefault() ?? Path.GetPathRoot(full)!;
    }

    public bool IsMemoryCard(string path)
    {
        var root = RootOf(path);
        return declared.Any(d => d.MemoryCard && d.Root.Equals(root, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<Drive> List() =>
        declared.Select(d => new Drive(d.Root, d.MemoryCard ? DriveKind.MemoryCard : DriveKind.Data, FreeBytes: null)).ToList();

    /// <summary>What <see cref="FreeBytesAt"/> says for every drive; null (cannot be read) unless a test sets it.</summary>
    public long? FreeBytes { get; set; }

    public long? FreeBytesAt(string path) => FreeBytes;
}
