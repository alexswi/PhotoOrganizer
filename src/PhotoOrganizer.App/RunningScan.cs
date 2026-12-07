using System.Windows.Threading;
using PhotoOrganizer.Core;

namespace PhotoOrganizer.App;

/// <summary>
/// One scan of the Sources, run off the screen thread so the window stays responsive. Its progress is shown at most
/// ten times a second: the scan only records the latest count and folder, and a timer on the screen thread reads it,
/// so a walk over thousands of folders never floods the screen thread.
/// </summary>
/// <remarks>The library has one connection and is not thread-safe: the screens make no library call until <see cref="Finished"/> completes.</remarks>
sealed class RunningScan : IProgress<ScanProgress>
{
    readonly CancellationTokenSource cancel = new();
    readonly DispatcherTimer timer;
    ScanProgress? latest;

    RunningScan(Action<ScanProgress> show)
    {
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background,
            (_, _) => { if (Volatile.Read(ref latest) is { } p) show(p); }, Dispatcher.CurrentDispatcher);
    }

    /// <summary>Starts scanning every Source of <paramref name="library"/>; <paramref name="show"/> is called on the screen thread.</summary>
    public static RunningScan Start(PhotoLibrary library, Action<ScanProgress> show)
    {
        var scan = new RunningScan(show);
        scan.timer.Start();
        scan.Finished = scan.RunAsync(library);
        return scan;
    }

    /// <summary>What the scan found, or null when it was cancelled. Completes on the screen thread.</summary>
    public Task<SourceCheck?> Finished { get; private set; } = Task.FromResult<SourceCheck?>(null);

    public bool IsCancelled => cancel.IsCancellationRequested;

    public void Cancel() => cancel.Cancel();

    async Task<SourceCheck?> RunAsync(PhotoLibrary library)
    {
        try
        {
            return await Task.Run(() => library.RecheckSources(this, cancel.Token));
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            timer.Stop();
        }
    }

    void IProgress<ScanProgress>.Report(ScanProgress value) => Volatile.Write(ref latest, value);
}
