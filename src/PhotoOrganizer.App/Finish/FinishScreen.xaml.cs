using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PhotoOrganizer.Core;
using PhotoOrganizer.Core.Finish;

namespace PhotoOrganizer.App.Finish;

/// <summary>
/// The Finish summary of one Session. Thin: it shows the <see cref="FinishPlan"/> the library worked out, and Enter
/// (or the button) has the library carry out that same plan. Esc leaves with nothing done, or cancels a running copy.
/// While it is open it takes every key.
/// </summary>
/// <remarks>
/// The copy runs off the screen thread. The library is not thread-safe: while <see cref="IsCopying"/>, the window makes
/// no library call; it waits for <see cref="CopyEnded"/>.
/// </remarks>
public partial class FinishScreen : UserControl
{
    readonly PhotoLibrary library;
    readonly FinishPlan plan;
    readonly string backTo;
    CancellationTokenSource? cancel;
    bool copied;

    /// <summary>Raised when the photographer leaves the summary (Esc). The argument is true when a copy was carried out.</summary>
    public event EventHandler<bool>? Closed;

    /// <summary>Raised on the screen thread when a copy has stopped, done or not.</summary>
    public event EventHandler? CopyEnded;

    /// <summary>True while the copy runs: the library is in use on another thread.</summary>
    public bool IsCopying => cancel != null;

    /// <param name="backTo">What Esc goes back to, for the key bar: "Back to the review" or "Back to the sessions".</param>
    internal FinishScreen(PhotoLibrary library, FinishPlan plan, string backTo)
    {
        this.library = library;
        this.plan = plan;
        this.backTo = backTo;
        InitializeComponent();
        ShowPlan();
        PreviewKeyDown += OnKey;
        Loaded += (_, _) => Keyboard.Focus(CopyButton.IsEnabled ? CopyButton : this);
    }

    /// <summary>Stops a running copy; <see cref="CopyEnded"/> follows once it has stopped.</summary>
    public void CancelCopy() => cancel?.Cancel();

    void OnKey(object sender, KeyEventArgs e)
    {
        // Alt combinations (Alt+F4) are left to Windows; F10 does nothing more here, so Windows' menu mode is kept out.
        if (e.Key == Key.System && e.SystemKey != Key.F10) return;
        switch (e.Key)
        {
            case Key.Escape when IsCopying: CancelCopy(); break;
            case Key.Escape: Closed?.Invoke(this, copied); break;
            case Key.Enter when !e.IsRepeat && CopyButton.IsEnabled: _ = CopyAsync(); break;
        }
        e.Handled = true;
    }

    void OnCopyClick(object sender, RoutedEventArgs e) => _ = CopyAsync();

    void ShowPlan()
    {
        var copy = plan.Copy;
        Title.Text = OutputSubfolder.NameOf(plan.Session);
        Counts.Inlines.Clear();
        AddCount(plan.Counts.Kept, " kept", "Kept");
        Counts.Inlines.Add(new Run("      "));
        AddCount(plan.Counts.Rejected, " rejected", "RejectedText");
        Counts.Inlines.Add(new Run("      "));
        AddCount(plan.Counts.Undecided, " undecided", "Text");

        CopyLines.Children.Clear();
        AddLine("Photos to copy", Bold(copy.Photos.Count == 0 ? "none" : $"{N(copy.Photos.Count)} · {Size(copy.Bytes)}"));
        AddLine("Into", Mono(copy.Subfolder));
        AddLine("Sidecars that travel with them", Bold(N(copy.SidecarCount)));
        AddLine("Same file name twice", RenamedText(copy));
        if (copy.AlreadyCopied > 0)
            AddLine("Already in the output folder", Secondary($"{Photos(copy.AlreadyCopied)}, not copied again"));
        if (copy.CannotCopy.Count > 0)
            AddLine("Cannot be copied now", Amber($"{Photos(copy.CannotCopy.Count)}: {copy.CannotCopy[0].Reason}"
                + (copy.CannotCopy.Count > 1 ? " …" : "")));
        AddLine("Your source files", Secondary("not moved, not changed"));

        CopyButton.Content = copy.Photos.Count switch
        {
            0 => "Nothing new to copy",
            1 => "Copy 1 photo",
            var n => $"Copy {N(n)} photos",
        };
        CopyButton.IsEnabled = copy.Fits && !copied;
        CopyNote.Text = !copy.Fits
            ? $"Not enough room: the copy needs {Size(copy.Bytes)}, the drive has {Size(copy.FreeBytes ?? 0)} free."
            : copy.FreeBytesAfter is { } after
                ? $"Free space on {DriveName()} after the copy: {Size(after)}"
                : "";

        UndecidedNote.Visibility = plan.Counts.Undecided > 0 ? Visibility.Visible : Visibility.Collapsed;
        UndecidedText.Text = (plan.Counts.Undecided == 1 ? "The 1 undecided photo stays" : $"The {N(plan.Counts.Undecided)} undecided photos stay")
            + " in the session, untouched. "
            + "Finish again after reviewing more, and only the newly kept photos are copied.";

        SetKeys(CopyButton.IsEnabled ? copy.Photos.Count == 0 ? "Finish" : CopyButton.Content.ToString()! : null);
    }

