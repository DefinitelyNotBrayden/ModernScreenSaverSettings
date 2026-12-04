using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using ScreenSaverSettings.Services;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ScreenSaverSettings.Views;

public enum SetupMode
{
    Install,
    Uninstall,
}

/// <summary>The modern install / uninstall window.</summary>
public partial class SetupWindow : FluentWindow
{
    private readonly SetupMode _mode;
    private bool _done;

    public SetupWindow(SetupMode mode)
    {
        InitializeComponent();
        WindowSizing.FitToWorkArea(this);
        _mode = mode;
        VersionText.Text = $"Version {AppInfo.Version}";

        if (mode == SetupMode.Uninstall)
        {
            Title = WindowTitleBar.Title = "Uninstall Screen Saver Settings";
            HeadingText.Text = "Remove Screen Saver Settings?";
            SubText.Text = "This removes the app, the Modern Screen Saver and its settings, the Start menu entry "
                + "and the right-click menu changes. Other screen savers aren't touched.";
            InfoPanel.Visibility = Visibility.Collapsed;
            PrimaryButton.Content = "Uninstall";
            Height = 340;
        }
        else if (Installer.FindMsiProductCode() is not null)
        {
            // Installed from the .msi: updating goes through a newer .msi, not this Setup.
            HeadingText.Text = "Already installed";
            SubText.Text = "Screen Saver Settings was installed on this PC with the .msi installer. "
                + "To update it, run the newer .msi file instead.";
            InfoPanel.Visibility = Visibility.Collapsed;
            PrimaryButton.Content = "Open it";
            _done = true;
            Height = 340;
        }
        else if (Installer.IsInstalled)
        {
            HeadingText.Text = "Update Screen Saver Settings";
            SubText.Text = "It's already installed. Setup will replace it with this version.";
            PrimaryButton.Content = "Update";
        }

        Loaded += (_, _) => SystemThemeWatcher.Watch(this, WindowBackdropType.Mica, updateAccents: true);
    }

    private void PrimaryButton_Click(object sender, RoutedEventArgs e)
    {
        if (_done)
        {
            // "Open it" after installing.
            Process.Start(new ProcessStartInfo(Installer.InstalledExe) { UseShellExecute = true });
            Close();
            return;
        }

        try
        {
            if (_mode == SetupMode.Install)
            {
                Installer.Install();
                ShowDone("All set!", "Screen Saver Settings is installed. Open it any time by searching “screen saver” in Start.");
                PrimaryButton.Content = "Open it";
            }
            else
            {
                Installer.Uninstall();
                ShowDone("Removed", "Screen Saver Settings has been removed from this PC.");
                PrimaryButton.Visibility = Visibility.Collapsed;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException
                                       or COMException or InvalidOperationException)
        {
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
    }

    private void ShowDone(string heading, string message)
    {
        _done = true;
        HeadingText.Text = heading;
        SubText.Text = message;
        HeaderImage.Visibility = Visibility.Collapsed;
        HeaderSymbol.Visibility = Visibility.Visible;
        InfoPanel.Visibility = Visibility.Collapsed;
        ErrorBar.IsOpen = false;
        SecondaryButton.Content = "Close";
        Height = Math.Min(Height, 340);
    }

    private void SecondaryButton_Click(object sender, RoutedEventArgs e) => Close();
}
