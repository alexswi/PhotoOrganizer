namespace PhotoOrganizer.Core.Scanning;

/// <summary>
/// Decides which folders a scan passes over. The rules go by where a folder sits on its drive, not by its name alone,
/// so <c>D:\Photos\Windows</c> is still scanned. They apply only below a Source: a folder the photographer chose
/// as a Source is scanned whatever it is.
/// </summary>
sealed class SkipRules(IDrives drives, IReadOnlySet<SkippedFolder> skipped)
{
    public bool Skips(string folder)
    {
        if (skipped.Count == 0) return false;
        var parent = Path.GetDirectoryName(folder);
        if (parent == null) return false;
        var name = Path.GetFileName(folder);
        var root = drives.RootOf(folder);
        bool atTopOfDrive = Same(parent, root);

        return (atTopOfDrive && skipped.Contains(SkippedFolder.RecycleBin) && (Is(name, "$RECYCLE.BIN") || Is(name, "RECYCLER")))
            || (atTopOfDrive && skipped.Contains(SkippedFolder.Windows) && Is(name, "Windows"))
            || (atTopOfDrive && skipped.Contains(SkippedFolder.ProgramFiles) && (Is(name, "Program Files") || Is(name, "Program Files (x86)")))
            || (skipped.Contains(SkippedFolder.AppData) && Is(name, "AppData")
                && Path.GetDirectoryName(parent) is { } users && Is(Path.GetFileName(users), "Users")
                && Path.GetDirectoryName(users) is { } usersParent && Same(usersParent, root));
    }

    static bool Is(string name, string expected) => string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);

    static bool Same(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
}
