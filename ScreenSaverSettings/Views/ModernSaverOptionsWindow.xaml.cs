using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using ScreenSaverSettings.Screensaver;
using ScreenSaverSettings.Services;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ScreenSaverSettings.Views;

public partial class ModernSaverOptionsWindow : FluentWindow
{
    private readonly DispatcherTimer _previewDelay;
    private readonly List<MonitorInfo> _monitors = Monitors.GetAll();
    private ModernSaverOptions _options;
    private bool _loading = true;
    private CancellationTokenSource? _countCancel;

    public ModernSaverOptionsWindow()
    {
        InitializeComponent();
        WindowSizing.FitToWorkArea(this);

        PaintSwatch(BloomColors, SaverColors.Bloom);
        PaintSwatch(SunsetColors, SaverColors.Sunset);
        PaintSwatch(ForestColors, SaverColors.Forest);
        PaintSwatch(OceanColors, SaverColors.Ocean);

        // Typing a message updates the preview after a short pause instead of on every key.
        _previewDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _previewDelay.Tick += (_, _) =>
        {
            _previewDelay.Stop();
            RefreshPreview();
        };

        _options = ModernSaverOptions.Load();
        ShowOptions();

        PreviewFrame.SizeChanged += (_, _) => ClipPreview();
        Loaded += (_, _) =>
        {
            SystemThemeWatcher.Watch(this, WindowBackdropType.Mica, updateAccents: true);
            ClipPreview();
            RefreshPreview();
        };
        Closed += (_, _) =>
        {
            _countCancel?.Cancel();
            _previewDelay.Stop();
            PreviewContent.Content = null;
        };
    }

    /// <summary>True once the user saved; the caller refreshes its own preview.</summary>
    public bool Saved { get; private set; }

    private SaverStyle SelectedStyle =>
        ClockStyle.IsChecked == true ? SaverStyle.Clock
        : PhotosStyle.IsChecked == true ? SaverStyle.Slideshow
        : MessagesStyle.IsChecked == true ? SaverStyle.Messages
        : CustomStyle.IsChecked == true ? SaverStyle.Custom
        : SaverStyle.Aurora;

    private SaverColors SelectedColors =>
        SunsetColors.IsChecked == true ? SaverColors.Sunset
        : ForestColors.IsChecked == true ? SaverColors.Forest
        : OceanColors.IsChecked == true ? SaverColors.Ocean
        : SaverColors.Bloom;

    /// <summary>Puts the options into the page.</summary>
    private void ShowOptions()
    {
        _loading = true;

        (_options.Style switch
        {
            SaverStyle.Clock => ClockStyle,
            SaverStyle.Slideshow => PhotosStyle,
            SaverStyle.Messages => MessagesStyle,
            SaverStyle.Custom => CustomStyle,
            _ => AuroraStyle,
        }).IsChecked = true;

        (_options.Colors switch
        {
            SaverColors.Sunset => SunsetColors,
            SaverColors.Forest => ForestColors,
            SaverColors.Ocean => OceanColors,
            _ => BloomColors,
        }).IsChecked = true;

        WallpaperToggle.IsChecked = _options.ClockUsesWallpaper;
        ShowClockToggle.IsChecked = _options.ShowClock;
        ShuffleToggle.IsChecked = _options.Shuffle;
        CaptionsToggle.IsChecked = _options.ShowCaptions;
        FactsToggle.IsChecked = _options.IncludeFunFacts;
        MessagesBox.Text = string.Join(Environment.NewLine, _options.Messages);
        SelectSeconds(SlideSecondsCombo, _options.SlideSeconds);
        SelectSeconds(MessageSecondsCombo, _options.MessageSeconds);
        ShowScreenChoices(TimeScreensCombo, _options.TimeScreens);
        ShowScreenChoices(MessageScreensCombo, _options.MessageScreens);
        ShowFolder();

        _loading = false;
        UpdateSections();
    }

