using System.Diagnostics;
using IOPath = System.IO.Path;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using ScreenSaverSettings.Services;

namespace ScreenSaverSettings.Screensaver;

/// <summary>
/// Draws the Modern Screen Saver. Everything is laid out on a surface 1080 units tall and scaled to fit,
/// so the full-screen saver, the small previews in Settings and Windows' own preview box all look alike.
/// </summary>
public sealed class SaverScene : Viewbox
{
    private const double H = 1080;

    private static readonly FontFamily DisplayFont = new("Segoe UI Variable Display, Segoe UI");
    private static readonly FontFamily BodyFont = new("Segoe UI Variable Text, Segoe UI");
    private static readonly IEasingFunction Smooth = Freeze(new SineEase { EasingMode = EasingMode.EaseInOut });

    private readonly ModernSaverOptions _options;
    private readonly Size _pictureSize;
    private readonly bool _isPreview;
    private readonly bool _showTime;
    private readonly string _screenKey;
    private readonly bool _showMessages;
    private readonly Grid _root;
    private readonly Random _random = new();
    private readonly List<DispatcherTimer> _timers = new();
    private readonly List<Action<double>> _frameHandlers = new();
    private readonly Stopwatch _time = new();
    private TimeSpan? _lastFrame;
    private bool _running;
    private bool _built;
    private Action? _shapeChanged;

    // Slideshow
    private Grid? _slides;
    private TextBlock? _caption;
    private List<string> _pictures = new();
    private int _pictureIndex;
    private bool _loadingPicture;

    /// <param name="options">What to show (copied, so later changes don't affect a running scene).</param>
    /// <param name="pictureSize">Size in pixels the scene fills on screen, so photos are loaded no bigger than needed.</param>
    /// <param name="isPreview">Small previews animate at 30 frames a second to go easy on the PC.</param>
    /// <param name="showTime">False on screens chosen not to show the time (with more than one screen).</param>
    /// <param name="screenKey">Which screen this is, for the Custom style's "Show on" ("Main" if not given).</param>
    /// <param name="showMessages">False on screens chosen not to show the Messages style's messages.</param>
    public SaverScene(ModernSaverOptions options, Size pictureSize, bool isPreview, bool showTime = true, string? screenKey = null,
        bool showMessages = true)
    {
        _showMessages = showMessages;
        _options = options.Clone();
        _pictureSize = pictureSize;
        _isPreview = isPreview;
        _showTime = showTime;
        _screenKey = screenKey ?? ModernSaverOptions.MainScreen;

        Stretch = Stretch.Fill;
        ClipToBounds = true;
        _root = new Grid { Width = H * 16 / 9, Height = H, ClipToBounds = true, Background = Brushes.Black };
        Child = _root;

        SizeChanged += (_, _) => MatchShape();
        Loaded += (_, _) => Start();
        Unloaded += (_, _) => Stop();
    }

    /// <summary>Width of the design surface; the height is always 1080.</summary>
    private double W => _root.Width;

    /// <summary>Keeps the design surface the same shape as the screen, so nothing is stretched.</summary>
    private void MatchShape()
    {
        if (ActualWidth > 0 && ActualHeight > 0)
        {
            var width = Math.Round(H * ActualWidth / ActualHeight);
            if (width != _root.Width)
            {
                _root.Width = width;
                _shapeChanged?.Invoke();
            }
        }
    }

    private void Start()
    {
        if (_running)
        {
            return;
        }

        _running = true;
        MatchShape();
        if (!_built)
        {
            _built = true;
            Build();
        }

        foreach (var timer in _timers)
        {
            timer.Start();
        }

        _time.Start();
        CompositionTarget.Rendering += OnRendering;
    }

    private void Stop()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        foreach (var timer in _timers)
        {
            timer.Stop();
        }

        _time.Stop();
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = _time.Elapsed;
        if (_isPreview && _lastFrame is { } last && now - last < TimeSpan.FromMilliseconds(32))
        {
            return;
        }

