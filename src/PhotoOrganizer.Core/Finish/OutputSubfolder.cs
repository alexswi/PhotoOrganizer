using System.Globalization;
using System.Text;

namespace PhotoOrganizer.Core.Finish;

/// <summary>The name of the Output folder's subfolder a Session becomes: <c>2025-08-12 Free Trail</c>.</summary>
public static class OutputSubfolder
{
    /// <summary>
    /// The Session's start date as yyyy-MM-dd, then its name; the date alone while it has no name. Characters Windows
    /// does not allow in a folder name become '_', and trailing dots and spaces (which Windows drops) are left out.
    /// </summary>
    public static string NameOf(DateOnly startDate, string? sessionName)
    {
        var date = startDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(sessionName)) return date;
        var invalid = Path.GetInvalidFileNameChars();
        var name = new StringBuilder(sessionName.Trim());
        for (int i = 0; i < name.Length; i++)
            if (Array.IndexOf(invalid, name[i]) >= 0) name[i] = '_';
        var cleaned = name.ToString().TrimEnd('.', ' ');
        return cleaned.Length == 0 ? date : $"{date} {cleaned}";
    }

    /// <summary>The subfolder's name for a Session as the list shows it.</summary>
    public static string NameOf(SessionSummary session) => NameOf(session.Date, session.Name);
}