    /// <summary>Reads the page back into the options.</summary>
    private void ReadOptions()
    {
        _options.Style = SelectedStyle;
        _options.Colors = SelectedColors;
        _options.ClockUsesWallpaper = WallpaperToggle.IsChecked == true;
        _options.ShowClock = ShowClockToggle.IsChecked == true;
        _options.Shuffle = ShuffleToggle.IsChecked == true;
        _options.ShowCaptions = CaptionsToggle.IsChecked == true;
        _options.IncludeFunFacts = FactsToggle.IsChecked == true;
        _options.SlideSeconds = SelectedSeconds(SlideSecondsCombo, _options.SlideSeconds);
        _options.MessageSeconds = SelectedSeconds(MessageSecondsCombo, _options.MessageSeconds);
        if (TimeScreensCombo.SelectedItem is ComboBoxItem { Tag: string screens })
        {
            _options.TimeScreens = screens;
        }

        if (MessageScreensCombo.SelectedItem is ComboBoxItem { Tag: string messageScreens })
        {
            _options.MessageScreens = messageScreens;
        }
        _options.Messages = MessagesBox.Text
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList();
    }

    /// <summary>Only show the settings that matter for the chosen style.</summary>
    private void UpdateSections()
    {
        var style = SelectedStyle;
        PhotosSection.Visibility = style == SaverStyle.Slideshow ? Visibility.Visible : Visibility.Collapsed;
        MessagesSection.Visibility = style == SaverStyle.Messages ? Visibility.Visible : Visibility.Collapsed;
        CustomSection.Visibility = style == SaverStyle.Custom ? Visibility.Visible : Visibility.Collapsed;
        WallpaperCard.Visibility = style == SaverStyle.Clock ? Visibility.Visible : Visibility.Collapsed;
        ShowClockCard.Visibility = style is SaverStyle.Clock or SaverStyle.Custom ? Visibility.Collapsed : Visibility.Visible;

        // Only with two or more screens, and only when there's a time to show.
        var showsTime = style switch
        {
            SaverStyle.Clock => true,
            // Each thing in a custom design picks its own screen in the designer.
            SaverStyle.Custom => false,
            _ => ShowClockToggle.IsChecked == true,
        };
        TimeScreensCard.Visibility = _monitors.Count > 1 && showsTime ? Visibility.Visible : Visibility.Collapsed;
        MessageScreensCard.Visibility = _monitors.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

        // Photos fill the screen, and the clock may sit on your wallpaper, so the colors don't always show.
        var colorsShow = style is SaverStyle.Aurora or SaverStyle.Messages
                         || (style == SaverStyle.Clock && WallpaperToggle.IsChecked != true);
        ColorsCard.Visibility = style is SaverStyle.Slideshow or SaverStyle.Custom ? Visibility.Collapsed : Visibility.Visible;
        LookHeader.Visibility = style == SaverStyle.Custom && TimeScreensCard.Visibility != Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        ColorsCard.IsEnabled = colorsShow;
        ColorsDescription.Text = colorsShow
            ? "The glow that drifts across the screen"
            : "Turn off Wallpaper background to use these colors";
    }

