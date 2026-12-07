// PROTOTYPE. Three structurally different review screens over the same photos, keys and state.
//   A  Filmstrip      : the layout agreed in the design session. Photo fills the screen, sequence along the bottom.
//   B  Contact sheet  : every frame of the sequence on screen at once.
//   C  Loupe          : whole photo and a permanent 100% view side by side, using the spare width of a wide monitor.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ReviewPrototype;

abstract class Variant(ReviewState st, Loader loader)
{
    protected readonly ReviewState St = st;
    protected readonly Loader Loader = loader;
    public abstract string Title { get; }
    public FrameworkElement Root = null!;
    public abstract void Refresh();
    public abstract void OnLoaded(int index, Level level);
    public abstract PhotoPane MainPane { get; }
    public abstract bool ShowsEveryPixel { get; }
    public abstract string ViewText { get; }
    public virtual void ZoomKey() => St.ToggleZoom();
}

class FilmstripVariant : Variant
{
    readonly PhotoPane main; readonly Strip strip;
    public override string Title => "A · Filmstrip";
    public override PhotoPane MainPane => main;
    public override bool ShowsEveryPixel => St.Zoom;
    public override string ViewText => St.Zoom ? "100% zoom: drag to move, F6 to leave" : "whole photo: F6 or click for 100%";

    public FilmstripVariant(ReviewState st, Loader loader) : base(st, loader)
    {
        main = new PhotoPane(st, loader) { IsActual = () => st.Zoom, Click = ClickMode.ZoomToSpot };
        strip = new Strip(st, loader, Orientation.Horizontal) { Height = 116 };
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(main);
        Grid.SetRow(strip, 1); grid.Children.Add(strip);
        Root = grid;
    }

    public override void Refresh() { main.Show(St.Current); strip.Refresh(); }
    public override void OnLoaded(int index, Level level) { if (index == main.Index) main.Update(); strip.OnLoaded(index, level); }
}

class ContactSheetVariant : Variant
{
    readonly WrapPanel sheet = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; readonly PhotoPane zoom; readonly Grid grid = new();
    readonly List<(int Index, Border Border, FrameworkElement Dim, TextBlock Badge, PhotoPane Pane)> tiles = new();
    int seq = -1;
    public override string Title => "B · Contact sheet";
    public override PhotoPane MainPane => zoom;
    public override bool ShowsEveryPixel => St.Zoom;
    public override string ViewText => St.Zoom ? "100% zoom of the highlighted frame: drag to move, F6 back to the sheet" : "whole sequence: F6 for 100% of the highlighted frame";

    public ContactSheetVariant(ReviewState st, Loader loader) : base(st, loader)
    {
        zoom = new PhotoPane(st, loader) { IsActual = () => true, Visibility = Visibility.Collapsed };
        grid.Children.Add(sheet); grid.Children.Add(zoom);
        grid.SizeChanged += (_, _) => Arrange();
        Root = grid;
    }

    public override void Refresh()
    {
        if (St.Photo.Seq != seq) Rebuild();
        foreach (var t in tiles)
        {
            var p = St.Photos[t.Index];
            t.Border.BorderBrush = Look.Frame(p, t.Index == St.Current);
            t.Dim.Visibility = p.Decision == Decision.Rejected ? Visibility.Visible : Visibility.Collapsed;
            t.Badge.Text = Look.Mark(p); t.Badge.Foreground = Look.MarkColor(p);
        }
        zoom.Visibility = St.Zoom ? Visibility.Visible : Visibility.Collapsed;
        if (St.Zoom) zoom.Show(St.Current);
    }

