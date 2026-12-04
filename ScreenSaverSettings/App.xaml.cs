using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using ScreenSaverSettings.Native;
using ScreenSaverSettings.Screensaver;
using ScreenSaverSettings.Services;
using ScreenSaverSettings.Views;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ScreenSaverSettings;

/// <summary>
/// One program, several jobs:
///   (no arguments)              the Screen Saver Settings window
///   "...Setup.exe" / --install  the installer (add --quiet for no window)
///   --uninstall                 the uninstaller (add --quiet for no window)
///   --msi-setup, --msi-remove   run by the .msi installer for the per-user parts (no window)
///   --update                    install a newer version from GitHub, if there is one (the daily scheduled task)
///   --options "file.scr"        that screen saver's options (right-click › Configure)
///   --select "file.scr"         the main window with that screen saver picked (right-click › Install)
///   --designer                  the designer for the Modern Screen Saver's Custom style
///   /s, /p hwnd, /c             the Modern Screen Saver itself (how Windows starts ModernScreenSaver.scr)
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;

        var isScreenSaverCall = SaverLauncher.TryParse(args, IsRunningAsScreenSaver(), out var saverMode, out var saverWindow);
        if (isScreenSaverCall && saverMode != SaverMode.Configure)
        {
            // Running as the screen saver: no settings windows, just the show.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (saverMode == SaverMode.FullScreen)
            {
                SaverLauncher.ShowFullScreen(ModernSaverOptions.Load(), () => Shutdown());
            }
            else
            {
                SaverLauncher.RunPreview(this, saverWindow);
            }

            return;
        }

        // Match the user's Windows light/dark choice and accent colour from the very first frame.
        ApplicationThemeManager.Apply(GetSystemAppTheme(), WindowBackdropType.Mica, updateAccent: true);

        if (isScreenSaverCall)
        {
            // Configure: the Modern Screen Saver's options, in front of whatever window asked for them.
            var options = new ModernSaverOptionsWindow
            {
                ShowInTaskbar = true,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
            };
            if (saverWindow != IntPtr.Zero && NativeMethods.IsWindow(saverWindow))
            {
                new System.Windows.Interop.WindowInteropHelper(options).Owner = saverWindow;
            }

            Show(options);
            return;
        }

        if (HasFlag(args, "--designer"))
        {
            Show(new DesignerWindow(ModernSaverOptions.Load())
            {
                ShowInTaskbar = true,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
            });
            return;
        }

        if (HasFlag(args, "--update"))
        {
            RunQuietly(() => Task.Run(Updater.RunScheduledAsync).GetAwaiter().GetResult());
            return;
        }

        if (HasFlag(args, "--msi-setup"))
        {
            RunQuietly(Installer.SetUpFromMsi);
            return;
        }

        if (HasFlag(args, "--msi-remove"))
        {
            RunQuietly(Installer.RemoveFromMsi);
            return;
        }

        var quiet = HasFlag(args, "--quiet");

        if (HasFlag(args, "--uninstall"))
        {
            if (Installer.FindMsiProductCode() is { } productCode)
            {
                // Installed from the .msi: let Windows Installer remove it, so its records stay right.
                // Don't wait for it: this program has to close so its file can be removed.
                RunQuietly(() => Process.Start(new ProcessStartInfo(
                    Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
                    $"/x {productCode}" + (quiet ? " /qn" : string.Empty)) { UseShellExecute = false })?.Dispose());
                return;
            }

            if (quiet)
            {
                RunQuietly(Installer.Uninstall);
            }
            else
            {
                Show(new SetupWindow(SetupMode.Uninstall));
            }

            return;
        }

        if (HasFlag(args, "--install") || IsSetupProgram())
        {
            if (quiet)
            {
                RunQuietly(Installer.Install);
            }
            else
            {
                Show(new SetupWindow(SetupMode.Install));
            }

            return;
        }

        if (GetValue(args, "--options") is { } target)
        {
            if (CreateOptionsWindow(target) is { } optionsWindow)
            {
                Show(optionsWindow);
            }
            else
            {
                Shutdown();
            }

            return;
        }

        Show(new MainWindow(GetValue(args, "--select")));
    }

    private void Show(Window window)
    {
        MainWindow = window;
        window.Show();
    }

    private void RunQuietly(Action action)
    {
        try
        {
            action();
            Shutdown(0);
        }
        catch (Exception)
        {
            // Quiet mode is for scripts: report failure through the exit code.
            Shutdown(1);
        }
    }

    /// <summary>The download is named "Screen Saver Settings Setup.exe", which makes it act as the installer.</summary>
    private static bool IsSetupProgram() =>
        Environment.ProcessPath is { } path
        && Path.GetFileNameWithoutExtension(path).Contains("setup", StringComparison.OrdinalIgnoreCase)
        && !Installer.IsRunningInstalledCopy;

    private static Window? CreateOptionsWindow(string target)
    {
        // Accept a full path (from the right-click menu) or just a name like "sstext3d".
        var path = File.Exists(target)
            ? target
            : Path.Combine(Environment.SystemDirectory, Path.GetFileNameWithoutExtension(target) + ".scr");
        if (!File.Exists(path))
        {
            return null;
        }

        var saver = ScreenSaverCatalog.Create(Path.GetFullPath(path));
        Window? window = saver.OptionsKind switch
        {
            ScreenSaverOptionsKind.Text3D => new Text3DOptionsWindow(),
            ScreenSaverOptionsKind.Photos => new PhotosOptionsWindow(),
            ScreenSaverOptionsKind.Modern => new ModernSaverOptionsWindow(),
            ScreenSaverOptionsKind.NoOptions => new MessageWindow(
                saver.DisplayName, $"{saver.DisplayName} doesn't have any options you can change."),
            _ => null,
        };

        if (window is null)
        {
            // A third-party screen saver: show its own settings window.
            try
            {
                Process.Start(new ProcessStartInfo(path, "/c") { UseShellExecute = false });
            }
            catch (Win32Exception)
            {
                // Nothing more we can do for it.
            }

            return null;
        }

        // Opened on its own rather than from the main window, so it needs its own taskbar button.
        window.ShowInTaskbar = true;
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return window;
    }

    /// <summary>Windows starts screen savers through their .scr file (ModernScreenSaver.scr is this same program).</summary>
    private static bool IsRunningAsScreenSaver() =>
        string.Equals(Path.GetExtension(Environment.ProcessPath), ".scr", StringComparison.OrdinalIgnoreCase);

    private static bool HasFlag(string[] args, string flag) =>
        args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase)
                      || a.Equals("/" + flag.TrimStart('-'), StringComparison.OrdinalIgnoreCase));

    private static string? GetValue(string[] args, string flag)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase)
                || args[i].Equals("/" + flag.TrimStart('-'), StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    internal static ApplicationTheme GetSystemAppTheme()
    {
        if (ApplicationThemeManager.IsSystemHighContrast())
        {
            return ApplicationTheme.HighContrast;
        }

        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0
            ? ApplicationTheme.Dark
            : ApplicationTheme.Light;
    }
}
