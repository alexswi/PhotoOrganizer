using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
        Closing += (_, _) => library.LastMonitor = Monitors.Current(this) ?? library.LastMonitor;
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
                var result = await Task.Run(() => library.Scan(folder));
                if (result.Unreadable.Count > 0)
                    MessageBox.Show(this, $"{result.Unreadable.Count} CR3 files could not be read and were left out.", "Scan finished");
            }
            catch (Exception ex)
            {
                ShowStatus($"The scan of {folder} failed: {ex.Message}");
                return;
            }
        }
        ShowSessions();
    }

    string? AskForFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder of CR3 files to scan" };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }

    void ShowSessions()
    {
        var sessions = library.ListSessions();
        Summary.Text = string.Create(CultureInfo.InvariantCulture, $"{sessions.Sum(s => s.PhotoCount):N0} photos in {sessions.Count:N0} sessions");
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
