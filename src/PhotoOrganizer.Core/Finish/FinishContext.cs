using Microsoft.Data.Sqlite;
using PhotoOrganizer.Core.Developed;
using PhotoOrganizer.Core.Storage;

namespace PhotoOrganizer.Core.Finish;

/// <summary>What Finish and Clean-up read of the library: its database, the drives, the Developed folders and the Output folder.</summary>
sealed record FinishContext(SqliteConnection Db, IDrives Drives, DevelopedFolders Developed, string OutputFolder)
{
    /// <summary>The paths of every Copy of the Photo, in the order they were recorded.</summary>
    public List<string> CopiesOf(long photoId) =>
        Db.Query(null, "SELECT path FROM copies WHERE photo_id = $photo ORDER BY id", r => r.GetString(0), ("$photo", photoId));
}
