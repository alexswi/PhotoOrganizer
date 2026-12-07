namespace PhotoOrganizer.Tests.Cr3;

/// <summary>
/// Real CR3 files kept outside the repository (each about 25 MB). They are opened read-only.
/// On a machine without them the tests that need them are skipped, not failed.
/// Set PHOTOORGANIZER_REAL_CR3_DIR to point at another folder of real files.
/// </summary>
public static class RealCr3Files
{
    public static string Folder =>
        Environment.GetEnvironmentVariable("PHOTOORGANIZER_REAL_CR3_DIR") is { Length: > 0 } dir ? dir : @"D:\Photos\100EOSR5";

    public static bool Available => Directory.Exists(Folder) && Directory.EnumerateFiles(Folder, "*.CR3").Any();

    public static string File(string name) => Path.Combine(Folder, name);

    /// <summary>A few files spread over the folder, so a test does not read all of them.</summary>
    public static IReadOnlyList<string> Spread(int count)
    {
        var all = Directory.EnumerateFiles(Folder, "*.CR3").Order(StringComparer.OrdinalIgnoreCase).ToList();
        return Enumerable.Range(0, Math.Min(count, all.Count)).Select(i => all[i * all.Count / Math.Min(count, all.Count)]).ToList();
    }
}

/// <summary>A test that needs the real CR3 files; skipped when they are not on this machine.</summary>
public sealed class RealCr3FactAttribute : FactAttribute
{
    public RealCr3FactAttribute(string? file = null)
    {
        if (!RealCr3Files.Available) Skip = $"No real CR3 files in {RealCr3Files.Folder}";
        else if (file != null && !System.IO.File.Exists(RealCr3Files.File(file))) Skip = $"{file} is not in {RealCr3Files.Folder}";
    }
}
