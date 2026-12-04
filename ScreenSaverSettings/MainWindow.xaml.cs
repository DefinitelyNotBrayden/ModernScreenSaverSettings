using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using ScreenSaverSettings.Screensaver;
using ScreenSaverSettings.Services;
using ScreenSaverSettings.Views;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ScreenSaverSettings;

public partial class MainWindow : FluentWindow
{
    private IReadOnlyList<ScreenSaverInfo> _savers = Array.Empty<ScreenSaverInfo>();
    private ScreenSaverSettingsState _saved;
    private readonly string? _preselectPath;
    private bool _loading = true;
    private bool _externalRunning;
    private AvailableUpdate? _update;

    /// <param name="preselectPath">A screen saver to pick straight away (right-click › Install on a .scr file).</param>
    public MainWindow(string? preselectPath = null)
    {
        InitializeComponent();
        _preselectPath = preselectPath;
        VersionText.Text = $"Version {AppInfo.Version}";
        _saved = ScreenSaverSettingsStore.Load();
        WindowSizing.FitToWorkArea(this);

        Loaded += OnLoaded;
        Closed += (_, _) =>
        {
            PreviewHost.Stop();
            ModernPreview.Content = null;
        };
    }

    private ScreenSaverInfo SelectedSaver => SaverCombo.SelectedItem as ScreenSaverInfo ?? ScreenSaverInfo.None;

    private int WaitMinutes => (int)Math.Clamp(Math.Round(WaitBox.Value ?? _saved.WaitMinutes), 1, 9999);

    private bool RequireSignIn => SecureToggle.IsChecked == true;

    private ScreenSaverSettingsState CurrentState => new(SelectedSaver.Path, WaitMinutes, RequireSignIn);

    private bool HasChanges =>
        !ScreenSaverCatalog.SamePath(SelectedSaver.Path, _saved.SaverPath)
        || WaitMinutes != _saved.WaitMinutes
        || RequireSignIn != _saved.RequireSignIn;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Follow light/dark mode and accent colour changes while the window is open.
        SystemThemeWatcher.Watch(this, WindowBackdropType.Mica, updateAccents: true);

        LoadWallpaper();
        ShowUpdateSettings();
        _ = CheckForUpdateAsync();

        var savers = ScreenSaverCatalog.Discover(_saved.SaverPath).ToList();

        ScreenSaverInfo? preselected = null;
        if (_preselectPath is not null)
        {
            preselected = savers.FirstOrDefault(s => s.Path is not null && ScreenSaverCatalog.SamePath(s.Path, _preselectPath));
            if (preselected is null && ScreenSaverCatalog.NormalizePath(_preselectPath) is { } full && File.Exists(full))
            {
                preselected = ScreenSaverCatalog.Create(full);
                savers.Add(preselected);
            }
        }

        _savers = savers;
        SaverCombo.ItemsSource = _savers;
        SaverCombo.SelectedItem = preselected
            ?? _savers.FirstOrDefault(s => ScreenSaverCatalog.SamePath(s.Path, _saved.SaverPath))
            ?? ScreenSaverInfo.None;
        WaitBox.Value = _saved.WaitMinutes;
        SecureToggle.IsChecked = _saved.RequireSignIn;

