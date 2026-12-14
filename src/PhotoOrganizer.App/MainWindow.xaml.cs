using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using PhotoOrganizer.App.Finish;
using PhotoOrganizer.App.Review;
using PhotoOrganizer.App.Sessions;
using PhotoOrganizer.Core;

namespace PhotoOrganizer.App;

/// <summary>
/// The one borderless window, showing the Session list. Thin: every decision is made by <see cref="PhotoLibrary"/>.
/// </summary>
public partial class MainWindow : Window
{
    readonly PhotoLibrary library;

    /// <summary>How many thumbnails a row of the Session list shows.</summary>
    const int ThumbnailsPerRow = 4;

    readonly ListThumbnails thumbnails = new();

    /// <summary>The row whose name is being edited (F2), or null. While it is set the window answers no key of its own.</summary>
    SessionRow? renaming;

    internal MainWindow(PhotoLibrary library)
    {
        this.library = library;
        InitializeComponent();
        SourceInitialized += (_, _) => filledMonitor = Monitors.Fill(this, library.LastMonitor);
        LocationChanged += (_, _) => FollowMonitor();
        Closing += (_, _) => RememberMonitor();
        Loaded += async (_, _) =>
        {
            Activate();
            await StartAsync();
        };
        KeyDown += OnKey;   // bubbling, so a later screen can take Esc first
        FirstRun.ScanRequested += () => _ = ScanAsync();
        FirstRun.CancelRequested += () => scan?.Cancel();
        detailDelay = new System.Windows.Threading.DispatcherTimer { Interval = DetailDelay };
        detailDelay.Tick += (_, _) => RefreshDetail();
        SessionList.SelectionChanged += (_, _) =>
        {
            detailDelay.Stop();
            detailDelay.Start();
        };
        SizeChanged += (_, _) => ShowDetailColumn();
        Closed += (_, _) => detailDelay.Stop();   // no read of the library once it is closed
    }

    /// <summary>
    /// How long the selection must rest before the detail pane follows it, so a held arrow key moves through the list
    /// as fast as without the pane; only the Session the photographer stops on is read.
    /// </summary>
    static readonly TimeSpan DetailDelay = TimeSpan.FromMilliseconds(120);

    readonly System.Windows.Threading.DispatcherTimer detailDelay;

    /// <summary>The list's own width (the mock's), and the least it keeps beside the pane so a row's name and counts still show.</summary>
    const double ListWidth = 1640, ListLeast = 1500;

    /// <summary>The least room the detail pane is drawn in; with less, there is no pane and the list is as it was without it.</summary>
    const double DetailLeast = 720;

