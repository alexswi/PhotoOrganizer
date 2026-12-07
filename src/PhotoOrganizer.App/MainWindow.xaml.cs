using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using PhotoOrganizer.App.Review;
using PhotoOrganizer.Core;

namespace PhotoOrganizer.App;

/// <summary>
/// The one borderless window, showing the Session list. Thin: every decision is made by <see cref="PhotoLibrary"/>.
/// </summary>
public partial class MainWindow : Window
{
    readonly PhotoLibrary library;
    readonly string? folderToScan;

    sealed record SessionRow(SessionSummary Session, string DateText, string CountText);

    internal MainWindow(PhotoLibrary library, string? folderToScan)
    {
        this.library = library;
        this.folderToScan = folderToScan;
        InitializeComponent();
        SourceInitialized += (_, _) => Monitors.Fill(this, library.LastMonitor);
        Closing += (_, _) => RememberMonitor();
        Loaded += async (_, _) =>
        {
            Activate();
            await StartAsync();
        };
        KeyDown += OnKey;   // bubbling, so a later screen can take Esc first
        KeyBarEntry("Choose a session", "↑", "↓");
        KeyBarEntry("Review", "Enter");
        KeyBarEntry("Quit", "Esc");
    }

    async Task StartAsync()
    {
        if (library.IsEmpty)
        {
            // Stopgap until the first-run screen (#4): ask for one folder.
            var folder = folderToScan ?? AskForFolder();
            if (folder == null)
            {
                ShowStatus("No folder was chosen. Start the app again to choose one.");
                return;
            }
            ShowStatus($"Scanning {folder} …");
            try
            {
                var result = await InBackground(() => library.Scan(folder));
                if (result.Unreadable.Count > 0)
                    MessageBox.Show(this, $"{result.Unreadable.Count} CR3 files could not be read and were left out.", "Scan finished");
            }
            catch (Exception ex)
            {
                ShowStatus($"The scan of {folder} failed: {ex.Message}");
                return;
            }
        }
        else
        {
            // Re-check every known Source once, then show the list. Nothing watches the disk afterwards.
            ShowStatus("Checking sources …");
            try
            {
                await InBackground(() => library.RecheckSources());
            }
            catch (Exception ex)
            {
                checkFailure = ex.Message;
            }
        }
        ShowSessions();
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
        if (check.NewFiles > check.NewPhotos)
            findings.Add(new Run(Count(check.NewFiles - check.NewPhotos, "new copy of a photo already listed", "new copies of photos already listed")));
        if (check.FilesGone > 0)
            findings.Add(new Run(Count(check.FilesGone, "file gone", "files gone")));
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

    bool libraryBusy;

    /// <summary>Runs long library work off the screen thread. The library takes one caller at a time, so nothing else touches it meanwhile.</summary>
    async Task<T> InBackground<T>(Func<T> work)
    {
        libraryBusy = true;
        try { return await Task.Run(work); }
        finally { libraryBusy = false; }
    }

    /// <summary>Remembers the monitor the window is on, unless a scan is still running (closing mid-scan forgets it).</summary>
    void RememberMonitor()
    {
        if (!libraryBusy && Monitors.Current(this) is { } monitor) library.LastMonitor = monitor;
    }

    string? AskForFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder of CR3 files to scan" };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }

    void ShowSessions()
    {
        var sessions = library.ListSessions();
        var totals = library.Totals();
        Summary.Text = $"{Count(totals.Photos, "photo", "photos")} in {Count(totals.Sessions, "session", "sessions")} shown"
            + $" · {Count(totals.DuplicatesHidden, "duplicate", "duplicates")} hidden";
        ShowLastCheck();
        SessionList.ItemsSource = sessions.Select(s => new SessionRow(s,
            s.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            s.PhotoCount == 1 ? "1 photo" : string.Create(CultureInfo.InvariantCulture, $"{s.PhotoCount:N0} photos"))).ToList();
        if (sessions.Count == 0)
        {
            ShowStatus("No CR3 files were found.");
            return;
        }
        Status.Visibility = Visibility.Collapsed;
        SessionList.Visibility = Visibility.Visible;
        SessionList.SelectedIndex = 0;
        SessionList.UpdateLayout();
        (SessionList.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
    }

    void ShowStatus(string text)
    {
        Status.Text = text;
        Status.Visibility = Visibility.Visible;
        SessionList.Visibility = Visibility.Collapsed;
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && SessionList.SelectedItem is SessionRow row)
        {
            OpenReview(row.Session);
            e.Handled = true;
        }
    }

    /// <summary>Opens the review of a Session over the list. Esc in the review comes back to the list as it was.</summary>
    void OpenReview(SessionSummary session)
    {
        var review = new ReviewScreen(library.OpenReview(session.Id));
        review.Closed += (_, _) =>
        {
            ScreenOnTop.Content = null;
            ScreenOnTop.Visibility = Visibility.Collapsed;
            (SessionList.ItemContainerGenerator.ContainerFromItem(SessionList.SelectedItem) as ListBoxItem)?.Focus();
        };
        ScreenOnTop.Content = review;
        ScreenOnTop.Visibility = Visibility.Visible;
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
            Foreground = (System.Windows.Media.Brush)FindResource("TextSecondary"),
        });
        KeyBar.Children.Add(entry);
    }
}
