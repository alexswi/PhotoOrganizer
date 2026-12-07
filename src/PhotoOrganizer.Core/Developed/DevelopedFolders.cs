using Microsoft.Data.Sqlite;
using PhotoOrganizer.Core.Scanning;
using PhotoOrganizer.Core.Storage;

namespace PhotoOrganizer.Core.Developed;

/// <summary>
/// The Developed folders, and which Photos are Developed: those with a Copy inside a Developed folder (or a subfolder
/// of one). Developed is worked out from the Copies when asked, never stored on the Photo: marking or unmarking a folder
/// changes what is offered for review at once, without a scan, and it does not matter which Copy a scan met first.
/// </summary>
/// <remarks>
/// For SQL, opening the library gives its connection two things, both defined by <see cref="Contains"/>, so SQL and
/// code never disagree on what lies inside a folder (SQL <c>LIKE</c> would trip on the '_' in paths):
/// <list type="bullet">
/// <item>the function <c>in_developed_folder(path)</c>: 1 when the path lies in a Developed folder;</item>
/// <item>the temporary view <c>developed_photos(photo_id)</c>: every Developed Photo. Queries of what is offered for
/// review add <see cref="NotDeveloped"/>.</item>
/// </list>
/// Both exist only on the library's own connection, not in the database file.
/// </remarks>
sealed class DevelopedFolders
{
    public const string InFolderFunction = "in_developed_folder";
    public const string PhotosView = "developed_photos";

    /// <summary>
    /// The SQL condition, for queries of what is offered for review or counted, that the Photo whose id is in
    /// <paramref name="photoId"/> (a column, such as <c>p.id</c>) is not Developed.
    /// </summary>
    public static string NotDeveloped(string photoId) => $"{photoId} NOT IN (SELECT photo_id FROM {PhotosView})";

    readonly SqliteConnection db;
    List<string> folders;

    public DevelopedFolders(SqliteConnection db)
    {
        this.db = db;
        folders = Load();
        db.CreateFunction<string, bool>(InFolderFunction, Contains, isDeterministic: false);
        db.Execute(null, $"CREATE TEMP VIEW IF NOT EXISTS {PhotosView} AS SELECT DISTINCT photo_id FROM copies WHERE {InFolderFunction}(path)");
    }

    /// <summary>The Developed folders, ordered by path.</summary>
    public IReadOnlyList<string> List() => folders;

    /// <summary>True when <paramref name="path"/> (a file or a folder) is a Developed folder or lies inside one.</summary>
    public bool Contains(string path) => folders.Any(f => Folders.Contains(f, path));

    /// <summary>Marks <paramref name="folder"/> as a Developed folder, or unmarks it. Doing either twice changes nothing.</summary>
    public void Set(string folder, bool developed)
    {
        var path = Folders.Normalize(folder);
        if (developed)
            db.Execute(null, "INSERT INTO developed_folders (path) VALUES ($path) ON CONFLICT(path) DO NOTHING", ("$path", path));
        else
            db.Execute(null, "DELETE FROM developed_folders WHERE path = $path", ("$path", path));
        folders = Load();
    }

    /// <summary>True when the Photo has a Copy in a Developed folder.</summary>
    public bool IsDeveloped(long photoId) =>
        db.Scalar(null, $"SELECT 1 FROM {PhotosView} WHERE photo_id = $id", ("$id", photoId)) != null;

    List<string> Load() =>
        db.Query(null, "SELECT path FROM developed_folders", r => r.GetString(0))
            .Order(StringComparer.OrdinalIgnoreCase).ToList();
}
