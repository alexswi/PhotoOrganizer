// PROTOTYPE. The window: keys, the layout switcher, and a readout of the full state after every action.
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ReviewPrototype;

class MainWindow : Window
{
    readonly ReviewState st; readonly Loader loader;
    readonly Grid host = new(); readonly ProgressLine progress;
    readonly TextBlock hud = new(), pill = new();
    readonly DockPanel bar = new();
    readonly Func<Variant>[] variants;
    Variant variant = null!;
    int variantIndex;

    public MainWindow(ReviewState st, string? shotDir)
    {
        this.st = st;
        loader = new Loader(st, Dispatcher);
        variants = [() => new FilmstripVariant(st, loader), () => new ContactSheetVariant(st, loader), () => new LoupeVariant(st, loader)];

        Title = "PhotoOrganizer review screen - PROTOTYPE";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; WindowState = WindowState.Maximized;
        Background = Brushes.Black;

        var shade = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0));
        hud.FontFamily = new FontFamily("Consolas"); hud.FontSize = 13; hud.Foreground = Brushes.White; hud.Background = shade;
        hud.Padding = new Thickness(8, 4, 8, 4); hud.VerticalAlignment = VerticalAlignment.Center;

        var legend = new TextBlock
        {
            Text = "F1 / Up previous \u00b7 F2 / Down next \u00b7 F3 keep \u00b7 F4 reject \u00b7 F5 keep this, reject rest of sequence \u00b7 F6 zoom \u00b7 F7 / Left previous sequence \u00b7 F8 / Right next sequence \u00b7 F9 undo \u00b7 Tab hide this bar \u00b7 Esc quit",
            FontSize = 12, Foreground = Brushes.Gainsboro, Background = shade, Padding = new Thickness(8, 4, 8, 4),
            HorizontalAlignment = HorizontalAlignment.Right,
        };

        // The layout switcher: deliberately loud, so it is obviously not part of the design being judged.
        pill.FontSize = 14; pill.FontWeight = FontWeights.Bold; pill.Foreground = Brushes.Black; pill.Margin = new Thickness(10, 0, 10, 0);
        TextBlock Arrow(string glyph, int step)
        {
            var t = new TextBlock { Text = glyph, FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Brushes.Black, Cursor = Cursors.Hand, Padding = new Thickness(8, 0, 8, 0) };
            t.MouseLeftButtonDown += (_, e) => { SetVariant(variantIndex + step); e.Handled = true; };
            return t;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Arrow("\u25c0", -1)); row.Children.Add(pill); row.Children.Add(Arrow("\u25b6", 1));
        var switcher = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(255, 212, 0)), CornerRadius = new CornerRadius(14), Padding = new Thickness(6, 4, 6, 4),
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 8, 0), Child = row,
        };

        // Prototype-only bar: state readout on the left, keys and layout switcher on the right. Tab hides it.
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(legend); right.Children.Add(switcher);
        DockPanel.SetDock(right, Dock.Right);
        bar.Background = new SolidColorBrush(Color.FromRgb(24, 24, 24));
        bar.Children.Add(right); bar.Children.Add(hud);

        progress = new ProgressLine(st);
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
        root.Children.Add(bar);
        Grid.SetRow(host, 1); root.Children.Add(host);
        Grid.SetRow(progress, 2); root.Children.Add(progress);
        Content = root;

        st.Changed += OnChanged;
        loader.Loaded += (index, level) => { variant.OnLoaded(index, level); if (index == st.Current) UpdateHud(); };
        PreviewKeyDown += OnKey;
        DpiChanged += (_, _) => OnChanged();
        Loaded += (_, _) => { SetVariant(shotDir != null ? 0 : 2); if (shotDir != null) _ = Shots(shotDir); };   // C is the layout chosen so far
    }

    void SetVariant(int index)
    {
        variantIndex = (index % variants.Length + variants.Length) % variants.Length;
        variant = variants[variantIndex]();
        host.Children.Clear();
        host.Children.Add(variant.Root);
        pill.Text = $"{variant.Title}    (F11 / F12 switch layout \u00b7 PROTOTYPE)";
        Dispatcher.BeginInvoke(OnChanged, DispatcherPriority.Loaded);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        
        switch (key)
        {
            case Key.F1 or Key.Up: st.Move(-1); break;
            case Key.F2 or Key.Down: st.Move(1); break;
            case Key.F3: st.Decide(Decision.Kept); break;
            case Key.F4: st.Decide(Decision.Rejected); break;
            case Key.F5: st.KeepThisRejectRest(); break;
            case Key.F6: variant.ZoomKey(); break;
            case Key.F7 or Key.Left: st.JumpSequence(-1); break;
            case Key.F8 or Key.Right: st.JumpSequence(1); break;
            case Key.F9: st.Undo(); break;
            case Key.Tab: bar.Visibility = bar.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; break;
            case Key.F11: SetVariant(variantIndex - 1); break;
            case Key.F12: SetVariant(variantIndex + 1); break;
            case Key.Escape: Close(); break;
            default: return;
        }
        e.Handled = true;
    }

    void OnChanged()
    {
        if (st.Photos.Count == 0) { hud.Text = "No CR3 files found in this folder."; return; }
        loader.Evict();
        variant.Refresh();

        // Get the next frames ready in the direction of travel.
        int cur = st.Current, d = st.Direction;
        for (int k = 1; k <= 4; k++) loader.Request(cur + k * d, Level.Preview);
        loader.Request(cur - d, Level.Preview);
        int edge = variant.MainPane.FitEdge;
        if (edge > 1700 && !(variant is ContactSheetVariant)) { loader.Request(cur + d, Level.Fit, edge); loader.Request(cur + 2 * d, Level.Fit, edge); }
        if (variant.ShowsEveryPixel) loader.Request(cur + d, Level.Full);

        UpdateHud();
        progress.InvalidateVisual();
    }

    void UpdateHud()
    {
        var p = st.Photo; var s = st.Sequence;
        string Time(Level l, string name) => p.Timings[(int)l] is { } t ? $"{name}: read {t.Read:0} ms + decode {t.Decode:0} ms" : $"{name}: -";
        hud.Text =
            $"{p.Name}   photo {st.Current + 1} of {st.Photos.Count}   sequence {p.Seq + 1} of {st.Sequences.Count}, frame {st.Current - s.Start + 1} of {s.Count}   " +
            $"{p.Decision.ToString().ToUpperInvariant()}{(p.Error != null ? "   ERROR: " + p.Error : "")}\n" +
            $"kept {st.Count(Decision.Kept)} \u00b7 rejected {st.Count(Decision.Rejected)} \u00b7 undecided {st.Count(Decision.Undecided)} \u00b7 undo steps {st.UndoDepth}   |   {variant.ViewText}\n" +
            $"on screen: {variant.MainPane.Showing}   |   {Time(Level.Preview, "preview")} \u00b7 {Time(Level.Fit, "screen size")} \u00b7 {Time(Level.Full, "every pixel")}";
    }

    // --shot <folder>: run through the layouts, save a picture of each, and close. Used to check the prototype without a person at the keyboard.
    async Task Shots(string dir)
    {
        Directory.CreateDirectory(dir);
        void Save(string name)
        {
            var root = (FrameworkElement)Content;
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var rtb = new RenderTargetBitmap((int)(root.ActualWidth * dpi), (int)(root.ActualHeight * dpi), 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
            rtb.Render(root);
            var enc = new JpegBitmapEncoder { QualityLevel = 85 };
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(System.IO.Path.Combine(dir, name + ".jpg"));
            enc.Save(fs);
            File.AppendAllText(System.IO.Path.Combine(dir, "shots.log"), $"{name}: {hud.Text.Replace("\n", " || ")}\n");
        }
        try
        {
            // Every step goes through the window's real key handler, as a key press would.
            void Press(Key key) => RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            await Task.Delay(2500);
            Press(Key.F3); Press(Key.F4); Press(Key.F2);
            await Task.Delay(2500); Save("A-whole");
            st.SetSpot(new Point(0.5, 0.45)); Press(Key.F6);
            await Task.Delay(2500); Save("A-zoom");
            Press(Key.F2);
            await Task.Delay(120); Save("A-zoom-next-after-120ms");
            await Task.Delay(1500); Save("A-zoom-next-settled");
            Press(Key.F6);
            Press(Key.F12); await Task.Delay(3000); Save("B-sheet");
            Press(Key.F12); await Task.Delay(3000); Save("C-loupe");
            Press(Key.F5); await Task.Delay(2500); Save("C-after-F5");
            Press(Key.F9); await Task.Delay(1500); Save("C-after-undo");
            Press(Key.Right); await Task.Delay(1200); Save("C-after-Right"); Press(Key.F7); Press(Key.Down); Press(Key.Up); Press(Key.F1); await Task.Delay(1200); Save("C-after-F7-Down-Up-F1");
            Press(Key.F11); Press(Key.F11);
            var portrait = st.Photos.FirstOrDefault(p => p.Info is { Rotated: true });
            if (portrait != null) { st.GoTo(portrait.Index); await Task.Delay(2500); Save("A-portrait"); }
        }
        catch (Exception ex) { File.AppendAllText(System.IO.Path.Combine(dir, "shots.log"), "FAILED: " + ex + "\n"); }
        Close();
    }
}
