using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PhotoOrganizer.Core.Display;
using PhotoOrganizer.Core.Review;

namespace PhotoOrganizer.App.Review;

/// <summary>
/// The review screen. Thin: every key is one call on <see cref="ReviewState"/>, and the screen redraws when it changes.
/// While it is open it takes every key, so nothing reaches the Session list underneath.
/// </summary>
public partial class ReviewScreen : UserControl
{
    // The whole photo is decoded from the full-size JPEG only when it is shown larger than the preview's long edge.
    const int PreviewLongEdge = 1700;
    const double TileWidth = 196, TileHeight = 131, TileGap = 10;
    // The whole photo gets at most this share of the width beside the strip, so the loupe always keeps a useful share.
    const double WholeShare = 0.64;

    readonly ReviewState review;
    readonly ReviewImages images;
    readonly PixelView loupeView;
    // Without the loupe pane, F6 shows the photo at 100% here, in place of the whole photo.
    readonly PixelView pixelsInPlace;
    readonly TextBlock zoomKeyAction;
    bool settingSpot;
    readonly List<Tile> tiles = [];
    int stripSequence = -1;

    sealed record Tile(int Index, Border Outline, Border Picture, Border Mark, System.Windows.Shapes.Path MarkSymbol, Border CopiedChip);

    // The marks drawn in the look-and-feel prototype, in a 14 px box.
    static readonly Geometry Tick = Geometry.Parse("M2.5 7.5l3 3 6-7");
    static readonly Geometry Cross = Geometry.Parse("M3.5 3.5l7 7M10.5 3.5l-7 7");

    /// <summary>Raised when the photographer leaves the review (Esc).</summary>
    public event EventHandler? Closed;

    /// <summary>
    /// Raised by the split key (X) with the id of the current Photo. The window asks the library to split the Session there
    /// and carries on in a new review; on the first Photo the library does nothing.
    /// </summary>
    public event EventHandler<long>? SplitRequested;

    /// <summary>
    /// Raised by F10. The window shows the Finish summary of this Session over the review, and comes back to this same
    /// screen if nothing was copied (a copy can lock Photos, so after one a fresh review is opened).
    /// </summary>
    public event EventHandler? FinishRequested;

    /// <summary>The spot and zoom of this review's loupe.</summary>
    public Loupe Loupe => review.Loupe;

    public ReviewScreen(ReviewState review)
    {
        this.review = review;
        images = new ReviewImages(review);
        InitializeComponent();
        loupeView = new PixelView(review.Loupe);
        LoupeArea.Children.Insert(0, loupeView);
        pixelsInPlace = new PixelView(review.Loupe);
        PixelsInPlace.Children.Add(pixelsInPlace);

        AddKey("Previous", "F1");
        AddKey("Next", "F2");
        ColourCap(AddKey("Keep", "F3"), "Kept", "Kept");
        ColourCap(AddKey("Reject", "F4"), "RejectKeyCapBorder", "RejectedText");
        AddKey("Keep this, reject the rest", "F5");
        ColourCap(AddKey("Recycle", "Del"), "RejectKeyCapBorder", "RejectedText");
        zoomKeyAction = (TextBlock)AddKey("Zoom", "F6").Children[^1];
        AddKey("Sequence", "F7", "F8");
        AddKey("Undo", "F9");
        AddKey("Split here", "X");
        AddKey("Finish", "F10");
        AddKey("Sessions", "Esc");

        review.Changed += (_, _) => Show();
        images.Loaded += OnImageLoaded;
        PreviewKeyDown += OnKey;
        Loaded += (_, _) =>
        {
            Keyboard.Focus(this);
            ChooseLayout();
            Show();
        };
        Layout.SizeChanged += (_, _) =>
        {
            ChooseLayout();
            Show();
        };
        PhotoArea.SizeChanged += (_, _) => ShowWholePhoto();
        review.Loupe.Changed += (_, _) => OnLoupeChanged();
        loupeView.SizeChanged += (_, _) => ShowLoupe();
        pixelsInPlace.SizeChanged += (_, _) => ShowLoupe();
        MarkerLayer.MouseLeftButtonDown += (_, e) =>
        {
            settingSpot = MarkerLayer.CaptureMouse();
            SetSpotAt(e);
            // Without the loupe pane, a click on the whole photo shows it at 100% around that spot.
            if (review.Loupe.Layout == ReviewLayout.NoLoupePane) review.Loupe.ToggleZoom();
        };
        MarkerLayer.MouseMove += (_, e) => { if (settingSpot) SetSpotAt(e); };
        MarkerLayer.MouseLeftButtonUp += (_, _) => MarkerLayer.ReleaseMouseCapture();
        MarkerLayer.LostMouseCapture += (_, _) => settingSpot = false;
    }

