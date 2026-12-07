using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PhotoOrganizer.Core;

namespace PhotoOrganizer.App;

/// <summary>
/// The first-run screen: the Output folder, the drives and folders to scan, and Scan with its progress.
/// Thin: every choice is stored by <see cref="PhotoLibrary"/> as it is made. Nothing is read from the disks here
/// (the drive list is Windows' own drive metadata); the window runs the scan when Scan is pressed.
/// </summary>
public partial class FirstRunView : UserControl
{
    PhotoLibrary? library;

    /// <summary>Folders added on this visit and then unticked: they stay listed until the screen is left.</summary>
    readonly HashSet<string> unticked = new(StringComparer.OrdinalIgnoreCase);

    public FirstRunView() => InitializeComponent();

    /// <summary>Scan was pressed (or Enter): the window runs the scan and calls <see cref="ShowScanning"/>.</summary>
    public event Action? ScanRequested;

    /// <summary>Cancel was pressed on the running scan.</summary>
    public event Action? CancelRequested;

    /// <summary>True when the Output folder is chosen and at least one place is ticked.</summary>
    public bool CanScan => library?.OutputFolder != null && DrivesChosen() > 0;

    /// <summary>Shows the screen for <paramref name="library"/>, idle, with the first control focused.</summary>
    public void Open(PhotoLibrary library)
    {
        this.library = library;
        unticked.Clear();
        Refresh();
        ShowIdle(note: null);
        Dispatcher.BeginInvoke(() => (library.OutputFolder == null ? BrowseButton : (Control)ScanButton).Focus(),
            System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>Shows Scan again, with <paramref name="note"/> under it (such as "the scan was cancelled").</summary>
    public void ShowIdle(string? note)
    {
        IdlePanel.Visibility = Visibility.Visible;
        ScanningPanel.Visibility = Visibility.Collapsed;
        WhereToLook.IsEnabled = BrowseButton.IsEnabled = true;
        IdleNote.Text = note;
        IdleNote.Visibility = note == null ? Visibility.Collapsed : Visibility.Visible;
        if (library != null) Refresh();
    }

    /// <summary>
    /// Puts the progress card in the Scan button's place. The choices are locked while the scan runs: the library
    /// is busy on another thread.
    /// </summary>
    public void ShowScanning()
    {
        IdlePanel.Visibility = Visibility.Collapsed;
        ScanningPanel.Visibility = Visibility.Visible;
        WhereToLook.IsEnabled = BrowseButton.IsEnabled = false;
        FilesFoundText.Text = "0";
        FolderText.Text = "";
        CancelButton.Focus();
    }

    public void ShowProgress(ScanProgress progress)
    {
        FilesFoundText.Text = progress.FilesFound.ToString("N0", CultureInfo.InvariantCulture);
        FolderText.Text = progress.Folder;
    }

    void Refresh()
    {
        var library = this.library!;
        var output = library.OutputFolder;
        OutputFolderText.Text = output ?? "Choose a folder";
        OutputFolderText.Foreground = (System.Windows.Media.Brush)FindResource(output == null ? "TextTertiary" : "Text");
        // The Output folder is chosen once: it can be changed until the first scan, and is only shown after that.
        BrowseButton.Visibility = output == null || library.LastSourceCheck() == null ? Visibility.Visible : Visibility.Collapsed;
        FreeSpaceText.Text = output == null ? ""
            : library.Drives.FreeBytesAt(output) is { } free ? $"{Size(free)} free on {DriveName(library.Drives.RootOf(output))}" : "";

        SkipPanel.Children.Clear();
        foreach (var (folder, label) in new[]
                 {
                     (SkippedFolder.RecycleBin, "Recycle Bin"), (SkippedFolder.Windows, "Windows"),
                     (SkippedFolder.ProgramFiles, "Program Files"), (SkippedFolder.AppData, "AppData"),
                 })
        {
            var box = new CheckBox
            {
                Style = (Style)FindResource("Tick"),
                Content = new TextBlock { Text = label, FontSize = 15, Foreground = (System.Windows.Media.Brush)FindResource("TextSecondary") },
                IsChecked = library.IsSkipped(folder),
                Margin = new Thickness(0, 0, 32, 8),
            };
            box.Click += (_, _) => library.SetSkipped(folder, box.IsChecked == true);
            SkipPanel.Children.Add(box);
        }

        Places.ItemsSource = PlaceRows(library);
        UpdateScanButton();
    }

    /// <summary>
    /// One row per drive, each followed by the folders chosen inside it and the Developed folders in it. A Source on a
    /// drive that is not connected (a card not in the reader) is listed under that drive, so it can still be unticked;
    /// a Developed folder is listed whether ticked or not, so it can always be unmarked.
    /// </summary>
    List<PlaceRow> PlaceRows(PhotoLibrary library)
    {
        var drives = library.Drives;
        var sources = library.ListSources();
        var chosen = sources.Select(s => s.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var developed = library.ListDevelopedFolders().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var listed = drives.List();
        var roots = listed.Select(d => d.Root)
            .Concat(sources.Select(s => drives.RootOf(s.Path)))
            .Concat(unticked.Select(drives.RootOf))
            .Concat(developed.Select(drives.RootOf))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var rows = new List<PlaceRow>();
        foreach (var root in roots)
        {
            var drive = listed.FirstOrDefault(d => string.Equals(d.Root, root, StringComparison.OrdinalIgnoreCase));
            var note = drive == null ? (sources.FirstOrDefault(s => drives.RootOf(s.Path).Equals(root, StringComparison.OrdinalIgnoreCase))?.IsMemoryCard == true
                    ? "memory card · not connected" : "not connected")
                : drive.Kind switch
                {
                    DriveKind.System => WithFree("system drive", drive.FreeBytes),
                    DriveKind.MemoryCard => "memory card · scanned, never cleaned up",
                    _ => WithFree("data drive", drive.FreeBytes),
                };
            rows.Add(new PlaceRow(root, DriveName(root), note, depth: 0, chosen.Contains(root), OnTick));
            foreach (var folder in chosen.Concat(unticked).Concat(developed)
                         .Where(p => !string.Equals(p, root, StringComparison.OrdinalIgnoreCase)
                             && string.Equals(drives.RootOf(p), root, StringComparison.OrdinalIgnoreCase))
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .Order(StringComparer.OrdinalIgnoreCase))
                rows.Add(new PlaceRow(folder, folder, "", depth: 1, chosen.Contains(folder), OnTick)
                {
                    Developed = developed.Contains(folder),
                    DevelopedChanged = row => library.SetDevelopedFolder(row.Path, row.Developed),
                });
        }
        return rows;
    }

    void OnTick(PlaceRow row)
    {
        if (row.Chosen)
        {
            library!.AddSource(row.Path);
            unticked.Remove(row.Path);
        }
        else
        {
            library!.RemoveSource(row.Path);
            if (row.Depth > 0) unticked.Add(row.Path);
        }
        UpdateScanButton();
    }

    /// <summary>How many drives have something ticked: the whole drive or a folder in it.</summary>
    int DrivesChosen() =>
        library == null ? 0 : library.ListSources().Select(s => library.Drives.RootOf(s.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    void UpdateScanButton()
    {
        var count = DrivesChosen();
        ScanButton.Content = count == 1 ? "Scan 1 drive" : $"Scan {count} drives";
        ScanButton.IsEnabled = CanScan;
        ScanHint.Text = library?.OutputFolder == null ? "Choose the output folder first."
            : count == 0 ? "Tick a drive or add a folder to scan."
            : "You can add or remove places later.";
    }

    void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose the output folder: each session becomes one subfolder of it" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        library!.SetOutputFolder(LongPaths.Expand(dialog.FolderName));
        Refresh();
        ScanButton.Focus();
    }

    void OnAddFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder to scan" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var folder = LongPaths.Expand(dialog.FolderName);
        library!.AddSource(folder);
        unticked.Remove(folder);
        Refresh();
    }

    void OnScanClick(object sender, RoutedEventArgs e)
    {
        if (CanScan) ScanRequested?.Invoke();
    }

    void OnCancelClick(object sender, RoutedEventArgs e) => CancelRequested?.Invoke();

    static string WithFree(string kind, long? free) => free is { } bytes ? $"{kind} · {Size(bytes)} free" : kind;

    /// <summary>"D:" for <c>D:\</c>; a folder declared a drive (in tests) keeps its path.</summary>
    static string DriveName(string root) =>
        root.Length == 3 && root[1] == ':' ? root[..2] : Path.TrimEndingDirectorySeparator(root);

    /// <summary>Sizes as Explorer shows them: 1 GB is 1024³ bytes.</summary>
    static string Size(long bytes)
    {
        const double GB = 1024d * 1024 * 1024;
        return bytes >= 10 * GB ? string.Create(CultureInfo.InvariantCulture, $"{bytes / GB:N0} GB")
            : bytes >= GB ? string.Create(CultureInfo.InvariantCulture, $"{bytes / GB:N1} GB")
            : string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024d * 1024):N0} MB");
    }

    /// <summary>
    /// A row of "Where to look". Ticking it makes its path a Source; unticking stops scanning it. A folder row (not a
    /// drive) can also be marked as a Developed folder.
    /// </summary>
    public sealed class PlaceRow(string path, string pathText, string note, int depth, bool chosen, Action<PlaceRow> changed)
    {
        public string Path { get; } = path;
        public string PathText { get; } = pathText;
        public string Note { get; } = note;
        public int Depth { get; } = depth;
        public Thickness Indent => new(24 + 44 * Depth, 0, 24, 0);

        /// <summary>Called when the photographer marks or unmarks the folder. Only folder rows have one.</summary>
        public Action<PlaceRow>? DevelopedChanged { get; init; }

        public Visibility DevelopedToggleVisibility => DevelopedChanged == null ? Visibility.Collapsed : Visibility.Visible;

        bool developed;

        /// <summary>True when the folder is marked as a Developed folder.</summary>
        public bool Developed
        {
            get => developed;
            set
            {
                if (developed == value) return;
                developed = value;
                DevelopedChanged?.Invoke(this);
            }
        }

        public bool Chosen
        {
            get => chosen;
            set
            {
                if (chosen == value) return;
                chosen = value;
                changed(this);
            }
        }
    }
}
