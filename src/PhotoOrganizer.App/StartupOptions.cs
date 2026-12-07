using System.IO;

namespace PhotoOrganizer.App;

/// <summary>
/// Where the library lives and what to do first, from the command line and the environment.
/// <list type="bullet">
/// <item><c>--data-dir &lt;folder&gt;</c> or the environment variable <c>PHOTOORGANIZER_DATA_DIR</c>: keep the database there
/// instead of <c>%LOCALAPPDATA%\PhotoOrganizer</c>. Use it for every test launch, so the real library is never touched.</item>
/// <item><c>--scan &lt;folder&gt;</c>: with an empty library, scan this folder instead of asking with the folder dialog.</item>
/// </list>
/// </summary>
sealed record StartupOptions(string DataDirectory, string? FolderToScan)
{
    public const string DataDirectoryVariable = "PHOTOORGANIZER_DATA_DIR";

    public static StartupOptions Parse(string[] args, Func<string, string?> environment)
    {
        string? dataDir = null, scan = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--data-dir" when i + 1 < args.Length: dataDir = args[++i]; break;
                case "--scan" when i + 1 < args.Length: scan = args[++i]; break;
                default: throw new ArgumentException($"Unknown argument '{args[i]}'. Use --data-dir <folder> and --scan <folder>.");
            }
        }
        dataDir ??= environment(DataDirectoryVariable) is { Length: > 0 } fromEnvironment ? fromEnvironment : null;
        dataDir ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhotoOrganizer");
        return new StartupOptions(dataDir, scan);
    }
}
