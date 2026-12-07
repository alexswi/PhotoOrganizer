// PROTOTYPE. One photo, shown either whole or at true 1:1 (one image pixel per screen pixel).
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace ReviewPrototype;

enum ClickMode { None, ZoomToSpot, SetSpot, Select }

class PhotoPane : Canvas
{
    readonly ReviewState st;
    readonly Loader loader;
    readonly Image img = new() { Stretch = Stretch.Fill };
    readonly Rectangle marker = new() { Stroke = Brushes.Yellow, StrokeThickness = 2, Visibility = Visibility.Collapsed, IsHitTestVisible = false };

    public int Index = -1;
    public Func<bool> IsActual = () => false;
    public double Magnification = 1;
    public ClickMode Click;
    public Size MarkerPixels;       // size of the inspected area in image pixels; empty = no marker
    public int FitEdge;             // long edge, in screen pixels, of the whole photo as last laid out
    public string Showing = "";

    double fitL, fitT, fitW = 1, fitH = 1, actW = 1, actH = 1;
    Point dragFrom, dragCenter;
    bool dragging;

    public PhotoPane(ReviewState st, Loader loader)
    {
        this.st = st; this.loader = loader;
        ClipToBounds = true;
        Background = Brushes.Black;
        Children.Add(img);
        Children.Add(marker);
        SizeChanged += (_, _) => Update();
    }

    public void Show(int index) { Index = index; Update(); }

    public void Update()
    {
        double W = ActualWidth, H = ActualHeight;
        if (Index < 0 || W < 2 || H < 2) return;
        var p = st.Photos[Index];
        var info = p.Info;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int fullW = info?.DisplayWidth ?? 8192, fullH = info?.DisplayHeight ?? 5464;
        double aspect = (double)fullW / fullH;
        double Snap(double v) => Math.Round(v * dpi) / dpi;
        BitmapSource? bmp;

        loader.Request(Index, Level.Preview);
        if (IsActual())
        {
            actW = fullW * Magnification / dpi; actH = fullH * Magnification / dpi;
            var c = EffectiveCenter();
            double left = actW <= W ? (W - actW) / 2 : W / 2 - c.X * actW;
            double top = actH <= H ? (H - actH) / 2 : H / 2 - c.Y * actH;
            Place(Snap(left), Snap(top), actW, actH);
            loader.Request(Index, Level.Full);
            bmp = loader.Get(Index, Level.Full);
            bool exact = bmp != null && Magnification == 1;
            RenderOptions.SetBitmapScalingMode(img, exact ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            Showing = bmp != null ? $"every pixel ({bmp.PixelWidth}x{bmp.PixelHeight})" : "sharpening...";
            bmp ??= loader.Get(Index, Level.Fit) ?? loader.Get(Index, Level.Preview) ?? loader.Get(Index, Level.Thumb);
            marker.Visibility = Visibility.Collapsed;
        }
        else
        {
            double w = Math.Min(W, H * aspect), h = w / aspect;
            int wpx = (int)Math.Round(w * dpi), hpx = (int)Math.Round(h * dpi);
            fitW = wpx / dpi; fitH = hpx / dpi; fitL = Snap((W - fitW) / 2); fitT = Snap((H - fitH) / 2);
            Place(fitL, fitT, fitW, fitH);
            FitEdge = Math.Max(wpx, hpx);
            bool needsFit = FitEdge > 1700;     // the 1620 px preview in the file is enough below that
            if (needsFit) loader.Request(Index, Level.Fit, FitEdge);
            bmp = needsFit ? loader.Get(Index, Level.Fit, FitEdge) : loader.Get(Index, Level.Preview);
            Showing = bmp != null ? $"sized for screen ({bmp.PixelWidth}x{bmp.PixelHeight})" : "sharpening...";
            bmp ??= loader.Get(Index, Level.Preview) ?? loader.Get(Index, Level.Fit) ?? loader.Get(Index, Level.Thumb);
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

            if (MarkerPixels.Width > 0)
            {
                double mw = Math.Min(fitW, MarkerPixels.Width / fullW * fitW), mh = Math.Min(fitH, MarkerPixels.Height / fullH * fitH);
                double cx = Math.Clamp(st.Spot.X * fitW, mw / 2, fitW - mw / 2), cy = Math.Clamp(st.Spot.Y * fitH, mh / 2, fitH - mh / 2);
                marker.Width = mw; marker.Height = mh;
                SetLeft(marker, fitL + cx - mw / 2); SetTop(marker, fitT + cy - mh / 2);
                marker.Visibility = Visibility.Visible;
            }
            else marker.Visibility = Visibility.Collapsed;
        }
        if (bmp != null && !ReferenceEquals(img.Source, bmp)) img.Source = bmp;
        else if (bmp == null) img.Source = null;
    }

    void Place(double left, double top, double w, double h)
    {
        img.Width = w; img.Height = h;
        SetLeft(img, left); SetTop(img, top);
    }

    // The locked spot, pulled in from the edges so the photo always covers the pane.
    Point EffectiveCenter()
    {
        double W = ActualWidth, H = ActualHeight;
        double cx = actW <= W ? 0.5 : Math.Clamp(st.Spot.X, W / 2 / actW, 1 - W / 2 / actW);
        double cy = actH <= H ? 0.5 : Math.Clamp(st.Spot.Y, H / 2 / actH, 1 - H / 2 / actH);
        return new Point(cx, cy);
    }

    Point ToSpot(Point pt) => new((pt.X - fitL) / fitW, (pt.Y - fitT) / fitH);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var pt = e.GetPosition(this);
        if (IsActual()) { dragging = true; dragFrom = pt; dragCenter = EffectiveCenter(); CaptureMouse(); }
        else if (Click == ClickMode.ZoomToSpot) st.ZoomAt(ToSpot(pt));
        else if (Click == ClickMode.SetSpot) { dragging = true; CaptureMouse(); st.SetSpot(ToSpot(pt)); }
        else if (Click == ClickMode.Select) st.GoTo(Index);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!dragging) return;
        var pt = e.GetPosition(this);
        if (IsActual()) st.SetSpot(new Point(dragCenter.X - (pt.X - dragFrom.X) / actW, dragCenter.Y - (pt.Y - dragFrom.Y) / actH));
        else st.SetSpot(ToSpot(pt));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        dragging = false;
        ReleaseMouseCapture();
    }
}