    private void Option_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        UpdateSections();
        ReadOptions();
        RefreshPreview();
    }

    private void MessagesBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _previewDelay.Stop();
        _previewDelay.Start();
    }

    private void RefreshPreview()
    {
        if (!IsLoaded)
        {
            return;
        }

        ReadOptions();
        PreviewContent.Content = new SaverScene(_options, new Size(640, 360), isPreview: true);
    }

    /// <summary>Rounds the preview's corners to match its frame.</summary>
    private void ClipPreview()
    {
        var inner = new Rect(0, 0, Math.Max(0, PreviewFrame.ActualWidth - 2), Math.Max(0, PreviewFrame.ActualHeight - 2));
        PreviewContent.Clip = new RectangleGeometry(inner, 7, 7);
    }

    private void OpenDesigner_Click(object sender, RoutedEventArgs e)
    {
        ReadOptions();
        var designer = new DesignerWindow(_options) { Owner = this };
        designer.ShowDialog();
        if (designer.Saved)
        {
            _options.Design = designer.Design.Clone();
            UpdateSections();
            RefreshPreview();
        }
    }

    private void FullPreview_Click(object sender, RoutedEventArgs e)
    {
        ReadOptions();
        SaverLauncher.ShowFullScreen(_options.Clone());
    }

    // ----- Screens -----

    /// <summary>"All screens", "Main screen only", then one entry per other screen ("Left screen only").</summary>
    /// <summary>Fills a "Show ... on" list: all screens, the main one, or one other screen.</summary>
    private void ShowScreenChoices(ComboBox combo, string saved)
    {
        combo.Items.Clear();
        combo.Items.Add(new ComboBoxItem { Content = "All screens", Tag = ModernSaverOptions.AllScreens });
        combo.Items.Add(new ComboBoxItem { Content = "Main screen only", Tag = ModernSaverOptions.MainScreen });
        foreach (var monitor in _monitors.Where(m => !m.IsPrimary))
        {
            combo.Items.Add(new ComboBoxItem { Content = $"{monitor.Label} only", Tag = monitor.DeviceName });
        }

        var current = combo.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(i => string.Equals((string)i.Tag, saved, StringComparison.OrdinalIgnoreCase));
        if (current is null)
        {
            // A screen that's unplugged right now: keep the choice rather than quietly changing it.
            current = new ComboBoxItem { Content = "A screen that isn't connected", Tag = saved };
            combo.Items.Add(current);
        }

        combo.SelectedItem = current;
    }

    // ----- Photos folder -----

    private void ShowFolder()
    {
        var folder = _options.EffectivePhotoFolder;
        var isDefault = string.IsNullOrWhiteSpace(_options.PhotoFolder);
        FolderNameText.Text = isDefault ? "Pictures (default)" : Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } name ? name : folder;
        FolderPathText.Text = folder;
        DefaultFolderButton.Visibility = isDefault ? Visibility.Collapsed : Visibility.Visible;
        _ = CountPicturesAsync(folder);
    }

    private async Task CountPicturesAsync(string folder)
    {
        _countCancel?.Cancel();
        var cts = new CancellationTokenSource();
        _countCancel = cts;

        CountIcon.Symbol = SymbolRegular.Image24;
        CountIcon.SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush");
        CountText.SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush");
        CountText.Text = "Looking for pictures…";

        int count;
        try
        {
            count = await Task.Run(() => PictureLoader.Find(folder).Count, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            CountText.Text = "Pictures in this folder can't be read right now";
            return;
        }

        if (cts.IsCancellationRequested)
        {
            return;
        }

        if (count == 0)
        {
            CountIcon.Symbol = SymbolRegular.Warning24;
            CountIcon.SetResourceReference(ForegroundProperty, "SystemFillColorCautionBrush");
            CountText.SetResourceReference(ForegroundProperty, "SystemFillColorCautionBrush");
            CountText.Text = "No pictures found here. Add some, or choose another folder.";
        }
        else
        {
            CountText.Text = count == 1 ? "1 picture" : $"{count:N0}{(count >= 5000 ? "+" : string.Empty)} pictures (subfolders included)";
        }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose a folder of pictures",
            InitialDirectory = _options.EffectivePhotoFolder,
        };

        if (dialog.ShowDialog(this) == true)
        {
            _options.PhotoFolder = dialog.FolderName;
            ShowFolder();
            RefreshPreview();
        }
    }

    private void DefaultFolder_Click(object sender, RoutedEventArgs e)
    {
        _options.PhotoFolder = null;
        ShowFolder();
        RefreshPreview();
    }

    // ----- Footer -----

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        // Settings go back to normal, but a design you made is your work: keep it.
        _options = new ModernSaverOptions { Design = _options.Design };
        ShowOptions();
        RefreshPreview();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ReadOptions();
        try
        {
            _options.Save();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            ErrorText.Text = $"Couldn't save: {ex.Message}";
            return;
        }

        Saved = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    // ----- Helpers -----

    private static void PaintSwatch(Control swatch, SaverColors colors)
    {
        var (_, glows) = SaverScene.GetPalette(colors);
        var brush = new LinearGradientBrush(glows[0], glows[1], 45);
        brush.GradientStops.Insert(1, new GradientStop(glows[2], 0.5));
        brush.Freeze();
        swatch.Background = brush;
    }

    private static void SelectSeconds(ComboBox combo, int seconds)
    {
        var items = combo.Items.OfType<ComboBoxItem>().ToList();
        combo.SelectedItem = items
            .OrderBy(item => Math.Abs(int.Parse((string)item.Tag) - seconds))
            .First();
    }

    private static int SelectedSeconds(ComboBox combo, int fallback) =>
        combo.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var seconds) ? seconds : fallback;
}
