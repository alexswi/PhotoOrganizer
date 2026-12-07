using PhotoOrganizer.Core;

namespace PhotoOrganizer.Tests.Support;

/// <summary>
/// A temporary folder tree of raw files and a temporary library database, both deleted on dispose.
/// Tests drive <see cref="Library"/> the way the screens do and check what the photographer would see.
/// </summary>
public sealed class TempLibrary : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("po-test-").FullName;

    public TempLibrary()
    {
        Directory.CreateDirectory(PhotosRoot);
        RecycleBin = new RecordingRecycleBin(root);
        Library = PhotoLibrary.Open(DataDirectory, Drives, RecycleBin);
    }

    /// <summary>Records what Clean-up removes, and moves it aside inside this temporary tree. Never the real Recycle Bin.</summary>
    public RecordingRecycleBin RecycleBin { get; }

    /// <summary>The PC's drives as the library sees them. Folders under <see cref="PhotosRoot"/> can be declared drives.</summary>
    public FakeDrives Drives { get; } = new();

    /// <summary>Creates the folder <paramref name="relative"/> and declares it the root of a drive, or of a memory card.</summary>
    public string Drive(string relative, bool memoryCard = false)
    {
        var path = PathOf(relative);
        Directory.CreateDirectory(path);
        Drives.Declare(path, memoryCard);
        return path;
    }

    /// <summary>Where tests put raw files: <c>Photo("card/100EOSR5/IMG_0001.CR3", ...)</c>.</summary>
    public string PhotosRoot => Path.Combine(root, "photos");

    /// <summary>Where the library keeps its database. Never the real %LOCALAPPDATA%.</summary>
    public string DataDirectory => Path.Combine(root, "data");

    public PhotoLibrary Library { get; private set; }

    /// <summary>The full path of <paramref name="relative"/> under <see cref="PhotosRoot"/>, with Windows separators.</summary>
    public string PathOf(string relative) => Path.GetFullPath(Path.Combine(PhotosRoot, relative));

    /// <summary>Writes a synthetic CR3 file under <see cref="PhotosRoot"/>.</summary>
    public string Photo(string relative, string captureTime, string camera = SyntheticCr3.DefaultCamera, int orientation = 1, int? contentSeed = null) =>
        SyntheticCr3.Write(PathOf(relative), DateTime.Parse(captureTime, System.Globalization.CultureInfo.InvariantCulture),
            camera, orientation: orientation, contentSeed: contentSeed);

    /// <summary>Writes any other file (a JPG, a video, a sidecar) under <see cref="PhotosRoot"/>.</summary>
    public string OtherFile(string relative, string content = "not a raw file")
    {
        var path = PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Closes the library and opens it again on the same database, as when the app is restarted.</summary>
    public PhotoLibrary Reopen()
    {
        Library.Dispose();
        Library = PhotoLibrary.Open(DataDirectory, Drives, RecycleBin);
        return Library;
    }

    public void Dispose()
    {
        Library.Dispose();
        Directory.Delete(root, recursive: true);
    }
}
