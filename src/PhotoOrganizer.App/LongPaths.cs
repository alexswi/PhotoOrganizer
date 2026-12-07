using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PhotoOrganizer.App;

/// <summary>
/// Writes 8.3 short names out in full (<c>C:\PROGRA~1</c> becomes <c>C:\Program Files</c>) where folders enter the app,
/// so the library stores each folder in one spelling: every check of whether a path lies in the Output folder, a
/// Source or a Developed folder compares the text of the paths. Core cannot do it: Windows alone knows the short names.
/// </summary>
static class LongPaths
{
    /// <summary>
    /// The full path of <paramref name="path"/> with its short names written out. Only the part that exists can be
    /// expanded; the rest is kept as given. When Windows cannot say, the full path is returned unchanged.
    /// </summary>
    public static string Expand(string path)
    {
        var full = Path.GetFullPath(path);
        var existing = full;
        var rest = new Stack<string>();
        while (!Directory.Exists(existing) && !File.Exists(existing))
        {
            if (Path.GetDirectoryName(existing) is not { } parent) return full;
            rest.Push(Path.GetFileName(existing));
            existing = parent;
        }
        var buffer = new StringBuilder(32768);
        uint length = GetLongPathNameW(existing, buffer, (uint)buffer.Capacity);
        if (length == 0 || length >= buffer.Capacity) return full;
        return Path.Combine([buffer.ToString(), .. rest]);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetLongPathNameW(string shortPath, StringBuilder longPath, uint bufferLength);
}
