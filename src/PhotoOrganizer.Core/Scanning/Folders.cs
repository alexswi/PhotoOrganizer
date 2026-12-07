namespace PhotoOrganizer.Core.Scanning;

/// <summary>How the library writes and compares folder paths.</summary>
static class Folders
{
    /// <summary>The full path without a trailing separator, except for a drive root, which keeps it ("D:\").</summary>
    public static string Normalize(string folder)
    {
        var full = Path.GetFullPath(folder);
        return Path.GetPathRoot(full) == full ? full : Path.TrimEndingDirectorySeparator(full);
    }

    /// <summary>
    /// True when <paramref name="path"/> is <paramref name="folder"/> or lies inside it. Compared on folder boundaries
    /// ("To develop" does not contain "To develop 2") and ignoring case, as Windows does.
    /// </summary>
    public static bool Contains(string folder, string path)
    {
        var f = Path.TrimEndingDirectorySeparator(folder);
        var p = Path.TrimEndingDirectorySeparator(path);
        if (!p.StartsWith(f, StringComparison.OrdinalIgnoreCase)) return false;
        if (p.Length == f.Length) return true;
        return p[f.Length] == Path.DirectorySeparatorChar || f.EndsWith(Path.DirectorySeparatorChar);
    }
}
