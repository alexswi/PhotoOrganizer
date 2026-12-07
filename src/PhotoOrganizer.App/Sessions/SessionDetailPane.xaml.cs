using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Core.Sessions;

namespace PhotoOrganizer.App.Sessions;

/// <summary>
/// Draws a <see cref="SessionDetail"/> worked out by the library. Thin: it only lays out text and thumbnails, which load
/// off the screen thread through the list's own thumbnail cache.
/// </summary>
public partial class SessionDetailPane : UserControl
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    const double TileWidth = 196, TileHeight = 131, TileGap = 8, GroupGap = 28;

    /// <summary>Tiles side by side in a group: the Sequence where the review stopped gets the most room.</summary>
    const int ColumnsHere = 3, ColumnsBeside = 2;

    /// <summary>Rows of tiles at most; a longer Sequence shows the part nearest the stop, and how many more it has.</summary>
    const int MaxRows = 2;

    /// <summary>
    /// Narrower than this (display scaling, a smaller monitor), the pane stacks what the mock puts side by side: the
    /// "Becomes" line goes under the name and the folder paths get a narrower column.
    /// </summary>
    const double NarrowBelow = 1400;

    bool narrow;
    (SessionDetail Detail, ListThumbnails Thumbnails)? shown;

    public SessionDetailPane()
    {
        InitializeComponent();
        SizeChanged += (_, _) =>
        {
            if ((ActualWidth < NarrowBelow) != narrow && shown is { } now) Show(now.Detail, now.Thumbnails);
        };
    }

    /// <summary>Shows nothing (no Session selected, or the list is not shown).</summary>
    public void Clear()
    {
        Body.Visibility = Visibility.Hidden;
        shown = null;
    }

    /// <summary>Shows <paramref name="detail"/>; its thumbnails are read through <paramref name="thumbnails"/>.</summary>
    internal void Show(SessionDetail detail, ListThumbnails thumbnails)
    {
        shown = (detail, thumbnails);
        narrow = ActualWidth < NarrowBelow;
        DockPanel.SetDock(BecomesLine, narrow ? Dock.Bottom : Dock.Right);
        BecomesLine.HorizontalAlignment = HorizontalAlignment.Left;
        BecomesLine.Margin = narrow ? new Thickness(0, 12, 0, 0) : new Thickness(28, 0, 0, 8);
        var session = detail.Session;
        DateLine.Text = DateText(session.FirstCapture, session.LastCapture);
        NameLine.Text = session.Name ?? "Not named yet";
        NameLine.Foreground = Brush(session.Name == null ? "TextTertiary" : "Text");
        NameLine.FontWeight = session.Name == null ? FontWeights.Medium : FontWeights.SemiBold;
        BecomesLine.Visibility = detail.Becomes == null ? Visibility.Collapsed : Visibility.Visible;
        BecomesPath.Text = PathText(detail.Becomes ?? "", 60);

        Totals.Children.Clear();
        AddTotal(session.PhotoCount, session.PhotoCount == 1 ? "photo" : "photos", null);
        AddTotal(detail.SequenceCount, detail.SequenceCount == 1 ? "sequence" : "sequences", null);
        AddTotal(session.Counts.Kept, "kept", "Kept");
        AddTotal(session.Counts.Rejected, "rejected", "RejectedText");
        AddTotal(session.Counts.Undecided, "undecided", null);

        StoppedHeading.Text = detail.Stopped.PhotoId == null ? "Where it starts · not opened yet" : "Where you stopped";
        Stopped.Children.Clear();
        var slots = new List<ThumbnailSlot>();
        foreach (var sequence in detail.Stopped.Sequences)
            Stopped.Children.Add(Group(sequence, detail.Stopped, slots));
        thumbnails.Load(slots);

        Files.Children.Clear();
        foreach (var folder in detail.Folders) Files.Children.Add(FileRow(folder.Path, FolderNote(folder), dim: folder.NotConnected));
        if (detail.PhotosWithNoCopy > 0)
            Files.Children.Add(FileRow("", detail.PhotosWithNoCopy == 1
                ? "1 photo has no file left anywhere"
                : string.Format(English, "{0:N0} photos have no file left anywhere", detail.PhotosWithNoCopy), dim: true));

        Body.Visibility = Visibility.Visible;
    }

    /// <summary>"2025-08-12 · Tuesday · 06:14 to 19:02", or "… 06:14 to Tuesday 08-05 19:02" over several days.</summary>
    static string DateText(DateTime first, DateTime last)
    {
        var start = first.ToString("yyyy-MM-dd · dddd · HH:mm", English);
        var end = last.Date == first.Date ? last.ToString("HH:mm", English)
            : last.ToString(last.Year == first.Year ? "dddd MM-dd HH:mm" : "dddd yyyy-MM-dd HH:mm", English);
        return $"{start} to {end}";
    }

    void AddTotal(int number, string label, string? numberBrush) =>
        Totals.Children.Add(new Border
        {
            Margin = new Thickness(8, 0, 8, 0),
            Padding = new Thickness(20),
            CornerRadius = new CornerRadius(10),
            Background = Brush("PanelRaised"),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = number.ToString("N0", English), FontSize = 34, FontWeight = FontWeights.SemiBold,
                        Foreground = Brush(numberBrush ?? "Text"),
                    },
                    new TextBlock { Text = label, Foreground = Brush("TextTertiary"), Margin = new Thickness(0, 6, 0, 0) },
                },
            },
        });

    /// <summary>One Sequence: "Sequence 432 · 8 photos · you are here", then its thumbnails with their marks.</summary>
    FrameworkElement Group(DetailSequence sequence, WhereStopped stopped, List<ThumbnailSlot> slots)
    {
        // A narrow pane gives each group one column less, so the tiles shrink less to fit.
        int columns = (sequence.HoldsStop ? ColumnsHere : ColumnsBeside) - (narrow ? 1 : 0);
        int room = columns * MaxRows;
        var shown = Visible(sequence, stopped, room);
        var label = string.Format(English, "Sequence {0:N0} · {1}", sequence.Number,
            sequence.Photos.Count == 1 ? "1 photo" : string.Format(English, "{0:N0} photos", sequence.Photos.Count));
        if (sequence.HoldsStop) label += " · you are here";

        // Only as wide as the tiles it has, so the groups take as little room as they can.
        var tiles = new WrapPanel { Width = Math.Min(columns, shown.Count) * (TileWidth + TileGap), HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var photo in shown)
        {
            var slot = new ThumbnailSlot(photo.Photo);
            slots.Add(slot);
            tiles.Children.Add(Tile(photo, slot));
        }
        var group = new StackPanel { Margin = new Thickness(0, 0, GroupGap, 0) };
        group.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = Brush("TextTertiary"), Margin = new Thickness(0, 0, 0, 8) });
        group.Children.Add(tiles);
        if (shown.Count < sequence.Photos.Count)
            group.Children.Add(new TextBlock
            {
                Text = string.Format(English, "and {0:N0} more", sequence.Photos.Count - shown.Count),
                FontSize = 13, Foreground = Brush("TextTertiary"),
            });
        return group;
    }

    /// <summary>
    /// The Photos of a Sequence that fit in <paramref name="room"/> tiles: around the stop in the Sequence holding it,
    /// the end of the one before (nearest the stop), the start of any other.
    /// </summary>
    static IReadOnlyList<DetailPhoto> Visible(DetailSequence sequence, WhereStopped stopped, int room)
    {
        var photos = sequence.Photos;
        if (photos.Count <= room) return photos;
        int start = 0;
        int here = sequence.HoldsStop && stopped.PhotoId is { } id ? photos.ToList().FindIndex(p => p.Photo.Id == id) : -1;
        if (here >= 0) start = Math.Clamp(here - room / 2, 0, photos.Count - room);
        else if (stopped.Sequences.FirstOrDefault(s => s.HoldsStop) is { } holding && sequence.Number < holding.Number)
            start = photos.Count - room;
        return photos.Skip(start).Take(room).ToList();
    }

    /// <summary>A thumbnail with its mark: a green dot for Kept (and a "Copied" chip once in the Output folder), a red dot and a dimmed picture for Rejected.</summary>
    FrameworkElement Tile(DetailPhoto photo, ThumbnailSlot slot)
    {
        var picture = new ImageBrush { Stretch = Stretch.UniformToFill };
        BindingOperations.SetBinding(picture, ImageBrush.ImageSourceProperty, new Binding(nameof(ThumbnailSlot.Image)) { Source = slot });
        var tile = new Grid
        {
            Width = TileWidth, Height = TileHeight, Margin = new Thickness(0, 0, TileGap, TileGap),
            Children =
            {
                new Rectangle { RadiusX = 4, RadiusY = 4, Fill = Brush("PhotoBackdrop") },
                new Rectangle { RadiusX = 4, RadiusY = 4, Fill = picture, Opacity = photo.Decision == Decision.Rejected ? 0.35 : 1 },
            },
        };
        if (photo.Decision != Decision.Undecided)
            tile.Children.Add(new Ellipse
            {
                Width = 14, Height = 14, Margin = new Thickness(6),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Fill = Brush(photo.Decision == Decision.Kept ? "Kept" : "RejectedFill"),
            });
        if (photo.IsCopied)
            tile.Children.Add(new Border
            {
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(6), Padding = new Thickness(6, 2, 6, 2), CornerRadius = new CornerRadius(4),
                Background = Brush("KeptInk"), BorderBrush = Brush("Kept"), BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = "Copied", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brush("Kept") },
            });
        return tile;
    }

    /// <summary>"1,739 photos", "46 of the same photos again, shown once", "… · memory card, not connected".</summary>
    static string FolderNote(FilesFolder folder)
    {
        string Photos(int n) => n == 1 ? "1 photo" : string.Format(English, "{0:N0} photos", n);
        string note = folder.InOutputFolder ? $"{Photos(folder.Photos)} copied here by Finish"
            : folder.RepeatedAbove == folder.Photos ? string.Format(English, "{0:N0} of the same photos again, shown once", folder.Photos)
            : folder.RepeatedAbove > 0 ? string.Format(English, "{0}, {1:N0} of them also in a folder above", Photos(folder.Photos), folder.RepeatedAbove)
            : Photos(folder.Photos);
        if (folder.NotConnected) note += folder.Source is { IsMemoryCard: true } ? " · memory card, not connected" : " · not connected";
        return note;
    }

    /// <summary>A folder: its path in a column of its own (narrower in a narrow pane), then its note, wrapped if need be.</summary>
    FrameworkElement FileRow(string path, string note, bool dim)
    {
        var pathText = new TextBlock
        {
            Text = PathText(path, narrow ? 34 : 52), Width = narrow ? 280 : 420, Margin = new Thickness(0, 0, 24, 0),
            TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = (FontFamily)FindResource("Mono"), FontSize = 13,
            VerticalAlignment = VerticalAlignment.Top, Padding = new Thickness(0, 2, 0, 0),
            Foreground = Brush(dim ? "TextTertiary" : "Text"), ToolTip = path.Length > 0 ? path : null,
        };
        DockPanel.SetDock(pathText, Dock.Left);
        return new DockPanel
        {
            Margin = new Thickness(0, 0, 0, 8),
            Children =
            {
                pathText,
                new TextBlock { Text = note, Foreground = Brush(dim ? "TextTertiary" : "TextSecondary"), TextWrapping = TextWrapping.Wrap },
            },
        };
    }

    /// <summary>A path that fits in about <paramref name="characters"/> monospaced characters: a long one loses its start, as its end names the folder.</summary>
    static string PathText(string path, int characters) =>
        path.Length <= characters ? path : "…" + path[^(characters - 1)..];

    Brush Brush(string key) => (Brush)FindResource(key);
}
