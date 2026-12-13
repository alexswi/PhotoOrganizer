using PhotoOrganizer.Core;

namespace PhotoOrganizer.Tests.Support;

/// <summary>
/// Stands in for the Recycle Bin: records each file sent to it and moves it aside into a folder of the test's own
/// temporary tree, so the test sees which files are gone without anything reaching the real Recycle Bin.
/// Refuses any file outside that tree.
/// </summary>
public sealed class RecordingRecycleBin(string testRoot) : IRecycleBin
{
    readonly List<string> sent = [];
    readonly string bin = Path.Combine(testRoot, "recycle-bin");

    /// <summary>Every file sent so far, in order, with its full path as it was.</summary>
    public IReadOnlyList<string> Sent => sent;

    /// <summary>When set, sending a file whose path ends with this text fails, as a locked file would.</summary>
    public string? FailOn { get; set; }

    /// <summary>
    /// When set, sending a file whose path ends with this text fails with an error other than a file error, as a fault
    /// in the shell would, which stops the run (unlike <see cref="FailOn"/>, which leaves only that file).
    /// </summary>
    public string? StopOn { get; set; }

    public void Send(string path)
    {
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(Path.TrimEndingDirectorySeparator(testRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"A test sent a file outside its temporary folder to the Recycle Bin: {full}");
        if (FailOn != null && full.EndsWith(FailOn, StringComparison.OrdinalIgnoreCase))
            throw new IOException($"{full} is in use.");
        if (StopOn != null && full.EndsWith(StopOn, StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("The shell stopped.");
        Directory.CreateDirectory(bin);
        File.Move(full, Path.Combine(bin, $"{sent.Count:0000}-{Path.GetFileName(full)}"));
        sent.Add(full);
    }
}
