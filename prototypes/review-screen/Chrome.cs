// PROTOTYPE. The small shared pieces: the strip of frames and the session progress line.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ReviewPrototype;

static class Look
{
    public static readonly Brush Kept = Brushes.LimeGreen, Rejected = Brushes.Firebrick, Current = Brushes.White;
    public static Brush Frame(Photo p, bool current) =>
        current ? Current : p.Decision switch { Decision.Kept => Kept, Decision.Rejected => Rejected, _ => Brushes.Transparent };
    public static string Mark(Photo p) => p.Decision switch { Decision.Kept => "✓", Decision.Rejected => "✕", _ => "" };
    public static Brush MarkColor(Photo p) => p.Decision == Decision.Kept ? Kept : Brushes.OrangeRed;

    public static TextBlock Badge(double size) => new()
    {
        FontSize = size, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(0, 0, 6, 0), IsHitTestVisible = false,
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Color = Colors.Black, Opacity = 1 },
    };

    public static TextBlock Number(int n, double size) => new()
    {
        Text = n.ToString(), FontSize = size, Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)),
        Padding = new Thickness(4, 0, 4, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
    };
}

/// <summary>The frames of the current sequence, in a row or a column.</summary>
class Strip : ScrollViewer
{
    const double TileW = 150, TileH = 100, Extent = 160;
    readonly ReviewState st; readonly Loader loader; readonly StackPanel panel; readonly bool horizontal;
    readonly List<(int Index, Border Border, Image Img, TextBlock Badge)> tiles = new();
    int seq = -1;

    public Strip(ReviewState st, Loader loader, Orientation orientation)
    {
        this.st = st; this.loader = loader;
        horizontal = orientation == Orientation.Horizontal;
        panel = new StackPanel { Orientation = orientation, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Content = panel;
        HorizontalScrollBarVisibility = horizontal ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
        VerticalScrollBarVisibility = horizontal ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden;
        Background = new SolidColorBrush(Color.FromRgb(18, 18, 18));
        Focusable = false;
    }

    public void Refresh()
    {
        if (st.Photo.Seq != seq) Rebuild();
        foreach (var t in tiles)
        {
            var p = st.Photos[t.Index];
            t.Border.BorderBrush = Look.Frame(p, t.Index == st.Current);
            t.Img.Opacity = p.Decision == Decision.Rejected ? 0.3 : 1;
            t.Badge.Text = Look.Mark(p); t.Badge.Foreground = Look.MarkColor(p);
        }
        double offset = (st.Current - st.Sequence.Start) * Extent + Extent / 2 - (horizontal ? ViewportWidth : ViewportHeight) / 2;
        if (horizontal) ScrollToHorizontalOffset(offset); else ScrollToVerticalOffset(offset);
    }

    void Rebuild()
    {
        seq = st.Photo.Seq;
        panel.Children.Clear(); tiles.Clear();
        var s = st.Sequence;
        for (int i = s.Start; i < s.Start + s.Count; i++)
        {
            int index = i;
            var img = new Image { Width = TileW, Height = TileH, Stretch = Stretch.UniformToFill };
            var badge = Look.Badge(26);
            var grid = new Grid { Background = Brushes.Black };
            grid.Children.Add(img); grid.Children.Add(badge); grid.Children.Add(Look.Number(i - s.Start + 1, 11));
            var border = new Border { BorderThickness = new Thickness(3), Margin = new Thickness(2), Child = grid, ClipToBounds = true };
            border.MouseLeftButtonDown += (_, _) => st.GoTo(index);
            panel.Children.Add(border);
            tiles.Add((index, border, img, badge));
            SetThumb(index);
            loader.Request(index, Level.Thumb);
        }
    }

    void SetThumb(int index)
    {
        var bmp = loader.Get(index, Level.Thumb);
        if (bmp == null) return;
        foreach (var t in tiles.Where(t => t.Index == index))
        {
            t.Img.Stretch = bmp.PixelHeight > bmp.PixelWidth ? Stretch.Uniform : Stretch.UniformToFill;
            t.Img.Source = bmp;
        }
    }

    public void OnLoaded(int index, Level level) { if (level == Level.Thumb) SetThumb(index); }
}

/// <summary>One thin line for the whole session: green kept, red rejected, grey undecided, white where you are.</summary>
class ProgressLine(ReviewState st) : FrameworkElement
{
    static readonly Brush Undecided = new SolidColorBrush(Color.FromRgb(60, 60, 60));

    protected override void OnRender(DrawingContext dc)
    {
        int n = st.Photos.Count;
        if (n == 0) return;
        double w = ActualWidth, h = ActualHeight;
        int start = 0;
        for (int i = 1; i <= n; i++)
        {
            if (i < n && st.Photos[i].Decision == st.Photos[start].Decision) continue;
            var brush = st.Photos[start].Decision switch { Decision.Kept => Look.Kept, Decision.Rejected => Look.Rejected, _ => Undecided };
            dc.DrawRectangle(brush, null, new Rect(start * w / n, 0, (i - start) * w / n + 0.5, h));
            start = i;
        }
        dc.DrawRectangle(Brushes.White, null, new Rect(Math.Max(0, st.Current * w / n - 1), 0, Math.Max(3, w / n), h));
    }
}
