using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PhotoOrganizer.Core;
using PhotoOrganizer.Core.Finish;
using PhotoOrganizer.Core.Sessions;

namespace PhotoOrganizer.App.Finish;

/// <summary>
/// The Finish summary of one Session. Thin: it shows the <see cref="FinishPlan"/> the library worked out and asks its two
/// questions. Enter (or the copy button) has the library carry out the copy as planned; once the copy has finished, the
/// plan is worked out again and Delete (or the clean-up button) has the library carry out its Clean-up part, exactly as
/// shown. Esc leaves with nothing more done, or stops a running copy or Clean-up. Before the copy, F2 names the Session,
/// as in the Session list, and the plan is worked out again for the subfolder with the new name. While it is open it
/// takes every key.
/// </summary>
/// <remarks>
/// The copy and Clean-up run off the screen thread. The library is not thread-safe: while <see cref="IsWorking"/>, the
/// window makes no library call; it waits for <see cref="WorkEnded"/>.
/// </remarks>
public partial class FinishScreen : UserControl
{
    readonly PhotoLibrary library;
    FinishPlan plan;
    readonly string backTo;
    CancellationTokenSource? cancel;
    bool copied, cleanedUp, renamed, naming;

    /// <summary>
    /// Raised when the photographer leaves the summary (Esc). The argument is true when files were copied or cleaned up,
    /// or the Session was named: what the review shows has changed.
    /// </summary>
    public event EventHandler<bool>? Closed;

    /// <summary>Raised on the screen thread when a copy or Clean-up has stopped, done or not.</summary>
    public event EventHandler? WorkEnded;

    /// <summary>True while a copy or Clean-up runs: the library is in use on another thread.</summary>
    public bool IsWorking => cancel != null;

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

    /// <summary>Stops a running copy or Clean-up; <see cref="WorkEnded"/> follows once it has stopped.</summary>
    public void CancelWork() => cancel?.Cancel();

    void OnKey(object sender, KeyEventArgs e)
    {
        // Alt combinations (Alt+F4) are left to Windows; F10 does nothing more here, so Windows' menu mode is kept out.
        if (e.Key == Key.System && e.SystemKey != Key.F10) return;
        if (naming)
        {
            OnNamingKey(e);
            return;
        }
        switch (e.Key)
        {
            case Key.Escape when IsWorking: CancelWork(); break;
            case Key.Escape: Closed?.Invoke(this, copied || cleanedUp || renamed); break;
            case Key.Enter when !e.IsRepeat && CopyButton.IsEnabled: _ = CopyAsync(); break;
            // Its own key, never Enter: a second or held Enter after the copy must not remove anything.
            case Key.Delete when !e.IsRepeat && CleanUpButton.IsEnabled: _ = CleanUpAsync(); break;
            case Key.F2 when !e.IsRepeat && CanName: StartNaming(); break;
        }
        e.Handled = true;
    }