        _lastFrame = now;
        foreach (var handler in _frameHandlers)
        {
            handler(now.TotalSeconds);
        }
    }

    private void Every(TimeSpan interval, Action tick)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = interval };
        timer.Tick += (_, _) => tick();
        _timers.Add(timer);
        if (_running)
        {
            timer.Start();
        }
    }

    private void Build()
    {
        switch (_options.Style)
        {
            case SaverStyle.Clock:
                if (!_options.ClockUsesWallpaper || !AddWallpaperBackground())
                {
                    AddAurora(dim: 0.2);
                }

                if (_showTime)
                {
                    AddBigClock();
                }

                break;

            case SaverStyle.Slideshow:
                AddSlideshow();
                if (_options.ShowClock && _showTime)
                {
                    AddCornerClock();
                }

                break;

            case SaverStyle.Messages:
                AddAurora(dim: 0.3);
                if (_showMessages)
                {
                    AddMessages();
                }
                if (_options.ShowClock && _showTime)
                {
                    AddCornerClock();
                }

                break;

            case SaverStyle.Custom:
                AddDesign();
                break;

            default:
                AddAurora(dim: 0);
                if (_options.ShowClock && _showTime)
                {
                    AddCornerClock();
                }

                break;
        }
    }

    // ----- Aurora: soft glows of color drifting across a dark background -----

    public static (Color Background, Color[] Glows) GetPalette(SaverColors colors) => colors switch
    {
        SaverColors.Sunset => (Hex("#170612"), new[] { Hex("#FF6B35"), Hex("#F72585"), Hex("#FFB627"), Hex("#7209B7"), Hex("#FF8FA3") }),
        SaverColors.Forest => (Hex("#03120C"), new[] { Hex("#2DC653"), Hex("#0B8457"), Hex("#A7C957"), Hex("#00A896"), Hex("#1B4332") }),
        SaverColors.Ocean => (Hex("#020B1C"), new[] { Hex("#00B4D8"), Hex("#0077B6"), Hex("#48CAE4"), Hex("#3A0CA3"), Hex("#90E0EF") }),
        _ => (Hex("#060818"), new[] { Hex("#0078D4"), Hex("#7B4DFF"), Hex("#2BB8F0"), Hex("#C239B3"), Hex("#4F6BED") }),
    };

    private sealed record Glow(Ellipse Shape, TranslateTransform Move, double Size,
                               double SpeedX, double SpeedY, double PhaseX, double PhaseY, double RangeX, double RangeY);

    private void AddAurora(double dim, int? insertAt = null, SaverColors? palette = null)
    {
        var (background, colors) = GetPalette(palette ?? _options.Colors);
        var canvas = new Canvas { Background = Frozen(new SolidColorBrush(background)), IsHitTestVisible = false };
        var glows = new List<Glow>();

        foreach (var color in colors)
        {
            var size = H * (0.95 + _random.NextDouble() * 0.6);
            var brush = new RadialGradientBrush();
            brush.GradientStops.Add(new GradientStop(WithAlpha(color, 1.0), 0));
            brush.GradientStops.Add(new GradientStop(WithAlpha(color, 0.55), 0.4));
            brush.GradientStops.Add(new GradientStop(WithAlpha(color, 0), 1));
            brush.Freeze();

            var move = new TranslateTransform();
            var shape = new Ellipse { Width = size, Height = size, Fill = brush, RenderTransform = move };
            canvas.Children.Add(shape);
            glows.Add(new Glow(shape, move, size,
                SpeedX: 0.06 + _random.NextDouble() * 0.1,
                SpeedY: 0.05 + _random.NextDouble() * 0.09,
                PhaseX: _random.NextDouble() * Math.PI * 2,
                PhaseY: _random.NextDouble() * Math.PI * 2,
                RangeX: 0.28 + _random.NextDouble() * 0.17,
                RangeY: 0.22 + _random.NextDouble() * 0.16));
        }

        void Place(double t)
        {
            foreach (var g in glows)
            {
                g.Move.X = W * (0.5 + g.RangeX * Math.Sin(t * g.SpeedX + g.PhaseX)) - g.Size / 2;
                g.Move.Y = H * (0.5 + g.RangeY * Math.Cos(t * g.SpeedY + g.PhaseY)) - g.Size / 2;
                g.Shape.Opacity = 0.78 + 0.2 * Math.Sin(t * 0.11 + g.PhaseX);
            }
        }

        Place(0);
        _frameHandlers.Add(Place);

        var index = insertAt ?? _root.Children.Count;
        _root.Children.Insert(index, canvas);
        if (dim > 0)
        {
            _root.Children.Insert(index + 1, new Rectangle
            {
                Fill = Frozen(new SolidColorBrush(Color.FromArgb((byte)(dim * 255), 0, 0, 0))),
                IsHitTestVisible = false,
            });
        }
    }

    // ----- Clock -----

    /// <summary>A soft, blurred copy of the desktop wallpaper, like the Windows 11 sign-in screen.</summary>
    private bool AddWallpaperBackground()
    {
        if (ScreenSaverSettingsStore.GetWallpaperPath() is not { } path
            || PictureLoader.TryLoad(path, new Size(96, 96)) is not { } small)
        {
            return false;
        }

        var zoom = new ScaleTransform(1.15, 1.15);
        var image = new Image
        {
            Source = small,
            Stretch = Stretch.UniformToFill,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = zoom,
            Effect = new BlurEffect { Radius = 24, RenderingBias = RenderingBias.Performance },
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        _root.Children.Add(image);

        // A slow breathing zoom keeps it alive.
        var breathe = new DoubleAnimation(1.15, 1.3, TimeSpan.FromSeconds(40))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = Smooth,
        };
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, breathe);
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, breathe);

        var shade = new LinearGradientBrush(Color.FromArgb(0x40, 0, 0, 0), Color.FromArgb(0x8C, 0, 0, 0), 90);
        _root.Children.Add(new Rectangle { Fill = Frozen(shade), IsHitTestVisible = false });
        return true;
    }

    private void AddBigClock()
    {
        var time = Text(DisplayFont, 230, FontWeights.SemiBold);
        var designator = Text(DisplayFont, 64, FontWeights.SemiBold);
        designator.Margin = new Thickness(20, 0, 0, 40);
        designator.VerticalAlignment = VerticalAlignment.Bottom;
        var date = Text(BodyFont, 50, FontWeights.Normal);
        date.HorizontalAlignment = HorizontalAlignment.Center;
        date.Opacity = 0.9;

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(time);
        row.Children.Add(designator);

        var drift = new TranslateTransform();
        var panel = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = drift,
            Effect = Shadow(),
        };
        panel.Children.Add(row);
        panel.Children.Add(date);
        _root.Children.Add(panel);

        void Update()
        {
            var now = DateTime.Now;
            var (clock, ampm) = TimeText.Split(now);
            time.Text = clock;
            designator.Text = ampm ?? string.Empty;
            designator.Visibility = ampm is null ? Visibility.Collapsed : Visibility.Visible;
            date.Text = TimeText.Date(now);
        }

        Update();
        Every(TimeSpan.FromSeconds(1), Update);

        // Glide to a new spot every so often so nothing burns into the screen.
        Every(TimeSpan.FromSeconds(40), () => GlideTo(drift, W * 0.16, H * 0.2, seconds: 8));
    }

    /// <summary>A small clock and date in the corner.</summary>
    private void AddCornerClock()
    {
        var time = Text(DisplayFont, 76, FontWeights.SemiBold);
        time.HorizontalAlignment = HorizontalAlignment.Right;
        var date = Text(BodyFont, 28, FontWeights.Normal);
        date.HorizontalAlignment = HorizontalAlignment.Right;
        date.Opacity = 0.9;

        var drift = new TranslateTransform();
        var panel = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 84, 72),
            RenderTransform = drift,
            Effect = Shadow(),
            IsHitTestVisible = false,
        };
        panel.Children.Add(time);
        panel.Children.Add(date);
        _root.Children.Add(panel);

        void Update()
        {
            var now = DateTime.Now;
            var (clock, ampm) = TimeText.Split(now);
            time.Text = ampm is null ? clock : $"{clock} {ampm}";
            date.Text = TimeText.Date(now);
        }

        Update();
        Every(TimeSpan.FromSeconds(1), Update);
        Every(TimeSpan.FromSeconds(60), () => GlideTo(drift, 24, 18, seconds: 4));
    }

    // ----- Custom design (made in the designer) -----

    private void AddDesign()
    {
        var design = _options.Design;
        switch (design.Background)
        {
            case DesignBackground.Wallpaper when AddWallpaperBackground():
            case DesignBackground.Picture when AddPictureBackground(design.BackgroundPicture):
                break;
            case DesignBackground.Solid:
                _root.Children.Add(new Rectangle { Fill = DesignRenderer.BrushFrom(design.SolidColor, Colors.Black), IsHitTestVisible = false });
                break;
            default:
                AddAurora(dim: 0, palette: design.Colors);
                break;
        }

        var drift = new TranslateTransform();
        var canvas = new Canvas { IsHitTestVisible = false, RenderTransform = drift };
        var placed = new List<(FrameworkElement Element, DesignItem Item)>();
        var now = DateTime.Now;
        foreach (var item in design.Items)
        {
            // Each thing says which screen it's on. Older designs don't, and then the clock and date
            // follow "Show the time on".
            var shows = item.Screen is null ? !item.ShowsTime || _showTime : item.ShowsOn(_screenKey);
            if (!shows)
            {
                continue;
            }

            var element = DesignRenderer.Create(item, now);
            canvas.Children.Add(element);
            placed.Add((element, item));
        }

        void Layout()
        {
            foreach (var (element, item) in placed)
            {
                DesignRenderer.Place(element, item, W, H);
            }
        }

        Layout();
        _shapeChanged += Layout;
        _root.Children.Add(canvas);

        var live = placed.Where(p => p.Item.ShowsTime && p.Element is TextBlock).ToList();
        if (live.Count > 0)
        {
            Every(TimeSpan.FromSeconds(1), () =>
            {
                var time = DateTime.Now;
                foreach (var (element, item) in live)
                {
                    ((TextBlock)element).Text = DesignRenderer.TextFor(item, time);
                }
            });
        }

        if (design.Drift)
        {
            Every(TimeSpan.FromSeconds(30), () => GlideTo(drift, W * 0.02, H * 0.025, seconds: 6));
        }
    }

    /// <summary>A picture of your choice filling the screen, with a very slow zoom.</summary>
    private bool AddPictureBackground(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || PictureLoader.TryLoad(path, _pictureSize) is not { } picture)
        {
            return false;
        }

        var zoom = new ScaleTransform(1, 1);
        var image = new Image
        {
            Source = picture,
            Stretch = Stretch.UniformToFill,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = zoom,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        _root.Children.Add(image);

        var breathe = new DoubleAnimation(1.0, 1.06, TimeSpan.FromSeconds(60))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = Smooth,
        };
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, breathe);
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, breathe);
        return true;
    }

    // ----- Slideshow -----

    private void AddSlideshow()
    {
        _slides = new Grid { ClipToBounds = true };
        _root.Children.Add(_slides);

        _caption = Text(BodyFont, 34, FontWeights.SemiBold);
        _caption.HorizontalAlignment = HorizontalAlignment.Left;
        _caption.VerticalAlignment = VerticalAlignment.Bottom;
        _caption.Margin = new Thickness(84, 0, 0, 80);
        _caption.MaxWidth = 900;
        _caption.TextTrimming = TextTrimming.CharacterEllipsis;
        _caption.Opacity = 0;
        _caption.Effect = Shadow();
        _root.Children.Add(_caption);

        _ = LoadSlideshowAsync();
    }

    private async Task LoadSlideshowAsync()
    {
        var folder = _options.EffectivePhotoFolder;
        var files = await Task.Run(() => PictureLoader.Find(folder));

        if (files.Count == 0)
        {
            AddAurora(dim: 0.3, insertAt: 0);
            var name = IOPath.GetFileName(folder.TrimEnd('\\'));
            var note = Text(BodyFont, 44, FontWeights.SemiBold);
            note.Text = string.IsNullOrEmpty(name) ? "No pictures found" : $"No pictures found in {name}";
            note.HorizontalAlignment = HorizontalAlignment.Center;
            note.VerticalAlignment = VerticalAlignment.Center;
            note.Effect = Shadow();
            _root.Children.Add(note);
            return;
        }

        if (_options.Shuffle)
        {
            files = files.OrderBy(_ => _random.Next()).ToList();
        }

        _pictures = files;
        await ShowNextPictureAsync();
        Every(TimeSpan.FromSeconds(_options.SlideSeconds), () => _ = ShowNextPictureAsync());
    }

    private async Task ShowNextPictureAsync()
    {
        if (_loadingPicture || _pictures.Count == 0)
        {
            return;
        }

        _loadingPicture = true;
        try
        {
            // Allow a little extra resolution for the slow zoom.
            var fit = new Size(_pictureSize.Width * 1.12, _pictureSize.Height * 1.12);

            // Skip past a few unreadable files if there are any.
            for (var attempt = 0; attempt < Math.Min(5, _pictures.Count); attempt++)
            {
                var path = _pictures[_pictureIndex++ % _pictures.Count];
                var (picture, backdrop) = await Task.Run(() =>
                    (PictureLoader.TryLoad(path, fit), PictureLoader.TryLoad(path, new Size(48, 48))));
                if (picture is not null)
                {
                    ShowSlide(picture, backdrop, PictureLoader.CaptionFor(path));
                    return;
                }
            }
        }
        finally
        {
            _loadingPicture = false;
        }
    }

    private void ShowSlide(BitmapSource picture, BitmapSource? backdrop, string? caption)
    {
        if (_slides is null)
        {
            return;
        }

        var slide = new Grid { Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };

        // Pictures that aren't the shape of the screen sit on a blurred copy of themselves instead of black bars.
        if (backdrop is not null)
        {
            var blurred = new Image
            {
                Source = backdrop,
                Stretch = Stretch.UniformToFill,
                Effect = new BlurEffect { Radius = 20, RenderingBias = RenderingBias.Performance },
            };
            RenderOptions.SetBitmapScalingMode(blurred, BitmapScalingMode.HighQuality);
            slide.Children.Add(blurred);
            slide.Children.Add(new Rectangle { Fill = Frozen(new SolidColorBrush(Color.FromArgb(0x73, 0, 0, 0))) });
        }

        var image = new Image { Source = picture, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        slide.Children.Add(image);

        // A slow zoom and pan (the "Ken Burns" effect).
        var zoom = new ScaleTransform();
        var pan = new TranslateTransform();
        slide.RenderTransform = new TransformGroup { Children = { zoom, pan } };
        _slides.Children.Add(slide);

        var life = TimeSpan.FromSeconds(_options.SlideSeconds + 3);
        var zoomIn = _random.Next(2) == 0;
        var zoomAnimation = new DoubleAnimation(zoomIn ? 1.0 : 1.1, zoomIn ? 1.1 : 1.0, life);
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, zoomAnimation);
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, zoomAnimation);
        pan.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(RandomOffset(40), RandomOffset(40), life));
        pan.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(RandomOffset(24), RandomOffset(24), life));

        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.6)) { EasingFunction = Smooth };
        fadeIn.Completed += (_, _) =>
        {
            // Drop the slides underneath once the new one covers them.
            while (_slides.Children.Count > 1 && !ReferenceEquals(_slides.Children[0], slide))
            {
                _slides.Children.RemoveAt(0);
            }
        };
        slide.BeginAnimation(OpacityProperty, fadeIn);

        if (_caption is not null)
        {
            var text = _options.ShowCaptions ? caption : null;
            var fadeOut = new DoubleAnimation(0, TimeSpan.FromSeconds(0.5));
            fadeOut.Completed += (_, _) =>
            {
                if (text is not null)
                {
                    _caption.Text = text;
                    _caption.BeginAnimation(OpacityProperty, new DoubleAnimation(0.95, TimeSpan.FromSeconds(1.0)));
                }
            };
            _caption.BeginAnimation(OpacityProperty, fadeOut);
        }
    }

    // ----- Messages -----

    private void AddMessages()
    {
        var heading = Text(BodyFont, 30, FontWeights.SemiBold);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        heading.Margin = new Thickness(0, 0, 0, 24);
        heading.Opacity = 0.8;

        var body = Text(DisplayFont, 66, FontWeights.SemiBold);
        body.HorizontalAlignment = HorizontalAlignment.Center;
        body.TextAlignment = TextAlignment.Center;
        body.TextWrapping = TextWrapping.Wrap;
        body.MaxWidth = 1300;

        var drift = new TranslateTransform();
        var panel = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = drift,
            Effect = Shadow(),
            Opacity = 0,
        };
        panel.Children.Add(heading);
        panel.Children.Add(body);
        _root.Children.Add(panel);

        var playlist = BuildPlaylist();
        var index = 0;

        void ShowCurrent()
        {
            var (title, text) = playlist[index++ % playlist.Count];
            heading.Text = title ?? string.Empty;
            heading.Visibility = title is null ? Visibility.Collapsed : Visibility.Visible;
            body.Text = text;

            // Each message rises gently into place, near the middle (a small shift each time so nothing burns in).
            var y = RandomOffset(H * 0.03);
            drift.X = RandomOffset(W * 0.015);
            drift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y + 30, y, TimeSpan.FromSeconds(1.2)) { EasingFunction = Smooth });
            panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.2)) { EasingFunction = Smooth });
        }

        void Next()
        {
            var fadeOut = new DoubleAnimation(0, TimeSpan.FromSeconds(0.7)) { EasingFunction = Smooth };
            fadeOut.Completed += (_, _) => ShowCurrent();
            panel.BeginAnimation(OpacityProperty, fadeOut);
        }

        ShowCurrent();
        if (playlist.Count > 1)
        {
            Every(TimeSpan.FromSeconds(_options.MessageSeconds), Next);
        }
    }

    /// <summary>Your messages in order, taking turns with "Did you know?" facts if those are on.</summary>
    private List<(string? Title, string Text)> BuildPlaylist()
    {
        var own = _options.Messages.Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => ((string?)null, m.Trim())).ToList();
        var facts = _options.IncludeFunFacts
            ? FunFacts.All.OrderBy(_ => _random.Next()).Select(f => ((string?)"Did you know?", f)).ToList()
            : new List<(string?, string)>();

        if (own.Count == 0 && facts.Count == 0)
        {
            return new() { (null, "Add your own messages in Screen Saver Settings.") };
        }

        if (own.Count == 0 || facts.Count == 0)
        {
            return own.Count > 0 ? own : facts;
        }

        var mixed = new List<(string?, string)>();
        for (var i = 0; i < facts.Count; i++)
        {
            mixed.Add(own[i % own.Count]);
            mixed.Add(facts[i]);
        }

        return mixed;
    }

    // ----- Helpers -----

    private void GlideTo(TranslateTransform transform, double rangeX, double rangeY, double seconds)
    {
        var duration = TimeSpan.FromSeconds(seconds);
        transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(RandomOffset(rangeX), duration) { EasingFunction = Smooth });
        transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(RandomOffset(rangeY), duration) { EasingFunction = Smooth });
    }

    private double RandomOffset(double range) => (_random.NextDouble() * 2 - 1) * range;

    private static TextBlock Text(FontFamily font, double size, FontWeight weight)
    {
        var text = new TextBlock
        {
            FontFamily = font,
            FontSize = size,
            FontWeight = weight,
            Foreground = Brushes.White,
            IsHitTestVisible = false,
        };

        // The scene is scaled, so lay text out at its ideal shape rather than snapping it to pixels.
        TextOptions.SetTextFormattingMode(text, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(text, TextRenderingMode.Grayscale);
        return text;
    }

    private static DropShadowEffect Shadow() => new()
    {
        BlurRadius = 28,
        ShadowDepth = 0,
        Opacity = 0.5,
        Color = Colors.Black,
        RenderingBias = RenderingBias.Performance,
    };

    private static Color Hex(string value) => (Color)ColorConverter.ConvertFromString(value);

    private static Color WithAlpha(Color color, double alpha) => Color.FromArgb((byte)(alpha * 255), color.R, color.G, color.B);

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static IEasingFunction Freeze(EasingFunctionBase ease)
    {
        ease.Freeze();
        return ease;
    }
}
