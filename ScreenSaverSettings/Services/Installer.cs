using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using ScreenSaverSettings.Native;

namespace ScreenSaverSettings.Services;

/// <summary>
/// Installs the app for the current user only (no admin rights):
/// copies it to %LocalAppData%\Programs, adds a Start menu entry, makes "Configure" and "Install"
/// on screen saver files open this app, adds the Modern Screen Saver, and registers it under Settings › Apps
/// so it can be removed.
/// Everything is undone by <see cref="Uninstall"/>.
/// </summary>
public static class Installer
{
    public const string AppName = "Screen Saver Settings";
    public const string Publisher = "Brayden";

    private const string ExeName = "ScreenSaverSettings.exe";
    private const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ScreenSaverSettings";
    private const string ScrFileKeyPath = @"Software\Classes\scrfile";
    private const string OwnedMarker = "ScreenSaverSettingsOwned";

    public static string InstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);

    public static string InstalledExe => Path.Combine(InstallDir, ExeName);

    private static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");

    public static bool IsInstalled => File.Exists(InstalledExe);

    public static bool IsRunningInstalledCopy =>
        Environment.ProcessPath is { } path
        && string.Equals(Path.GetFullPath(path), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);

    public static void Install()
    {
        var source = Environment.ProcessPath ?? throw new InvalidOperationException("Can't tell where this app is running from.");

        Directory.CreateDirectory(InstallDir);
        if (!IsRunningInstalledCopy)
        {
            try
            {
                File.Copy(source, InstalledExe, overwrite: true);
            }
            catch (IOException ex) when (File.Exists(InstalledExe))
            {
                throw new IOException("Screen Saver Settings is open. Close it, then try again.", ex);
            }
        }

        try
        {
            ModernSaverFile.Create(InstalledExe);
        }
        catch (IOException) when (File.Exists(Path.Combine(InstallDir, ModernSaverFile.FileName)))
        {
            // The screen saver is running right now; the existing file keeps working.
        }

        ShellLink.Create(ShortcutPath, InstalledExe, "Change your screen saver", InstallDir);
        RegisterScreenSaverVerbs(InstalledExe);
        RegisterUninstallEntry(InstalledExe);
        NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ASSOCCHANGED, NativeMethods.SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
    }

    public static void Uninstall()
    {
        // Don't leave Windows pointing at a screen saver that's about to be deleted.
        var settings = ScreenSaverSettingsStore.Load();
        if (ModernSaverFile.IsModernSaver(settings.SaverPath))
        {
            ScreenSaverSettingsStore.Save(settings with { SaverPath = null });
        }

        AppSettings.DeleteAll();
        try
        {
            SaverDesign.DeletePictures();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A picture is in use; it's only a copy, so leave it.
        }

        UnregisterScreenSaverVerbs();
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, throwOnMissingSubKey: false);

        if (File.Exists(ShortcutPath))
        {
            File.Delete(ShortcutPath);
        }

        NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ASSOCCHANGED, NativeMethods.SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
        ScheduleInstallFolderRemoval();
    }

    /// <summary>
    /// "Configure" opens our modern options pages; "Install" opens our main window with that
    /// screen saver picked (instead of the classic dialog). Labels match Windows' own.
    /// </summary>
    private static void RegisterScreenSaverVerbs(string exe)
    {
        var existed = Registry.CurrentUser.OpenSubKey(ScrFileKeyPath) is { } existing && Close(existing);

        using var scrFile = Registry.CurrentUser.CreateSubKey(ScrFileKeyPath, writable: true);
        if (!existed)
        {
            // We created this per-user key, so we can remove all of it on uninstall.
            // Copy Windows' own type name so nothing about how .scr files look changes.
            scrFile.SetValue(OwnedMarker, 1, RegistryValueKind.DWord);
            scrFile.SetValue(string.Empty, "Screen saver", RegistryValueKind.String);
            scrFile.SetValue("FriendlyTypeName", "@shell32,-10162", RegistryValueKind.String);
        }

        SetVerb(scrFile, "config", "C&onfigure", "@shell32.dll,-10209", $"\"{exe}\" --options \"%1\"");
        SetVerb(scrFile, "install", "&Install", "@shell32.dll,-10210", $"\"{exe}\" --select \"%1\"");
    }

    private static void SetVerb(RegistryKey scrFile, string verb, string label, string muiVerb, string command)
    {
        using var verbKey = scrFile.CreateSubKey($@"shell\{verb}", writable: true);
        verbKey.SetValue(string.Empty, label, RegistryValueKind.String);
        verbKey.SetValue("MUIVerb", muiVerb, RegistryValueKind.String);
        using var commandKey = verbKey.CreateSubKey("command", writable: true);
        commandKey.SetValue(string.Empty, command, RegistryValueKind.String);
    }

    private static void UnregisterScreenSaverVerbs()
    {
        using var scrFile = Registry.CurrentUser.OpenSubKey(ScrFileKeyPath, writable: true);
        if (scrFile is null)
        {
            return;
        }

        if (scrFile.GetValue(OwnedMarker) is not null)
        {
            scrFile.Close();
            Registry.CurrentUser.DeleteSubKeyTree(ScrFileKeyPath, throwOnMissingSubKey: false);
            return;
        }

        // The key was there before us: remove only the verbs that point at this app.
        foreach (var verb in new[] { "config", "install" })
        {
            using var command = scrFile.OpenSubKey($@"shell\{verb}\command");
            var value = command?.GetValue(string.Empty) as string;
            command?.Close();
            if (value is not null && value.Contains(ExeName, StringComparison.OrdinalIgnoreCase))
            {
                scrFile.DeleteSubKeyTree($@"shell\{verb}", throwOnMissingSubKey: false);
            }
        }
    }

    private static void RegisterUninstallEntry(string exe)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKeyPath, writable: true);
        key.SetValue("DisplayName", AppName, RegistryValueKind.String);
        key.SetValue("DisplayVersion", AppInfo.Version, RegistryValueKind.String);
        key.SetValue("Publisher", Publisher, RegistryValueKind.String);
        key.SetValue("DisplayIcon", $"\"{exe}\",0", RegistryValueKind.String);
        key.SetValue("InstallLocation", InstallDir, RegistryValueKind.String);
        key.SetValue("UninstallString", $"\"{exe}\" --uninstall", RegistryValueKind.String);
        key.SetValue("QuietUninstallString", $"\"{exe}\" --uninstall --quiet", RegistryValueKind.String);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"), RegistryValueKind.String);
    }

    /// <summary>A running program can't delete itself, so a hidden helper removes the folder a moment after we exit.</summary>
    private static void ScheduleInstallFolderRemoval()
    {
        var dir = Path.GetFullPath(InstallDir);
        var expectedParent = Path.GetFullPath(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"));

        // Safety: only ever remove our own folder.
        if (!Directory.Exists(dir)
            || !string.Equals(Path.GetDirectoryName(dir), expectedParent, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetFileName(dir), AppName, StringComparison.Ordinal))
        {
            return;
        }

        if (!IsRunningInstalledCopy)
        {
            Directory.Delete(dir, recursive: true);
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = $"/d /c ping 127.0.0.1 -n 4 >nul & rmdir /s /q \"{dir}\"",
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath(),
        });
    }

    private static bool Close(RegistryKey key)
    {
        key.Dispose();
        return true;
    }
}
