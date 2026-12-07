namespace PhotoOrganizer.Core;

/// <summary>The kinds of folder a scan skips unless the photographer turns the skip off.</summary>
public enum SkippedFolder
{
    /// <summary><c>$RECYCLE.BIN</c> (or the older <c>RECYCLER</c>) at the top of a drive: deleted files are not photos to review.</summary>
    RecycleBin,
    /// <summary><c>Windows</c> at the top of a drive.</summary>
    Windows,
    /// <summary><c>Program Files</c> and <c>Program Files (x86)</c> at the top of a drive.</summary>
    ProgramFiles,
    /// <summary><c>AppData</c> in a user's folder, <c>&lt;drive&gt;\Users\&lt;name&gt;\AppData</c>.</summary>
    AppData,
}
