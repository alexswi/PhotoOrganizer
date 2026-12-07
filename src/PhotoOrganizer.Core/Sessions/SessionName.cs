namespace PhotoOrganizer.Core.Sessions;

/// <summary>
/// The rules for a Session's name. The name becomes the end of its output subfolder's name
/// (<c>2025-08-12 Free Trail</c>), so it must be something a Windows folder name can carry.
/// Pure logic: the screen asks it while the photographer types, and the library before it saves a name.
/// </summary>
public static class SessionName
{
    /// <summary>
    /// The longest name accepted. A folder name can be 255 characters; this leaves room for the date in front of it
    /// and for the Output folder's own path.
    /// </summary>
    public const int MaxLength = 200;

    static readonly char[] NotInAFolderName = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    /// <summary>The name as it is saved: without spaces around it.</summary>
    public static string Clean(string name) => name.Trim();

    /// <summary>Why <paramref name="name"/> (after <see cref="Clean"/>) cannot be a Session's name, in words for the photographer; null when it can.</summary>
    public static string? Problem(string name)
    {
        name = Clean(name);
        if (name.Length == 0) return "A name can't be empty.";
        if (name.Length > MaxLength) return $"A name can be at most {MaxLength} characters long.";
        if (name.FirstOrDefault(c => NotInAFolderName.Contains(c)) is var bad and not '\0')
            return $"A folder name can't contain {bad}. None of < > : \" / \\ | ? * can be used.";
        if (name.Any(char.IsControl)) return "A folder name can't contain tabs or other control characters.";
        if (name.EndsWith('.')) return "A folder name can't end with a full stop.";
        return null;
    }
}