    /// <summary>
    /// Carries out the plan on another thread, showing how far it has got. With nothing to copy it still runs, so the
    /// library records that Finish was run on the Session.
    /// </summary>
    async Task CopyAsync()
    {
        if (IsCopying || copied) return;
        cancel = new CancellationTokenSource();
        Keyboard.Focus(this);   // before the button is disabled, so Esc stays with this screen
        CopyButton.IsEnabled = false;
        SetKeys(null, cancelling: true);
        FinishProgress? latest = null;
        var progress = new SyncProgress(p => Volatile.Write(ref latest, p));
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background,
            (_, _) => { if (Volatile.Read(ref latest) is { } p) ShowProgress(p); }, Dispatcher);
        timer.Start();
        string outcome, button = "Stopped";
        try
        {
            var token = cancel.Token;
            var result = await Task.Run(() => library.Finish(plan, progress, token));
            copied = true;
            button = result.PhotosCopied == 0 ? "Done" : "Copied";
            outcome = result.PhotosCopied == 0
                ? "Nothing new to copy: every kept photo is already in the output folder."
                : $"Copied {Photos(result.PhotosCopied)}"
                  + (result.SidecarsCopied > 0 ? $" and {N(result.SidecarsCopied)} sidecar{(result.SidecarsCopied == 1 ? "" : "s")}" : "")
                  + $" into {plan.Copy.Subfolder}.";
        }
        catch (OperationCanceledException)
        {
            copied = true;   // part of it may be: the review must be opened afresh
            outcome = "The copy was stopped. What was copied is kept; Finish again to copy the rest.";
        }
        catch (Exception ex)
        {
            copied = true;
            outcome = $"The copy stopped: {ex.Message} What was copied is kept; Finish again to copy the rest.";
        }
        finally
        {
            timer.Stop();
            cancel.Dispose();
            cancel = null;
        }
        CopyButton.Content = button;
        CopyNote.Text = outcome;
        SetKeys(null);
        CopyEnded?.Invoke(this, EventArgs.Empty);
    }

    void ShowProgress(FinishProgress p)
    {
        CopyButton.Content = string.Create(CultureInfo.InvariantCulture, $"Copying {Math.Min(p.PhotosDone + 1, p.PhotosTotal):N0} of {p.PhotosTotal:N0}");
        CopyNote.Text = $"{p.File} · {Size(p.BytesDone)} of {Size(p.BytesTotal)}";
    }

    void SetKeys(string? enter, bool cancelling = false)
    {
        KeyBar.Children.Clear();
        if (enter != null) KeyBarEntry(enter, "Enter");
        KeyBarEntry(cancelling ? "Stop the copy" : backTo, "Esc");
    }

    void AddCount(int n, string label, string brush)
    {
        Counts.Inlines.Add(new Run(N(n)) { FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource(brush) });
        Counts.Inlines.Add(new Run(label) { Foreground = (Brush)FindResource("TextSecondary") });
    }

    /// <summary>"1 photo arrives as 065A0041-2.CR3", naming the files when there are few.</summary>
    Inline RenamedText(CopyPlan copy)
    {
        var renamed = copy.Renamed;
        if (renamed.Count == 0) return Secondary("none");
        var span = new Span { Foreground = (Brush)FindResource("TextSecondary") };
        span.Inlines.Add(new Run(renamed.Count == 1 ? "1 photo arrives as " : $"{N(renamed.Count)} photos arrive as "));
        foreach (var (photo, i) in renamed.Take(3).Select((p, i) => (p, i)))
        {
            if (i > 0) span.Inlines.Add(new Run(", "));
            span.Inlines.Add(new Run(System.IO.Path.GetFileName(photo.File.To)) { FontFamily = (FontFamily)FindResource("Mono"), FontSize = 15 });
        }
        if (renamed.Count > 3) span.Inlines.Add(new Run(" …"));
        return span;
    }

    void AddLine(string label, Inline value)
    {
        var line = new Border { BorderBrush = (Brush)FindResource("UndecidedTrack"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 16, 0, 16) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new TextBlock { Text = label, Foreground = (Brush)FindResource("TextTertiary"), Margin = new Thickness(0, 0, 24, 0) });
        var text = new TextBlock { TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap };
        text.Inlines.Add(value);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        line.Child = grid;
        CopyLines.Children.Add(line);
    }

    Inline Bold(string text) => new Run(text) { FontWeight = FontWeights.SemiBold };
    Inline Secondary(string text) => new Run(text) { Foreground = (Brush)FindResource("TextSecondary") };
    Inline Amber(string text) => new Run(text) { Foreground = (Brush)FindResource("Amber") };
    Inline Mono(string text) => new Run(text) { FontFamily = (FontFamily)FindResource("Mono"), FontSize = 14, Foreground = (Brush)FindResource("TextSecondary") };

    string DriveName()
    {
        var root = library.Drives.RootOf(plan.Copy.Subfolder);
        return root.Length == 3 && root[1] == ':' ? root[..2] : System.IO.Path.TrimEndingDirectorySeparator(root);
    }

    static string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

    static string Photos(int n) => n == 1 ? "1 photo" : $"{N(n)} photos";

    /// <summary>Sizes as Explorer shows them: 1 GB is 1024³ bytes.</summary>
    static string Size(long bytes)
    {
        const double GB = 1024d * 1024 * 1024, MB = 1024d * 1024;
        return bytes >= 10 * GB ? string.Create(CultureInfo.InvariantCulture, $"{bytes / GB:N0} GB")
            : bytes >= GB ? string.Create(CultureInfo.InvariantCulture, $"{bytes / GB:N1} GB")
            : bytes >= MB ? string.Create(CultureInfo.InvariantCulture, $"{bytes / MB:N0} MB")
            : string.Create(CultureInfo.InvariantCulture, $"{Math.Ceiling(bytes / 1024d):N0} KB");
    }

    void KeyBarEntry(string action, params string[] keys)
    {
        var entry = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 22, 0) };
        foreach (var key in keys)
            entry.Children.Add(new Border
            {
                Style = (Style)FindResource("KeyCap"),
                Child = new TextBlock { Text = key, Style = (Style)FindResource("KeyCapText") },
            });
        entry.Children.Add(new TextBlock
        {
            Text = action,
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("TextSecondary"),
        });
        KeyBar.Children.Add(entry);
    }

    /// <summary>Reports on the copying thread; the screen reads the latest value on a timer.</summary>
    sealed class SyncProgress(Action<FinishProgress> report) : IProgress<FinishProgress>
    {
        public void Report(FinishProgress value) => report(value);
    }
}