    void Rebuild()
    {
        seq = St.Photo.Seq;
        sheet.Children.Clear(); tiles.Clear();
        var s = St.Sequence;
        for (int i = s.Start; i < s.Start + s.Count; i++)
        {
            var pane = new PhotoPane(St, Loader) { Click = ClickMode.Select };
            var badge = Look.Badge(44);
            var dim = new Border { Background = new SolidColorBrush(Color.FromArgb(185, 0, 0, 0)), IsHitTestVisible = false };
            var cell = new Grid();
            cell.Children.Add(pane); cell.Children.Add(dim); cell.Children.Add(badge); cell.Children.Add(Look.Number(i - s.Start + 1, 14));
            var border = new Border { BorderThickness = new Thickness(3), Child = cell };
            sheet.Children.Add(border);
            tiles.Add((i, border, dim, badge, pane));
            pane.Show(i);
        }
        Arrange();
    }

    // Pick the number of columns that makes the frames as large as possible.
    void Arrange()
    {
        int n = tiles.Count;
        if (n == 0 || grid.ActualWidth < 2) return;
        double best = 0; int bestCols = 1;
        for (int cols = 1; cols <= n; cols++)
        {
            int rows = (int)Math.Ceiling(n / (double)cols);
            double w = Math.Min(grid.ActualWidth / cols, grid.ActualHeight / rows * 1.5);
            if (w > best) { best = w; bestCols = cols; }
        }
        double tile = Math.Floor(best) - 1;
        sheet.Width = tile * bestCols;
        foreach (var t in tiles) { t.Border.Width = tile; t.Border.Height = Math.Floor(tile / 1.5); }
    }

    public override void OnLoaded(int index, Level level)
    {
        foreach (var t in tiles) if (t.Index == index) t.Pane.Update();
        if (St.Zoom && index == zoom.Index) zoom.Update();
    }
}

class LoupeVariant : Variant
{
    readonly PhotoPane whole, loupe; readonly Strip strip; readonly Grid grid = new(); readonly ColumnDefinition wholeCol = new();
    double magnification = 1;
    public override string Title => "C · Loupe";
    public override PhotoPane MainPane => whole;
    public override bool ShowsEveryPixel => true;
    public override string ViewText => $"whole photo + {magnification * 100:0}% loupe: click or drag on either side to move the spot, F6 switches 100% / 200%";

    public LoupeVariant(ReviewState st, Loader loader) : base(st, loader)
    {
        strip = new Strip(st, loader, Orientation.Vertical) { Width = 164 };
        whole = new PhotoPane(st, loader) { Click = ClickMode.SetSpot };
        loupe = new PhotoPane(st, loader) { IsActual = () => true };
        var frame = new Border { BorderBrush = Brushes.Yellow, BorderThickness = new Thickness(2, 0, 0, 0), Child = loupe };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(wholeCol);
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(strip);
        Grid.SetColumn(whole, 1); grid.Children.Add(whole);
        Grid.SetColumn(frame, 2); grid.Children.Add(frame);
        grid.SizeChanged += (_, _) => Refresh();
        loupe.SizeChanged += (_, _) => SyncMarker();
        Root = grid;
    }

    public override void ZoomKey() { magnification = magnification == 1 ? 2 : 1; St.SetSpot(St.Spot); }

    public override void Refresh()
    {
        if (grid.ActualWidth < 2) return;
        // The whole photo gets what it needs at full height, capped so the loupe always keeps a useful share.
        var info = St.Photo.Info;
        double aspect = info != null ? (double)info.DisplayWidth / info.DisplayHeight : 1.5;
        double avail = grid.ActualWidth - strip.Width;
        wholeCol.Width = new GridLength(Math.Floor(Math.Min(grid.ActualHeight * aspect, avail * 0.64)));
        loupe.Magnification = magnification;
        strip.Refresh();
        loupe.Show(St.Current);
        SyncMarker();
    }

    void SyncMarker()
    {
        double dpi = VisualTreeHelper.GetDpi(grid).DpiScaleX;
        whole.MarkerPixels = new Size(loupe.ActualWidth * dpi / magnification, loupe.ActualHeight * dpi / magnification);
        whole.Show(St.Current);
    }

    public override void OnLoaded(int index, Level level)
    {
        if (index == St.Current) { if (level == Level.Preview) Refresh(); else { whole.Update(); loupe.Update(); } }
        strip.OnLoaded(index, level);
    }
}