    /// <summary>A click or drag on the whole photo puts the loupe's spot under the mouse.</summary>
    void SetSpotAt(MouseEventArgs e)
    {
        if (MarkerLayer.ActualWidth <= 0 || MarkerLayer.ActualHeight <= 0) return;
        var at = e.GetPosition(MarkerLayer);
        review.Loupe.MoveSpotTo(new PhotoPoint(at.X / MarkerLayer.ActualWidth, at.Y / MarkerLayer.ActualHeight));
    }

    /// <summary>Moved to a monitor with other display scaling: 100% is a different number of DIPs there.</summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        ChooseLayout();
        Show();
    }

    /// <summary>Stops loading images, for good: the window calls it when a split replaces this screen.</summary>
    public void StopImages() => images.Stop();

    void OnKey(object sender, KeyEventArgs e)
    {
        // F10 arrives as Key.System; handled here so Windows does not enter menu mode. Other Alt combinations (Alt+F4)
        // are left to Windows.
        if (e.Key == Key.System && e.SystemKey == Key.F10 && Keyboard.Modifiers == ModifierKeys.None)
        {
            FinishRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.System) return;
        RecycleNote.Visibility = Visibility.Collapsed;
        switch (e.Key)
        {
            // Held, Del acts once: auto-repeat would send a run of Photos to the Recycle Bin unseen.
            case Key.Delete when Keyboard.Modifiers == ModifierKeys.None: if (!e.IsRepeat) Recycle(); break;
            case Key.F1 or Key.Up: review.PreviousPhoto(); break;
            case Key.F2 or Key.Down: review.NextPhoto(); break;
            // A held F3/F4 decides once: auto-repeat would mark a run of Photos the photographer never looked at.
            case Key.F3: if (!e.IsRepeat) review.Keep(); break;
            case Key.F4: if (!e.IsRepeat) review.Reject(); break;
            // Held F5 and F9 act once too: a held F9 would walk back the whole history unseen.
            case Key.F5: if (!e.IsRepeat) review.KeepThisRejectRest(); break;
            case Key.F9: if (!e.IsRepeat) review.Undo(); break;
            case Key.F6: review.Loupe.ToggleZoom(); break;
            case Key.F7 or Key.Left: review.PreviousSequence(); break;
            case Key.F8 or Key.Right: review.NextSequence(); break;
            // X, as in cut: not one of the spec's keys (F1 to F10, the arrows, Esc) nor the list's S and W.
            case Key.X when Keyboard.Modifiers == ModifierKeys.None: SplitRequested?.Invoke(this, review.CurrentPhoto.Id); break;
            case Key.Escape:
                images.Stop();
                Closed?.Invoke(this, EventArgs.Empty);
                break;
        }
        // Every other key is swallowed too, so Tab or an arrow never moves the Session list underneath.
        e.Handled = true;
    }

    /// <summary>
    /// Del: the Photo is Rejected and its files that Clean-up would remove go to the Recycle Bin at once (ADR 0003). The
    /// note over the photo says what went, and what stayed and why, until the next key.
    /// </summary>
    void Recycle()
    {
        string name = review.CurrentPhoto.FileName ?? "This photo";
        string note;
        try
        {
            if (review.Recycle() is not { } result) return;
            note = RecycleNoteOf(name, result);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            note = $"{name} is rejected, but nothing was sent to the Recycle Bin: {ex.Message}";
        }
        RecycleNoteText.Text = note;
        RecycleNote.Visibility = Visibility.Visible;
    }

    static string RecycleNoteOf(string name, RecycleResult result)
    {
        var went = result.Recycled.Count switch
        {
            0 => $"{name} is rejected; nothing was sent to the Recycle Bin.",
            1 when result.SidecarsRecycled == 0 => $"{name} was sent to the Recycle Bin.",
            int n => $"{name}: {Files(n)}{(result.SidecarsRecycled > 0 ? $" and {Sidecars(result.SidecarsRecycled)}" : "")} sent to the Recycle Bin.",
        };
        var stayed = result.LeftAlone.Select(c => $"{c.Path} stays ({WhyLeftAlone(c.Reason)}).")
            .Concat(result.OutOfReach.Select(c => $"{c.Path} cannot be found now; Clean-up will take it later."))
            .Concat(result.NotRemoved.Select(c => $"{c.Path} stays: {c.Reason}"))
            .ToList();
        return stayed.Count == 0 ? went : $"{went}\n{string.Join("\n", stayed.Take(3))}{(stayed.Count > 3 ? $"\n…and {stayed.Count - 3:N0} more." : "")}";

        static string Files(int n) => n == 1 ? "1 file" : string.Create(CultureInfo.InvariantCulture, $"{n:N0} files");
        static string Sidecars(int n) => n == 1 ? "1 Sidecar" : string.Create(CultureInfo.InvariantCulture, $"{n:N0} Sidecars");
    }

    static string WhyLeftAlone(Core.Finish.LeftAloneReason reason) => reason switch
    {
        Core.Finish.LeftAloneReason.MemoryCard => "on a memory card",
        Core.Finish.LeftAloneReason.DevelopedFolder => "in a Developed folder",
        Core.Finish.LeftAloneReason.OutputFolder => "in the output folder",
        Core.Finish.LeftAloneReason.DevelopedPhoto => "a Developed photo",
        _ => "outside the Sources",
    };

    /// <summary>Redraws everything that depends on the current Photo and asks for the images it needs.</summary>
    void Show()
    {
        if (!IsLoaded) return;
        var photo = review.CurrentPhoto;
        var sequence = review.CurrentSequence;

        SessionTitle.Text = SessionTitleOf(review.Session);
        Position.Text = string.Create(CultureInfo.InvariantCulture, $"Photo {review.PositionInSequence} of {sequence.Count}");
        FileName.Text = photo.FileName ?? "no file left";
        CaptureTime.Text = photo.CaptureTime.ToString("HH:mm:ss.ff", CultureInfo.InvariantCulture);
        var counts = review.Counts;
        Counts.Text = string.Create(CultureInfo.InvariantCulture, $"{counts.Kept:N0} kept · {counts.Rejected:N0} rejected · {counts.Undecided:N0} undecided");
        ShowDecision();
        Progress.Show(review);

        SequenceNumber.Text = string.Create(CultureInfo.InvariantCulture, $"Sequence {review.CurrentSequenceIndex + 1}");
        SequenceTotal.Text = string.Create(CultureInfo.InvariantCulture, $" of {review.Sequences.Count}");
        var span = review.Photos[sequence.End - 1].CaptureTime - review.Photos[sequence.Start].CaptureTime;
        SequenceSpan.Text = sequence.Count == 1
            ? "1 photo"
            : string.Create(CultureInfo.InvariantCulture, $"{sequence.Count} photos in {span.TotalSeconds:0.00} s");

        ShowStrip();
        ShowLayout();
        SizeWholeColumn();
        images.FitEdge = FitEdge();
        images.Refresh(sharpen: images.FitEdge > PreviewLongEdge, everyPixel: review.Loupe.ShowsPixels);
        ShowWholePhoto();
        ShowLoupe();
    }

    /// <summary>The badge on the whole Photo, and a Rejected Photo drawn dimmed.</summary>
    void ShowDecision()
    {
        var decision = review.CurrentDecision;
        bool copied = review.IsCopied(review.Current);
        DecisionBadge.BorderBrush = copied ? (Brush)FindResource("Kept") : Brushes.Transparent;
        (DecisionText.Text, DecisionBadge.Background, DecisionText.Foreground, DecisionText.FontWeight) = decision switch
        {
            _ when copied => ("Kept · copied to the output folder, locked", (Brush)FindResource("KeptInk"), (Brush)FindResource("Kept"), FontWeights.SemiBold),
            Decision.Kept => ("Kept", (Brush)FindResource("Kept"), (Brush)FindResource("KeptInk"), FontWeights.SemiBold),
            Decision.Rejected when review.IsRecycled(review.Current) =>
                ("Rejected · sent to the Recycle Bin", (Brush)FindResource("RejectedFill"), Brushes.White, FontWeights.SemiBold),
            Decision.Rejected => ("Rejected", (Brush)FindResource("RejectedFill"), Brushes.White, FontWeights.SemiBold),
            _ => ("Undecided", (Brush)FindResource("MarkBackdrop"), (Brush)FindResource("TextSecondary"), FontWeights.Medium),
        };
        WholePhoto.Opacity = decision == Decision.Rejected ? 0.55 : 1;
    }

    static string SessionTitleOf(Core.SessionSummary session)
    {
        var date = session.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return string.IsNullOrWhiteSpace(session.Name) ? date : $"{date} {session.Name}";
    }

    /// <summary>The width the whole photo may take: a share of what is left beside the strip, or all of it without the loupe pane.</summary>
    double WholeWidthAvailable => Math.Max(0, (Layout.ActualWidth - Layout.ColumnDefinitions[0].ActualWidth)
        * (review.Loupe.Layout == ReviewLayout.LoupePane ? WholeShare : 1));

    /// <summary>
    /// Gives the whole photo the width it needs at full height, up to its share; the loupe takes the rest. A portrait
    /// Photo leaves the loupe more room.
    /// </summary>
    void SizeWholeColumn()
    {
        if (review.Loupe.Layout != ReviewLayout.LoupePane) return;
        var size = Loupe.UprightSize(review.CurrentPhoto);
        double aspect = size is { } s ? (double)s.Width / s.Height : 1.5;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double width = Math.Floor(Math.Min(PhotoArea.ActualHeight * aspect, WholeWidthAvailable) * dpi) / dpi;
        if (width > 0 && Math.Abs(WholeColumn.Width.Value - width) > 0.01) WholeColumn.Width = new GridLength(width);
    }

    /// <summary>
    /// The long edge, in physical pixels, of a 3:2 landscape photo shown whole. It depends on the window only, not on
    /// the current Photo, so it stays the same from Photo to Photo and the sharper images decoded ahead stay usable.
    /// </summary>
    int FitEdge()
    {
        var scale = VisualTreeHelper.GetDpi(this);
        double width = WholeWidthAvailable * scale.DpiScaleX, height = PhotoArea.ActualHeight * scale.DpiScaleY;
        return (int)Math.Round(Math.Min(width, height * 1.5));
    }

    /// <summary>The current Photo's size upright: from the library, else from whatever image of it is shown.</summary>
    PixelSize? CurrentSize(BitmapSource? shown) =>
        Loupe.UprightSize(review.CurrentPhoto) ?? (shown != null ? new PixelSize(shown.PixelWidth, shown.PixelHeight) : null);

    void ShowWholePhoto()
    {
        if (!IsLoaded) return;
        int current = review.Current;
        // The sharper image if it is there, else the preview at once, else whatever is decoded.
        var shown = images.Get(current, ImageLevel.Fit) is { Bitmap: not null } fit ? fit
            : images.Get(current, ImageLevel.Preview) ?? images.Get(current, ImageLevel.Fit) ?? images.Get(current, ImageLevel.Thumbnail);
        if (shown?.Bitmap is { } bitmap && CurrentSize(bitmap) is { } size)
        {
            if (!ReferenceEquals(WholePhoto.Source, bitmap)) WholePhoto.Source = bitmap;
            // The thumbnail is 4:3 with black bands: cropped evenly to fill the photo's shape, as in the strip.
            WholePhoto.Stretch = ReferenceEquals(shown, images.Get(current, ImageLevel.Thumbnail)) ? Stretch.UniformToFill : Stretch.Fill;
            Note.Visibility = Visibility.Collapsed;
            // Laid out explicitly, in whole screen pixels, so the marker layer can be given exactly the same rectangle.
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX, aspect = (double)size.Width / size.Height;
            double width = Math.Min(PhotoArea.ActualWidth, PhotoArea.ActualHeight * aspect);
            double fitWidth = Math.Round(width * dpi) / dpi, fitHeight = Math.Round(width / aspect * dpi) / dpi;
            WholePhoto.Width = MarkerLayer.Width = fitWidth;
            WholePhoto.Height = MarkerLayer.Height = fitHeight;
        }
        else
        {
            WholePhoto.Source = null;
            Note.Text = shown?.Problem is { } problem ? $"This photo can't be shown.\n{problem}" : "";
            Note.Visibility = shown?.Problem != null ? Visibility.Visible : Visibility.Collapsed;
        }
        ShowMarker();
    }

    /// <summary>The loupe pane, at the current spot and zoom, from the sharpest image of the current Photo there is.</summary>
    void ShowLoupe()
    {
        if (!IsLoaded) return;
        int current = review.Current;
        var full = images.Get(current, ImageLevel.Full)?.Bitmap;
        // Until every pixel is decoded, the sharper image or the preview is stretched to 100% in its place.
        // (Not the thumbnail: it is 4:3 with black bands, so it would not line up with the Photo.)
        var bitmap = full ?? images.Get(current, ImageLevel.Fit)?.Bitmap ?? images.Get(current, ImageLevel.Preview)?.Bitmap;
        var view = review.Loupe.Layout == ReviewLayout.LoupePane ? loupeView : pixelsInPlace;
        view.Show(CurrentSize(bitmap), bitmap, everyPixel: full != null);
        bool exact = review.Loupe.Magnification == 1;
        LoupeZoom.Text = exact ? "100%" : "200%";
        LoupeMeaning.Text = exact ? "one photo pixel per screen pixel" : "each photo pixel on 2 × 2 screen pixels";
        ShowMarker();
        ShowNavigator();
    }

    /// <summary>The marker on the whole photo: the area the loupe shows, which follows the spot and the zoom.</summary>
    void ShowMarker()
    {
        if (review.Loupe.Layout != ReviewLayout.LoupePane
            || WholePhoto.Source is not BitmapSource shown || CurrentSize(shown) is not { } size || loupeView.Area is not { } area)
        {
            Marker.Visibility = Visibility.Collapsed;
            return;
        }
        double scaleX = MarkerLayer.Width / size.Width, scaleY = MarkerLayer.Height / size.Height;
        // The dark edge sits one DIP outside the amber line.
        Canvas.SetLeft(Marker, area.Left * scaleX - 1);
        Canvas.SetTop(Marker, area.Top * scaleY - 1);
        Marker.Width = area.Width * scaleX + 2;
        Marker.Height = area.Height * scaleY + 2;
        Marker.Visibility = Visibility.Visible;
    }

    void ShowStrip()
    {
        var sequence = review.CurrentSequence;
        if (review.CurrentSequenceIndex != stripSequence)
        {
            stripSequence = review.CurrentSequenceIndex;
            Strip.Children.Clear();
            tiles.Clear();
            for (int i = sequence.Start; i < sequence.End; i++) Strip.Children.Add(NewTile(i, i - sequence.Start + 1));
        }
        var amber = (Brush)FindResource("Amber");
        foreach (var tile in tiles)
        {
            tile.Outline.BorderBrush = tile.Index == review.Current ? amber : Brushes.Transparent;
            ShowMark(tile);
        }

        // Keep the current frame in the middle of the strip.
        double extent = TileHeight + TileGap;
        StripScroller.UpdateLayout();
        StripScroller.ScrollToVerticalOffset((review.Current - sequence.Start) * extent + extent / 2 - StripScroller.ViewportHeight / 2);
    }

    FrameworkElement NewTile(int index, int number)
    {
        var picture = new Border();
        var photo = new Border
        {
            Width = TileWidth,
            Height = TileHeight,
            CornerRadius = new CornerRadius(4),
            Background = (Brush)FindResource("PhotoBackdrop"),
            ClipToBounds = true,
            Child = new Grid
            {
                Children =
                {
                    picture,
                    new Border
                    {
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Bottom,
                        Margin = new Thickness(6),
                        Padding = new Thickness(6, 2, 6, 2),
                        CornerRadius = new CornerRadius(4),
                        Background = (Brush)FindResource("MarkBackdrop"),
                        Child = new TextBlock
                        {
                            Text = number.ToString(CultureInfo.InvariantCulture),
                            FontFamily = (FontFamily)FindResource("Mono"),
                            FontSize = 12,
                            Foreground = (Brush)FindResource("Text"),
                        },
                    },
                },
            },
        };
        // The amber outline sits 2 px outside the thumbnail, as drawn.
        var outline = new Border { BorderThickness = new Thickness(4), CornerRadius = new CornerRadius(6), Margin = new Thickness(-6), IsHitTestVisible = false };
        // Kept / Rejected mark, top right; it is not dimmed with a Rejected thumbnail.
        var symbol = new System.Windows.Shapes.Path
        {
            Width = 14,
            Height = 14,
            StrokeThickness = 2.2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        var mark = new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(12),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6),
            Child = symbol,
        };
        // "Copied" chip, bottom right, beside the tick of a Kept Photo already in the Output folder.
        var copiedChip = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(6),
            Padding = new Thickness(6, 2, 6, 2),
            CornerRadius = new CornerRadius(4),
            Background = (Brush)FindResource("KeptInk"),
            BorderBrush = (Brush)FindResource("Kept"),
            BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = "Copied", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Kept") },
        };
        var tile = new Grid { Margin = new Thickness(0, 0, 0, TileGap), Cursor = Cursors.Hand, Children = { photo, mark, copiedChip, outline } };
        tile.MouseLeftButtonDown += (_, _) => review.GoTo(index);
        tiles.Add(new Tile(index, outline, picture, mark, symbol, copiedChip));
        SetThumbnail(index);
        return tile;
    }

    /// <summary>
    /// A green tick for Kept, with a "Copied" chip once it is in the Output folder; a red cross and a dimmed thumbnail
    /// for Rejected; nothing for Undecided.
    /// </summary>
    void ShowMark(Tile tile)
    {
        var decision = review.DecisionOf(tile.Index);
        tile.CopiedChip.Visibility = review.IsCopied(tile.Index) ? Visibility.Visible : Visibility.Collapsed;
        tile.Mark.Visibility = decision == Decision.Undecided ? Visibility.Collapsed : Visibility.Visible;
        tile.Picture.Opacity = decision == Decision.Rejected ? 0.35 : 1;
        if (decision == Decision.Kept)
        {
            tile.Mark.Background = (Brush)FindResource("Kept");
            tile.MarkSymbol.Data = Tick;
            tile.MarkSymbol.Stroke = (Brush)FindResource("KeptInk");
        }
        else if (decision == Decision.Rejected)
        {
            tile.Mark.Background = (Brush)FindResource("RejectedFill");
            tile.MarkSymbol.Data = Cross;
            tile.MarkSymbol.Stroke = Brushes.White;
        }
    }

    void SetThumbnail(int index)
    {
        if (images.Get(index, ImageLevel.Thumbnail)?.Bitmap is not { } bitmap) return;
        foreach (var tile in tiles.Where(t => t.Index == index))
        {
            // Portrait thumbnails are shown whole; landscape ones fill the tile, cropped evenly top and bottom
            // (which also cuts off the black bands Canon puts in its 4:3 thumbnail).
            var brush = new ImageBrush(bitmap) { Stretch = bitmap.PixelHeight > bitmap.PixelWidth ? Stretch.Uniform : Stretch.UniformToFill };
            brush.Freeze();
            tile.Picture.Background = brush;
        }
    }

    void OnImageLoaded(ImageRequest request, DecodedImage image)
    {
        if (request.Level == ImageLevel.Thumbnail) SetThumbnail(request.Index);
        if (request.Index != review.Current) return;
        ShowWholePhoto();
        ShowLoupe();
    }

    StackPanel AddKey(string action, params string[] keys)
    {
        var entry = Shown.KeyEntry(this, action, keys);
        entry.Margin = new Thickness(16, 3, 0, 3);   // the top and bottom space part the rows when the bar wraps
        entry.VerticalAlignment = VerticalAlignment.Center;
        KeyBar.Children.Add(entry);
        return entry;
    }

    /// <summary>Gives the first key cap of a key bar entry its own border and text colour (F3 green, F4 red).</summary>
    void ColourCap(StackPanel entry, string border, string text)
    {
        var cap = (Border)entry.Children[0];
        cap.BorderBrush = (Brush)FindResource(border);
        ((TextBlock)cap.Child).Foreground = (Brush)FindResource(text);
    }
}