    /// <summary>
    /// Shows the detail pane beside the list where there is room for both: the list keeps its width (at least
    /// <see cref="ListLeast"/>) and the pane takes the rest. On a narrower window (a 16:9 monitor at 100%) there is no
    /// pane and the list is exactly as it was without one. It is shown only while the list is.
    /// </summary>
    void ShowDetailColumn()
    {
        double room = ActualWidth - ListLeast;
        bool show = SessionList.Visibility == Visibility.Visible && room >= DetailLeast;
        DetailColumnWidth.Width = new GridLength(show ? Math.Max(DetailLeast, ActualWidth - ListWidth) : 0);
        if (show == (DetailColumn.Visibility == Visibility.Visible)) return;
        DetailColumn.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) RefreshDetail();
        else DetailPane.Clear();
    }

    /// <summary>
    /// Shows the selected Session in the detail pane. Not while the library is busy on another thread (a scan, a copy)
    /// or a screen covers the list: the list is filled again when that ends, and the pane follows.
    /// </summary>
    void RefreshDetail()
    {
        detailDelay.Stop();
        if (DetailColumn.Visibility != Visibility.Visible) return;
        if (scan != null || finishing is { IsWorking: true } || ScreenOnTop.Visibility == Visibility.Visible) return;
        if (SessionList.SelectedItem is not SessionRow row)
        {
            DetailPane.Clear();
            return;
        }
        try
        {
            DetailPane.Show(library.DetailOf(row.Session.Id), thumbnails);
        }
        catch (KeyNotFoundException)
        {
            DetailPane.Clear();   // the Session has gone since the list was filled
        }
    }

    async Task StartAsync()
    {
        // With no Output folder or no Source yet, the first run: nothing is read from the disks until Scan is pressed.
        if (library.OutputFolder == null || library.IsEmpty)
        {
            ShowFirstRun();
            return;
        }
        // Re-check every known Source once, then show the list. Nothing watches the disk afterwards.
        OutputFolderPath.Text = library.OutputFolder;
        ShowStatus("Checking sources …");
        await ScanAsync();
    }

    /// <summary>The scan running now, if any. While it runs the library is busy on another thread: no other call is made.</summary>
    RunningScan? scan;

    /// <summary>Set when the window was asked to close during a scan: it closes once the cancelled scan has stopped.</summary>
    bool closeWhenScanEnds;

    /// <summary>
    /// Scans the Sources (the Scan button, and the re-check on start). Started from the first-run screen, its progress
    /// takes the place of that screen's Scan button; started from the Session list, it takes the place of the header's
    /// Scan button while the list waits. The Session list is shown when the scan ends.
    /// </summary>
    async Task ScanAsync()
    {
        if (scan != null) return;
        bool fromFirstRun = FirstRun.Visibility == Visibility.Visible;
        if (fromFirstRun)
            FirstRun.ShowScanning();
        else
        {
            ShowStatus("Scanning the sources …");
            SourcesChecked.Visibility = ScanButton.Visibility = Visibility.Collapsed;
            HeaderScanning.Visibility = Visibility.Visible;
            HeaderScanText.Text = "Starting …";
        }
        SetKeyBar(("Cancel the scan", ["Esc"]));

        scan = RunningScan.Start(library, p =>
        {
            if (fromFirstRun) FirstRun.ShowProgress(p);
            else HeaderScanText.Text = string.Create(CultureInfo.InvariantCulture, $"{p.FilesFound:N0} raw files found · Reading {p.Folder}");
        });
        string? failure = null;
        try
        {
            await scan.Finished;
        }
        catch (Exception ex)
        {
            failure = ex.Message;
        }
        bool cancelled = scan.IsCancelled;
        scan = null;
        SourcesChecked.Visibility = ScanButton.Visibility = Visibility.Visible;
        HeaderScanning.Visibility = Visibility.Collapsed;
        if (closeWhenScanEnds)
        {
            Close();
            return;
        }

        if (fromFirstRun && (cancelled || failure != null))
        {
            FirstRun.ShowIdle(cancelled
                ? "The scan was cancelled. What it found so far is kept; Scan again to find the rest."
                : $"The scan failed: {failure}");
            ShowFirstRunKeys();
            return;
        }
        checkFailure = failure;
        ShowSessionList();
    }

    void ShowFirstRun()
    {
        FirstRun.Visibility = Visibility.Visible;
        FirstRun.Open(library);
        ShowFirstRunKeys();
    }

    void ShowSessionList()
    {
        FirstRun.Visibility = Visibility.Collapsed;
        OutputFolderPath.Text = library.OutputFolder;
        ShowSessionListKeys();
        ShowSessions();
    }

    void ShowSessionListKeys() =>
        SetKeyBar(("Review", ["Enter"]), ("Rename", ["F2"]), ("Merge with the session below", ["M"]), ("Finish", ["F10"]),
            ("Choose a session", ["↑", "↓"]), ("Scan", ["S"]), ("Where to look", ["W"]), ("Quit", ["Esc"]));

    void ShowFirstRunKeys()
    {
        bool canGoBack = library.OutputFolder != null && !library.IsEmpty;
        SetKeyBar(("Next choice", ["Tab"]), ("Tick, untick or mark developed", ["Space"]), ("Scan", ["Enter"]),
            (canGoBack ? "Back to the sessions" : "Quit", ["Esc"]));
    }

    void OnScanClick(object sender, RoutedEventArgs e) => _ = ScanAsync();

    void OnCancelScanClick(object sender, RoutedEventArgs e) => scan?.Cancel();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (finishing is { IsWorking: true })
        {
            // The library is in use on the copying or cleaning-up thread: stop it first, then close.
            closeWhenCopyEnds = true;
            finishing.CancelWork();
            e.Cancel = true;
        }
        else if (scan != null)
        {
            // The library is in use on the scanning thread: stop the scan first, then close.
            closeWhenScanEnds = true;
            scan.Cancel();
            e.Cancel = true;
        }
        base.OnClosing(e);
    }

    /// <summary>Set when the re-check on start failed; the list is shown anyway, from the database.</summary>
    string? checkFailure;

    /// <summary>The right of the header: "Sources checked today at 09:12 · 14 new photos · G:\DCIM not connected".</summary>
    void ShowLastCheck()
    {
        SourcesChecked.Inlines.Clear();
        if (checkFailure != null)
        {
            SourcesChecked.Inlines.Add(new Run($"The sources could not be checked: {checkFailure}") { Foreground = (Brush)FindResource("Amber") });
            return;
        }
        var check = library.LastSourceCheck();
        if (check == null) return;

        SourcesChecked.Inlines.Add(new Run($"Sources checked {WhenText(check.CheckedAtUtc.ToLocalTime(), DateTime.Now)}"));
        var findings = new List<Run>();
        if (check.NewPhotos > 0)
            findings.Add(new Run(Count(check.NewPhotos, "new photo", "new photos")) { Foreground = (Brush)FindResource("Amber") });
        if (check.NewCopies > check.NewPhotos)
            findings.Add(new Run(Count(check.NewCopies - check.NewPhotos, "new copy of a photo already listed", "new copies of photos already listed")));
        if (check.CopiesGone > 0)
            findings.Add(new Run(Count(check.CopiesGone, "file gone", "files gone")));
        if (check.UnreadableFiles > 0)
            findings.Add(new Run(Count(check.UnreadableFiles, "file could not be read", "files could not be read")));
        foreach (var source in check.NotConnected)
            findings.Add(new Run($"{source.Path} not connected"));
        if (findings.Count == 0)
            findings.Add(new Run("nothing new"));
        foreach (var finding in findings)
        {
            SourcesChecked.Inlines.Add(new Run(" · "));
            SourcesChecked.Inlines.Add(finding);
        }
    }

    static string WhenText(DateTime at, DateTime now)
    {
        var time = at.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (at.Date == now.Date) return $"today at {time}";
        if (at.Date == now.Date.AddDays(-1)) return $"yesterday at {time}";
        return $"on {at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} at {time}";
    }

    static string Count(int n, string one, string many) =>
        n == 1 ? $"1 {one}" : string.Create(CultureInfo.InvariantCulture, $"{n:N0} {many}");

    /// <summary>The device name of the monitor the window was last made to fill, or null before the first fill.</summary>
    string? filledMonitor;

    /// <summary>
    /// The window has no title bar, so the photographer moves it with Win+Shift+Left or Right. When that lands it on
    /// another monitor, it fills that monitor at once; the review then picks that monitor's layout as its size changes.
    /// Waits until Windows has finished the move (and any change of display scaling that comes with it).
    /// </summary>
    void FollowMonitor()
    {
        if (filledMonitor == null) return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            if (Monitors.Current(this) is { } now && now != filledMonitor)
                filledMonitor = Monitors.Fill(this, now);
        });
    }

    /// <summary>
    /// Remembers the monitor the window is on. Not while a scan is running: the library is busy on the scanning thread
    /// (closing then cancels the scan and closes again once it has stopped).
    /// </summary>
    void RememberMonitor()
    {
        if (scan == null && finishing is not { IsWorking: true } && Monitors.Current(this) is { } monitor) library.LastMonitor = monitor;
    }

    /// <summary>Fills the Session list and selects <paramref name="select"/>, or the first row.</summary>
    void ShowSessions(long? select = null)
    {
        var sessions = library.ListSessions();
        var totals = library.Totals();
        Summary.Text = $"{Count(totals.Photos, "photo", "photos")} in {Count(totals.Sessions, "session", "sessions")} shown"
            + $" · {Count(totals.DuplicatesHidden, "duplicate", "duplicates")} hidden";
        ShowLastCheck();
        renaming = null;
        // The thumbnails' Photos are read from the library here, on the screen thread; only their images load later, off it.
        var rowThumbnails = library.ListThumbnails(ThumbnailsPerRow);
        // Read from the library only (no file is opened), so asked on every refresh: after a review, a Finish, a Clean-up or a scan.
        var states = library.SessionStates();
        SessionList.ItemsSource = sessions
            .Select(s => new SessionRow(s, states.GetValueOrDefault(s.Id), rowThumbnails.GetValueOrDefault(s.Id) ?? []))
            .ToList();
        if (sessions.Count == 0)
        {
            ShowStatus("No CR3 files were found.");
            return;
        }
        Status.Visibility = Visibility.Collapsed;
        SessionList.Visibility = Visibility.Visible;
        ShowDetailColumn();
        var selected = Math.Max(0, sessions.ToList().FindIndex(s => s.Id == select));
        SessionList.SelectedIndex = selected;
        SessionList.UpdateLayout();
        SessionList.ScrollIntoView(SessionList.SelectedItem);
        (SessionList.ItemContainerGenerator.ContainerFromIndex(selected) as ListBoxItem)?.Focus();
    }

    void ShowStatus(string text)
    {
        Status.Text = text;
        Status.Visibility = Visibility.Visible;
        SessionList.Visibility = Visibility.Collapsed;
        ShowDetailColumn();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (scan != null)
        {
            // While a scan runs, Esc cancels it and nothing else answers.
            if (e.Key == Key.Escape) scan.Cancel();
            e.Handled = true;
            return;
        }
        if (FirstRun.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape)
            {
                if (library.OutputFolder != null && !library.IsEmpty) ShowSessionList();
                else Close();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && FirstRun.CanScan)
            {
                _ = ScanAsync();
                e.Handled = true;
            }
            return;
        }
        // While a name is typed, every key belongs to the name box (S, W and M are letters of a name).
        if (renaming != null) return;
        // A held key acts once: a held M must not merge one Session after another, and the repeat of the Enter or Esc
        // that closed the name box must not open a review or quit. (Up and Down are the list's own and still repeat.)
        if (e.IsRepeat) return;
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        // A screen on top (review, Finish) takes its own keys; one that reaches here must not move the list or quit.
        if (ScreenOnTop.Visibility == Visibility.Visible) return;
        switch (e.Key)
        {
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
            case Key.S:
                _ = ScanAsync();
                e.Handled = true;
                break;
            case Key.W:
                ShowFirstRun();
                e.Handled = true;
                break;
            case Key.Enter when SessionList.SelectedItem is SessionRow row:
                OpenReview(row.Session);
                e.Handled = true;
                break;
            // F10 arrives as Key.System; handled, so Windows does not enter menu mode.
            case Key.System when e.SystemKey == Key.F10:
                if (SessionList.SelectedItem is SessionRow selected) OpenFinish(selected.Session, fromReview: null);
                e.Handled = true;
                break;
            case Key.F2 when SessionList.SelectedItem is SessionRow row:
                StartRename(row);
                e.Handled = true;
                break;
            case Key.M when SessionList.SelectedItem is SessionRow row:
                if (library.MergeWithSessionBelow(row.Session.Id) is { } merged) ShowSessions(select: merged.Id);
                e.Handled = true;
                break;
        }
    }

    /// <summary>Replaces the key bar with these entries: what the key does, then its key caps.</summary>
    void SetKeyBar(params (string Action, string[] Keys)[] entries)
    {
        KeyBar.Children.Clear();
        foreach (var (action, keys) in entries) KeyBarEntry(action, keys);
    }

    /// <summary>Opens the review of a Session over the list. Esc in the review comes back to the list as it was.</summary>
    /// <param name="loupe">The loupe of the review this one replaces, so its spot and zoom carry on.</param>
    void OpenReview(SessionSummary session, Core.Review.Loupe? loupe = null)
    {
        var state = library.OpenReview(session.Id);
        if (loupe != null) state.Loupe.CarryOver(loupe);
        var review = new ReviewScreen(state);
        review.Closed += (_, _) =>
        {
            ScreenOnTop.Content = null;
            ScreenOnTop.Visibility = Visibility.Collapsed;
            // Fill the list again so the row shows the decisions just made.
            ShowSessions(select: session.Id);
        };
        review.SplitRequested += (_, photoId) => Split(review, session, photoId);
        review.FinishRequested += (_, _) => OpenFinish(session, fromReview: review);
        ScreenOnTop.Content = review;
        ScreenOnTop.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// The split key of the review: cuts the Session at the Photo shown, refreshes the list underneath (the new Session
    /// selected) and carries on reviewing the new Session, on that same Photo. On the first Photo nothing happens.
    /// </summary>
    void Split(ReviewScreen review, SessionSummary session, long photoId)
    {
        if (library.SplitSession(session.Id, photoId) is not { } newSession) return;
        review.StopImages();
        ShowSessions(select: newSession.Id);
        OpenReview(newSession, review.Loupe);
    }

    /// <summary>The Finish summary on screen, if any.</summary>
    FinishScreen? finishing;

    /// <summary>Set when the window was asked to close during a copy or Clean-up: it closes once that has stopped.</summary>
    bool closeWhenCopyEnds;

    /// <summary>
    /// F10: shows the Finish summary of a Session over the list (or over its review). Esc comes back to where F10 was
    /// pressed: the same review if nothing was copied, cleaned up or renamed, a review opened afresh if something was
    /// (copied Photos change what the review allows, removed files its Copies, a new name its bar), or the list, refreshed.
    /// </summary>
    void OpenFinish(SessionSummary session, ReviewScreen? fromReview)
    {
        Core.Finish.FinishPlan plan;
        try
        {
            plan = library.PlanFinish(session.Id);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or KeyNotFoundException)
        {
            MessageBox.Show(this, $"Finish could not work out what to copy: {ex.Message}", "PhotoOrganizer");
            return;
        }
        var screen = new FinishScreen(library, plan, fromReview != null ? "Back to the review" : "Back to the sessions");
        finishing = screen;
        screen.WorkEnded += (_, _) => { if (closeWhenCopyEnds) Close(); };
        screen.Closed += (_, changed) =>
        {
            finishing = null;
            ScreenOnTop.Content = null;
            ScreenOnTop.Visibility = Visibility.Collapsed;
            ShowSessions(select: session.Id);
            if (fromReview == null) return;
            if (!changed)
            {
                ScreenOnTop.Content = fromReview;
                ScreenOnTop.Visibility = Visibility.Visible;
                return;
            }
            fromReview.StopImages();
            if (library.ListSessions().FirstOrDefault(s => s.Id == session.Id) is { } again) OpenReview(again, fromReview.Loupe);
        };
        ScreenOnTop.Content = screen;
        ScreenOnTop.Visibility = Visibility.Visible;
    }

    /// <summary>A row came on screen (the list is virtualized): its thumbnails start loading.</summary>
    void OnRowLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SessionRow row }) thumbnails.Load(row);
    }

    /// <summary>F2: opens the name box on the row, with the current name selected.</summary>
    void StartRename(SessionRow row)
    {
        if (SessionList.ItemContainerGenerator.ContainerFromItem(row) is not ListBoxItem container) return;
        renaming = row;
        row.StartRename();
        container.UpdateLayout();
        if (FindChild<TextBox>(container, "RenameBox") is { } box)
        {
            box.Focus();
            box.SelectAll();
        }
        SetKeyBar(("Save the name", ["Enter"]), ("Cancel", ["Esc"]));
    }

    /// <summary>
    /// Keys in the name box. Enter saves a name a folder can carry (or says why not and stays open), Esc cancels.
    /// Keys that would move through the list are kept in the box; letters are left to it to type.
    /// </summary>
    void OnRenameKey(object sender, KeyEventArgs e)
    {
        if (renaming is not { } row) return;
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                if (row.RenameChangesNothing)
                {
                    StopRename();
                    return;
                }
                if (Core.Sessions.SessionName.Problem(row.RenameText) is { } problem)
                {
                    row.RenameProblem = problem;
                    return;
                }
                library.RenameSession(row.Session.Id, row.RenameText);
                ShowSessionListKeys();
                ShowSessions(select: row.Session.Id);
                break;
            case Key.Escape:
                e.Handled = true;
                StopRename();
                break;
            case Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Tab:
                e.Handled = true;
                break;
        }
    }

    /// <summary>Clicking elsewhere while naming cancels the rename.</summary>
    void OnRenameLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (renaming != null) StopRename();
    }

    void StopRename()
    {
        if (renaming is not { } row) return;
        renaming = null;
        row.StopRename();
        ShowSessionListKeys();
        (SessionList.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
    }

    static T? FindChild<T>(DependencyObject parent, string name) where T : FrameworkElement
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found && found.Name == name) return found;
            if (FindChild<T>(child, name) is { } deeper) return deeper;
        }
        return null;
    }

    void KeyBarEntry(string action, params string[] keys)
    {
        var entry = Shown.KeyEntry(this, action, keys);
        entry.Margin = new Thickness(12, 0, 22, 0);
        KeyBar.Children.Add(entry);
    }
}
