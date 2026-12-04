using System.IO;
using System.Security;
using System.Windows;
using Microsoft.Win32;
using ScreenSaverSettings.Services;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ScreenSaverSettings.Views;

public partial class PhotosOptionsWindow : FluentWindow
{
    private static readonly HashSet<string> PictureExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".dib", ".gif", ".tif", ".tiff", ".jxr", ".wdp", ".heic", ".heif",
    };

    private const int CountLimit = 10_000;

    private readonly PhotosOptions _options;
    private CancellationTokenSource? _countCancel;

    public PhotosOptionsWindow()
    {
        InitializeComponent();
        WindowSizing.FitToWorkArea(this);

        _options = PhotosOptions.Load();
        SpeedCombo.SelectedIndex = (int)_options.Speed;
        ShuffleToggle.IsChecked = _options.Shuffle;
        ShowFolder();

        Loaded += (_, _) => SystemThemeWatcher.Watch(this, WindowBackdropType.Mica, updateAccents: true);
        Closed += (_, _) => _countCancel?.Cancel();
    }

    /// <summary>True once the user saved; the caller restarts the live preview.</summary>
    public bool Saved { get; private set; }

    private void ShowFolder()
    {
        FolderNameText.Text = _options.IsDefaultFolder ? "Pictures (default)" : _options.FolderDisplayName;
        FolderPathText.Text = _options.EffectiveFolderPath ?? "This location isn't a normal folder on this PC.";
        _ = CountPicturesAsync(_options.EffectiveFolderPath);
    }

    /// <summary>Counts pictures (subfolders included, like the screen saver) so it's obvious if a folder is empty.</summary>
    private async Task CountPicturesAsync(string? folder)
    {
        _countCancel?.Cancel();
        var cts = new CancellationTokenSource();
        _countCancel = cts;

        CountIcon.Symbol = SymbolRegular.Image24;
        CountText.SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush");
        CountIcon.SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush");

        if (folder is null || !Directory.Exists(folder))
        {
            CountText.Text = "Pictures in this location can't be counted";
            return;
        }

        CountText.Text = "Counting pictures…";
        int count;
        try
        {
            count = await Task.Run(() => CountPictures(folder, cts.Token), cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            CountText.Text = "Pictures in this folder can't be counted right now";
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
            CountText.Text = count >= CountLimit
                ? $"More than {CountLimit:N0} pictures (subfolders included)"
                : count == 1 ? "1 picture" : $"{count:N0} pictures (subfolders included)";
        }
    }

    private static int CountPictures(string folder, CancellationToken token)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };

        var count = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*", options))
        {
            token.ThrowIfCancellationRequested();
            if (PictureExtensions.Contains(Path.GetExtension(file)) && ++count >= CountLimit)
            {
                break;
            }
        }

        return count;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose a folder of pictures",
            InitialDirectory = _options.EffectiveFolderPath ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };

        if (dialog.ShowDialog(this) == true)
        {
            _options.SetFolder(dialog.FolderName);
            ErrorText.Text = string.Empty;
            ShowFolder();
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _options.Speed = (SlideshowSpeed)Math.Max(0, SpeedCombo.SelectedIndex);
        _options.Shuffle = ShuffleToggle.IsChecked == true;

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
}