        _loading = false;
        RefreshUi(restartPreview: true);
    }

    private void RefreshUi(bool restartPreview)
    {
        if (_loading)
        {
            return;
        }

        var saver = SelectedSaver;

        SelectedNameText.Text = saver.DisplayName;
        SelectedDescriptionText.Text = saver.Description;

        var hasOptions = saver.OptionsKind != ScreenSaverOptionsKind.NoOptions;
        PreviewButton.IsEnabled = !saver.IsNone && !_externalRunning;
        SettingsButton.IsEnabled = hasOptions && !_externalRunning;
        NoOptionsText.Visibility = !saver.IsNone && !hasOptions ? Visibility.Visible : Visibility.Collapsed;
        WaitCard.IsEnabled = !saver.IsNone;
        SecureCard.IsEnabled = !saver.IsNone;

        if (saver.IsNone)
        {
            StatusIcon.Symbol = SymbolRegular.Info24;
            StatusText.Text = "Screen saver is off";
        }
        else
        {
            StatusIcon.Symbol = SymbolRegular.Timer24;
            StatusText.Text = $"Starts after {DescribeMinutes(WaitMinutes)} of inactivity"
                + (RequireSignIn ? "  ·  Sign-in required" : string.Empty);
        }

        if (restartPreview && !_externalRunning)
        {
            ShowPreview(saver);
        }

        var changed = HasChanges;
        ApplyButton.IsEnabled = changed;
        FooterStatusText.Text = changed ? "You have changes that haven't been applied" : string.Empty;
    }

    private void ShowPreview(ScreenSaverInfo saver)
    {
        if (saver.OptionsKind == ScreenSaverOptionsKind.Modern)
        {
            // Our own screen saver draws its preview right inside this window.
            PreviewHost.Stop();
            PreviewHost.Visibility = Visibility.Collapsed;
            ModernPreview.Content = new SaverScene(ModernSaverOptions.Load(), new Size(540, 300), isPreview: true);
            ModernPreview.Visibility = Visibility.Visible;
            return;
        }

        ModernPreview.Content = null;
        ModernPreview.Visibility = Visibility.Collapsed;

        if (saver.IsNone)
        {
            PreviewHost.Stop();
            PreviewHost.Visibility = Visibility.Collapsed;
        }
        else
        {
            PreviewHost.Visibility = Visibility.Visible;
            PreviewHost.Play(saver.Path!);
        }
    }

    private static string DescribeMinutes(int minutes)
    {
        if (minutes < 60)
        {
            return minutes == 1 ? "1 minute" : $"{minutes} minutes";
        }

        var hours = minutes / 60;
        var rest = minutes % 60;
        var hourText = hours == 1 ? "1 hour" : $"{hours} hours";
        return rest == 0 ? hourText : $"{hourText} {rest} min";
    }

    private void SaverCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshUi(restartPreview: true);

    private void WaitBox_ValueChanged(object sender, RoutedEventArgs e) => RefreshUi(restartPreview: false);

    private void SecureToggle_Changed(object sender, RoutedEventArgs e) => RefreshUi(restartPreview: false);

    private async void PreviewButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedSaver.OptionsKind == ScreenSaverOptionsKind.Modern)
        {
            SaverLauncher.ShowFullScreen(ModernSaverOptions.Load());
        }
        else if (SelectedSaver.Path is { } path)
        {
            await RunScreenSaverAsync(path, "/s");
        }
    }

    private async void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var saver = SelectedSaver;
        if (saver.Path is not { } path)
        {
            return;
        }

        switch (saver.OptionsKind)
        {
            case ScreenSaverOptionsKind.Text3D:
                ShowOptionsWindow(new Text3DOptionsWindow());
                break;

            case ScreenSaverOptionsKind.Photos:
                ShowOptionsWindow(new PhotosOptionsWindow());
                break;

            case ScreenSaverOptionsKind.Modern:
                ShowOptionsWindow(new ModernSaverOptionsWindow());
                break;

            case ScreenSaverOptionsKind.External:
                // Third-party screen savers bring their own settings window.
                var owner = new WindowInteropHelper(this).Handle;
                await RunScreenSaverAsync(path, $"/c:{owner.ToInt64()}");
                break;
        }
    }

    private void ShowOptionsWindow(Window window)
    {
        window.Owner = this;
        window.ShowDialog();

        var saved = window switch
        {
            Text3DOptionsWindow t => t.Saved,
            PhotosOptionsWindow p => p.Saved,
            ModernSaverOptionsWindow m => m.Saved,
            _ => false,
        };

        // The screen saver reads its options when it starts, so restart the preview to show the changes.
        if (saved && !SelectedSaver.IsNone)
        {
            if (SelectedSaver.OptionsKind == ScreenSaverOptionsKind.Modern)
            {
                ShowPreview(SelectedSaver);
            }
            else
            {
                PreviewHost.Restart();
            }
        }
    }

    /// <summary>Runs the screen saver full screen (/s) or its own settings dialog (/c), then resumes the live preview.</summary>
    private async Task RunScreenSaverAsync(string path, string arguments)
    {
        _externalRunning = true;
        PreviewHost.Stop();
        RefreshUi(restartPreview: false);

        try
        {
            using var process = Process.Start(new ProcessStartInfo(path, arguments) { UseShellExecute = false });
            if (process is not null)
            {
                await process.WaitForExitAsync();
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            FooterStatusText.Text = $"Couldn't open {SelectedSaver.DisplayName}: {ex.Message}";
        }
        finally
        {
            _externalRunning = false;
            RefreshUi(restartPreview: true);
        }
    }

    /// <summary>Adds a screen saver from anywhere (the classic dialog only lists ones in the Windows folder).</summary>
    private void AddSaver_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Add a screen saver",
            Filter = "Screen savers (*.scr)|*.scr",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var path = dialog.FileName;
        var saver = _savers.FirstOrDefault(s => s.Path is not null && ScreenSaverCatalog.SamePath(s.Path, path));
        if (saver is null)
        {
            try
            {
                AppSettings.AddExtraScreenSaver(path);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
            {
                // It still works for now; it just won't be remembered next time.
                FooterStatusText.Text = $"Couldn't remember this screen saver for next time: {ex.Message}";
            }

            saver = ScreenSaverCatalog.Create(path);
            _savers = _savers.Append(saver).ToList();
            SaverCombo.ItemsSource = _savers;
        }

        SaverCombo.SelectedItem = saver;
    }

    private void PowerSettings_Click(object sender, RoutedEventArgs e) => OpenSettingsPage("ms-settings:powersleep");

    private void OpenSettingsPage(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch (Win32Exception ex)
        {
            FooterStatusText.Text = $"Couldn't open Settings: {ex.Message}";
        }
    }

    // ----- Updates -----

    private void ShowUpdateSettings()
    {
        UpdatesSection.Visibility = Updater.Installed == InstallKind.NotInstalled ? Visibility.Collapsed : Visibility.Visible;
        AutoUpdateToggle.IsChecked = AppSettings.AutoUpdate;
    }

    private void AutoUpdateToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        try
        {
            AppSettings.AutoUpdate = AutoUpdateToggle.IsChecked == true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            FooterStatusText.Text = $"Couldn't save that: {ex.Message}";
        }
    }

    /// <summary>Looks for a newer version in the background; says nothing if it can't (offline, for example).</summary>
    private async Task CheckForUpdateAsync()
    {
        try
        {
            _update = await Task.Run(() => Updater.CheckAsync());
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException)
        {
            return;
        }

        if (_update is null)
        {
            return;
        }

        var installed = _update.Kind != InstallKind.NotInstalled;
        UpdateTitle.Text = $"Version {_update.VersionText} is available";
        UpdateDescription.Text = installed
            ? "Install it now. Screen Saver Settings reopens when it's done."
            : "This copy isn't installed, so it can't update itself. Get the new version from GitHub.";
        UpdateButton.Content = installed ? "Update now" : "Download";
        UpdateCard.Visibility = Visibility.Visible;
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_update is null)
        {
            return;
        }

        if (_update.Kind == InstallKind.NotInstalled)
        {
            Process.Start(new ProcessStartInfo(Updater.ReleasesPage) { UseShellExecute = true })?.Dispose();
            return;
        }

        // Keep changes that haven't been applied yet.
        if (HasChanges && !TryApply())
        {
            return;
        }

        UpdateButton.IsEnabled = false;
        try
        {
            var progress = new Progress<double>(done => UpdateDescription.Text = $"Downloading… {done:P0}");
            var installer = await Updater.DownloadAsync(_update, progress);
            UpdateDescription.Text = "Installing… Screen Saver Settings will reopen in a moment.";
            Updater.StartInstall(installer, _update.Kind, reopen: true);
            await Task.Delay(600);
            Application.Current.Shutdown();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException
                                       or InvalidDataException or UnauthorizedAccessException or Win32Exception)
        {
            UpdateDescription.Text = $"Couldn't update: {ex.Message}";
            UpdateButton.IsEnabled = true;
        }
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        if (!HasChanges || TryApply())
        {
            Close();
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) => Close();

    private void ApplyButton_Click(object sender, RoutedEventArgs e) => TryApply();

    private bool TryApply()
    {
        try
        {
            var state = CurrentState;
            ScreenSaverSettingsStore.Save(state);
            _saved = state;
            RefreshUi(restartPreview: false);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            FooterStatusText.Text = $"Couldn't save your settings: {ex.Message}";
            return false;
        }
    }

    private void LoadWallpaper()
    {
        var path = ScreenSaverSettingsStore.GetWallpaperPath();
        if (path is null)
        {
            return; // The gradient behind the image stays as a stand-in.
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.DecodePixelWidth = 600;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.EndInit();
            image.Freeze();
            WallpaperImage.Source = image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException
                                       or FormatException or UnauthorizedAccessException)
        {
            // Unreadable wallpaper: keep the gradient.
        }
    }
}
