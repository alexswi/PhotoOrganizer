namespace PhotoOrganizer.Core;

/// <summary>What kind of drive a <see cref="Drive"/> is, as the first-run screen names it.</summary>
public enum DriveKind
{
    /// <summary>The drive Windows runs from.</summary>
    System,
    /// <summary>Any other fixed or network drive.</summary>
    Data,
    /// <summary>A removable drive, such as a memory card in a reader. Scanned like any other Source; Clean-up never touches it.</summary>
    MemoryCard,
}

/// <summary>A drive of the PC. <see cref="FreeBytes"/> is null when it cannot be read (an empty card reader).</summary>
public sealed record Drive(string Root, DriveKind Kind, long? FreeBytes);

/// <summary>
/// The PC's drives. The one place that asks Windows "is this drive a memory card", so that tests can declare
/// temporary folders to be drives and cards (spec: "Testing Decisions", one stand-in).
/// </summary>
public interface IDrives
{
    /// <summary>The root of the drive holding <paramref name="path"/>, such as <c>D:\</c>.</summary>
    string RootOf(string path);

    /// <summary>True when <paramref name="path"/> is on a memory card (a removable drive).</summary>
    bool IsMemoryCard(string path);

    /// <summary>The drives that are connected and ready, in drive-letter order.</summary>
    IReadOnlyList<Drive> List();

    /// <summary>
    /// True when the drive holding <paramref name="path"/> is connected and ready (among <see cref="List"/>): a folder
    /// missing from it was deleted or moved, where one on a drive that is not there (a card out of its reader) is not
    /// connected. False when unsure, such as for a network path.
    /// </summary>
    bool IsReady(string path)
    {
        var root = Path.TrimEndingDirectorySeparator(RootOf(path));
        return List().Any(d => string.Equals(Path.TrimEndingDirectorySeparator(d.Root), root, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Free space on the drive holding <paramref name="path"/>, or null when it cannot be read.</summary>
    long? FreeBytesAt(string path);
}

/// <summary>The real drives, from <see cref="DriveInfo"/>. Only reads drive metadata; no file is read.</summary>
public sealed class WindowsDrives : IDrives
{
    public string RootOf(string path) => Path.GetPathRoot(Path.GetFullPath(path)) ?? path;

    public bool IsMemoryCard(string path)
    {
        try { return new DriveInfo(RootOf(path)).DriveType == DriveType.Removable; }
        catch (ArgumentException) { return false; }   // a network share has no drive letter
    }

    public IReadOnlyList<Drive> List()
    {
        var systemRoot = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        var list = new List<Drive>();
        foreach (var d in DriveInfo.GetDrives())
        {
            if (d.DriveType is DriveType.CDRom or DriveType.NoRootDirectory or DriveType.Unknown or DriveType.Ram) continue;
            if (!d.IsReady) continue;
            var kind = d.DriveType == DriveType.Removable ? DriveKind.MemoryCard
                : string.Equals(d.Name, systemRoot, StringComparison.OrdinalIgnoreCase) ? DriveKind.System
                : DriveKind.Data;
            list.Add(new Drive(d.Name, kind, Free(d)));
        }
        return list;
    }

    public long? FreeBytesAt(string path)
    {
        try { return Free(new DriveInfo(RootOf(path))); }
        catch (ArgumentException) { return null; }
    }

    static long? Free(DriveInfo d)
    {
        try { return d.IsReady ? d.AvailableFreeSpace : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}