    /// <summary>
    /// Keys while the name box is open: Enter saves the name (never starts the copy), Esc closes the box (never the
    /// screen). Every other key, Del and Backspace included, is left to the box; none of them answers a question here.
    /// </summary>
    void OnNamingKey(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                if (!e.IsRepeat) SaveName();
                e.Handled = true;
                break;
            case Key.Escape:
                StopNaming();
                e.Handled = true;
                break;
            // Focus stays in the box; F10 must not put Windows in menu mode.
            case Key.Tab or Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.System:
                e.Handled = true;
                break;
        }
    }

    /// <summary>
    /// The Session can be named while nothing runs and nothing has been copied or cleaned up from this summary: the
    /// name is part of the subfolder the copy goes into, and a plan carried out is not planned again with a new name.
    /// </summary>
    bool CanName => !IsWorking && !copied && !cleanedUp;

    /// <summary>F2: opens the name box under the date, with the current name selected.</summary>
    void StartNaming()
    {
        naming = true;
        NamingDate.Text = OutputSubfolder.NameOf(plan.Session.Date, null);
        NameBox.Text = plan.Session.Name ?? "";
        Title.Visibility = Visibility.Collapsed;
        Naming.Visibility = Visibility.Visible;
        ShowNameNote();
        SetKeys();
        NameBox.Focus();
        NameBox.SelectAll();
    }

    void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        if (naming) ShowNameNote();
    }

    /// <summary>Clicking elsewhere while naming cancels the name, as in the Session list.</summary>
    void OnNameLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (naming) StopNaming();
    }

    /// <summary>
    /// Under the box: why the name typed cannot be used, checked as it is typed (an empty box says nothing until Enter);
    /// otherwise, when Photos of the Session are already in the Output folder, that they stay where they are.
    /// </summary>
    void ShowNameNote(string? problem = null)
    {
        problem ??= SessionName.Clean(NameBox.Text).Length == 0 ? null : SessionName.Problem(NameBox.Text);
        var already = plan.Copy.AlreadyCopied;
        NameNote.Text = problem
            ?? (already == 0 || NameChangesNothing ? ""
                : $"{(already == 1 ? "The 1 photo" : $"The {N(already)} photos")} already in the output folder "
                  + $"{(already == 1 ? "stays" : "stay")} in {OutputSubfolder.NameOf(plan.Session)}; "
                  + "only the photos copied from now on go into the folder with the new name.");
        NameNote.Foreground = (Brush)FindResource(problem != null ? "Amber" : "TextTertiary");
        NameNote.Visibility = NameNote.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>True when the name typed is the one the Session already has (or nothing, for an unnamed one): Enter just closes the box.</summary>
    bool NameChangesNothing => SessionName.Clean(NameBox.Text) == (plan.Session.Name ?? "");

    /// <summary>
    /// Enter in the name box: saves a name a folder can carry (or says why not and stays open), then works the plan out
    /// again, so the summary shows, and the copy carries out, the subfolder with the new name.
    /// </summary>
    void SaveName()
    {
        if (NameChangesNothing)
        {
            StopNaming();
            return;
        }
        if (SessionName.Problem(NameBox.Text) is { } problem)
        {
            ShowNameNote(problem);
            return;
        }
        try
        {
            library.RenameSession(plan.Session.Id, NameBox.Text);
        }
        catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException)
        {
            ShowNameNote(ex.Message);
            return;
        }
        renamed = true;
        StopNaming();
        try
        {
            plan = library.PlanFinish(plan.Session.Id);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or KeyNotFoundException)
        {
            // The plan shown is for the old name: it must not be carried out.
            Title.Text = OutputSubfolder.NameOf(plan.Session.Date, SessionName.Clean(NameBox.Text));
            CopyButton.IsEnabled = false;
            CleanUpButton.IsEnabled = false;
            CopyNote.Text = $"Finish could not work out what to copy: {ex.Message}";
            SetKeys();
            return;
        }
        ShowPlan();
        Keyboard.Focus(CopyButton.IsEnabled ? CopyButton : this);
    }

    void StopNaming()
    {
        if (!naming) return;
        naming = false;
        Naming.Visibility = Visibility.Collapsed;
        NameNote.Visibility = Visibility.Collapsed;
        Title.Visibility = Visibility.Visible;
        SetKeys();
        if (NameBox.IsKeyboardFocusWithin) Keyboard.Focus(CopyButton.IsEnabled ? CopyButton : this);
    }

    void OnCopyClick(object sender, RoutedEventArgs e) => _ = CopyAsync();

    void OnCleanUpClick(object sender, RoutedEventArgs e) => _ = CleanUpAsync();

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
        AddLine(CopyLines, "Photos to copy", Bold(copy.Photos.Count == 0 ? "none" : $"{N(copy.Photos.Count)} · {Size(copy.Bytes)}"));
        AddLine(CopyLines, "Into", Mono(copy.Subfolder));
        AddLine(CopyLines, "Sidecars that travel with them", Bold(N(copy.SidecarCount)));
        AddLine(CopyLines, "Same file name twice", RenamedText(copy));
        if (copy.AlreadyCopied > 0)
            AddLine(CopyLines, "Already in the output folder", Secondary($"{Photos(copy.AlreadyCopied)}, not copied again"));
        if (copy.CannotCopy.Count > 0)
            AddLine(CopyLines, "Cannot be copied now", Amber($"{Photos(copy.CannotCopy.Count)}: {copy.CannotCopy[0].Reason}"
                + (copy.CannotCopy.Count > 1 ? " …" : "")));
        AddLine(CopyLines, "Your source files", Secondary("not moved, not changed"));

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

        ShowCleanUp();
        SetKeys();
    }

    /// <summary>The clean-up card: what Clean-up would remove and why, what it leaves alone and why, the space freed.</summary>
    void ShowCleanUp()
    {
        var cleanUp = plan.CleanUp;
        CleanUpLines.Children.Clear();
        var rejected = cleanUp.RejectedFiles;
        var kept = cleanUp.KeptFiles;
        AddLine(CleanUpLines, "Files of rejected photos", Bold(rejected.Count == 0 ? "none" : $"{N(rejected.Count)} · {Size(rejected.Sum(f => f.Bytes))}"));
        var keptLine = new Span();
        keptLine.Inlines.Add(Bold(kept.Count == 0 ? "none" : $"{N(kept.Count)} · {Size(kept.Sum(f => f.Bytes))}"));
        if (kept.Count > 0) keptLine.Inlines.Add(Secondary(" · each compared byte for byte with its copy first"));
        AddLine(CleanUpLines, "Source files of kept photos", keptLine);
        if (cleanUp.SidecarCount > 0) AddLine(CleanUpLines, "Sidecars that go with them", Bold(N(cleanUp.SidecarCount)));
        AddLine(CleanUpLines, "Where they go", Secondary("the Recycle Bin"));
        AddLine(CleanUpLines, "Left alone", Secondary(LeftAloneText(cleanUp)));
        if (cleanUp.OutOfReach.Count > 0)
            AddLine(CleanUpLines, "Cannot be reached now", Amber($"{Files(cleanUp.OutOfReach.Count)} (a drive not connected?), not removed this time"));
        AddLine(CleanUpLines, "Space freed", Bold(Size(cleanUp.Bytes)));

        CleanUpButton.Content = cleanUp.Files.Count switch
        {
            0 => "Nothing to clean up",
            var n => $"Clean up {Files(n)}",
        };
        CleanUpButton.IsEnabled = cleanUp.CanBeAnswered && !cleanedUp && !IsWorking;
        CleanUpNote.Text = cleanUp.Files.Count == 0 ? ""
            : cleanUp.WaitsForCopy ? "Available when the copy has finished. You can also do it another day."
            : "You can also do it another day.";
    }

    /// <summary>"12 files on the memory card · 212 in the output folder · 3 in developed folders", or "nothing".</summary>
    static string LeftAloneText(CleanUpPlan cleanUp)
    {
        var parts = new List<string>();
        void Add(LeftAloneReason reason, string where)
        {
            int n = cleanUp.LeftAloneBecause(reason);
            if (n > 0) parts.Add(parts.Count == 0 ? $"{Files(n)} {where}" : $"{N(n)} {where}");
        }
        Add(LeftAloneReason.MemoryCard, "on the memory card");
        Add(LeftAloneReason.OutputFolder, "in the output folder");
        Add(LeftAloneReason.DevelopedFolder, "in developed folders");
        Add(LeftAloneReason.DevelopedPhoto, "of developed photos elsewhere");
        Add(LeftAloneReason.OutsideSources, "outside your sources");
        return parts.Count == 0 ? "nothing" : string.Join(" · ", parts);
    }

    /// <summary>
    /// Carries out the plan on another thread, showing how far it has got. With nothing to copy it still runs, so the
    /// library records that Finish was run on the Session.
    /// </summary>
    async Task CopyAsync()
    {
        if (IsWorking || copied) return;
        cancel = new CancellationTokenSource();
        Keyboard.Focus(this);   // before the button is disabled, so Esc stays with this screen
        CopyButton.IsEnabled = false;
        CleanUpButton.IsEnabled = false;
        SetKeys(cancelling: "Stop the copy");
        FinishProgress? latest = null;
        var progress = new SyncProgress<FinishProgress>(p => Volatile.Write(ref latest, p));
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
        Replan();
        SetKeys();
        WorkEnded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Works the plan out again after a copy, so that the clean-up card shows, and Clean-up carries out, a plan that
    /// compares with the Copies now in the Output folder. The copy card keeps what the copy did.
    /// </summary>
    void Replan()
    {
        try
        {
            plan = library.PlanFinish(plan.Session.Id);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or KeyNotFoundException)
        {
            CleanUpNote.Text = $"Clean-up could not be worked out: {ex.Message}";
            CleanUpButton.IsEnabled = false;
            return;
        }
        ShowCleanUp();
    }

    /// <summary>
    /// Carries out the Clean-up part of the plan on another thread, showing how far it has got. Files go to the Recycle
    /// Bin; any left where they are are reported.
    /// </summary>
    async Task CleanUpAsync()
    {
        if (IsWorking || cleanedUp || !plan.CleanUp.CanBeAnswered) return;
        cancel = new CancellationTokenSource();
        Keyboard.Focus(this);
        CleanUpButton.IsEnabled = false;
        CopyButton.IsEnabled = false;
        SetKeys(cancelling: "Stop the clean-up");
        CleanUpProgress? latest = null;
        var progress = new SyncProgress<CleanUpProgress>(p => Volatile.Write(ref latest, p));
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background,
            (_, _) => { if (Volatile.Read(ref latest) is { } p) ShowProgress(p); }, Dispatcher);
        timer.Start();
        string outcome, button = "Stopped";
        var cleanUpPlan = plan;
        try
        {
            var token = cancel.Token;
            var result = await Task.Run(() => library.CleanUp(cleanUpPlan, progress, token));
            button = "Cleaned up";
            outcome = $"Sent {Files(result.FilesRemoved)}"
                + (result.SidecarsRemoved > 0 ? $" and {N(result.SidecarsRemoved)} sidecar{(result.SidecarsRemoved == 1 ? "" : "s")}" : "")
                + $" to the Recycle Bin, freeing {Size(result.BytesFreed)}."
                + (result.NotRemoved.Count == 0 ? ""
                    : $" {Files(result.NotRemoved.Count)} left where {(result.NotRemoved.Count == 1 ? "it is" : "they are")}: "
                      + $"{System.IO.Path.GetFileName(result.NotRemoved[0].Path)}: {result.NotRemoved[0].Reason}"
                      + (result.NotRemoved.Count > 1 ? " …" : ""));
        }
        catch (OperationCanceledException)
        {
            outcome = "Clean-up was stopped. What it removed is gone; Finish again to clean up the rest.";
        }
        catch (Exception ex)
        {
            outcome = $"Clean-up stopped: {ex.Message} What it removed is gone; Finish again to clean up the rest.";
        }
        finally
        {
            timer.Stop();
            cancel.Dispose();
            cancel = null;
            cleanedUp = true;   // the review must be opened afresh, and this plan is spent
        }
        CleanUpButton.Content = button;
        CleanUpNote.Text = outcome;
        SetKeys();
        WorkEnded?.Invoke(this, EventArgs.Empty);
    }

    void ShowProgress(CleanUpProgress p)
    {
        CleanUpButton.Content = string.Create(CultureInfo.InvariantCulture, $"Cleaning up {Math.Min(p.FilesDone + 1, p.FilesTotal):N0} of {p.FilesTotal:N0}");
        CleanUpNote.Text = p.File;
    }

    void ShowProgress(FinishProgress p)
    {
        CopyButton.Content = string.Create(CultureInfo.InvariantCulture, $"Copying {Math.Min(p.PhotosDone + 1, p.PhotosTotal):N0} of {p.PhotosTotal:N0}");
        CopyNote.Text = $"{p.File} · {Size(p.BytesDone)} of {Size(p.BytesTotal)}";
    }

    /// <summary>The key bar: the questions that can be answered now, then Esc.</summary>
    void SetKeys(string? cancelling = null)
    {
        KeyBar.Children.Clear();
        if (naming)
        {
            KeyBarEntry("Save the name", "Enter");
            KeyBarEntry("Cancel", "Esc");
            return;
        }
        if (cancelling == null)
        {
            if (CopyButton.IsEnabled) KeyBarEntry(plan.Copy.Photos.Count == 0 ? "Finish" : CopyButton.Content.ToString()!, "Enter");
            if (CleanUpButton.IsEnabled) KeyBarEntry(CleanUpButton.Content.ToString()!, "Del");
            if (CanName) KeyBarEntry(plan.Session.Name == null ? "Name the session" : "Rename", "F2");
        }
        KeyBarEntry(cancelling ?? backTo, "Esc");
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

    void AddLine(Panel lines, string label, Inline value)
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
        lines.Children.Add(line);
    }

    Inline Bold(string text) => new Run(text) { FontWeight = FontWeights.SemiBold };
    Inline Secondary(string text) => new Run(text) { Foreground = (Brush)FindResource("TextSecondary") };
    Inline Amber(string text) => new Run(text) { Foreground = (Brush)FindResource("Amber") };
    Inline Mono(string text) => new Run(text) { FontFamily = (FontFamily)FindResource("Mono"), FontSize = 14, Foreground = (Brush)FindResource("TextSecondary") };

    string DriveName() => Shown.DriveName(library.Drives.RootOf(plan.Copy.Subfolder));

    static string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

    static string Photos(int n) => n == 1 ? "1 photo" : $"{N(n)} photos";

    static string Files(int n) => n == 1 ? "1 file" : $"{N(n)} files";

    static string Size(long bytes) => Shown.Size(bytes);

    void KeyBarEntry(string action, params string[] keys)
    {
        var entry = Shown.KeyEntry(this, action, keys);
        entry.Margin = new Thickness(12, 0, 22, 0);
        KeyBar.Children.Add(entry);
    }

    /// <summary>Reports on the working thread; the screen reads the latest value on a timer.</summary>
    sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
