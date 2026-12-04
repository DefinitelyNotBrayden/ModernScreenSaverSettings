using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using ScreenSaverSettings.Native;

namespace ScreenSaverSettings.Services;

/// <summary>
/// Installs the app for the current user only (no admin rights):
/// copies it to %LocalAppData%\Programs, adds a Start menu entry, makes "Configure" and "Install"
/// on screen saver files open this app, adds the Modern Screen Saver, and registers it under Settings › Apps
/// so it can be removed.
/// Everything is undone by <see cref="Uninstall"/>.
/// The .msi installer puts the files in the same place itself, and runs this app to do the per-user
/// parts (<see cref="SetUpFromMsi"/> and <see cref="RemoveFromMsi"/>).
/// </summary>
public static class Installer
{
    public const string AppName = "Screen Saver Settings";
    public const string Publisher = "Brayden";

    private const string ExeName = "ScreenSaverSettings.exe";
    private const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ScreenSaverSettings";
    private const string ScrFileKeyPath = @"Software\Classes\scrfile";
    private const string OwnedMarker = "ScreenSaverSettingsOwned";

    /// <summary>Identifies the .msi installer across versions. Must match UpgradeCode in installer\Package.wxs.</summary>
    public const string MsiUpgradeCode = "{36796236-FFD0-4657-9323-4520106BA916}";

    public static string InstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);

    public static string InstalledExe => Path.Combine(InstallDir, ExeName);

    private static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");

    public static bool IsInstalled => File.Exists(InstalledExe);

    public static bool IsRunningInstalledCopy =>
        Environment.ProcessPath is { } path
        && string.Equals(Path.GetFullPath(path), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);

    /// <summary>The product code of an installed .msi version of this app, or null.</summary>
    public static string? FindMsiProductCode()
    {
        try
        {
            var product = new StringBuilder(39);
            return NativeMethods.MsiEnumRelatedProducts(MsiUpgradeCode, 0, 0, product) == 0 ? product.ToString() : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    public static void Install()
    {
        if (FindMsiProductCode() is not null)
        {
            throw new InvalidOperationException(
                "Screen Saver Settings was installed with the .msi installer. To update it, run the newer .msi file.");
        }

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

        AddScreenSaverParts(InstalledExe);
        ShellLink.Create(ShortcutPath, InstalledExe, "Change your screen saver", InstallDir);
        RegisterUninstallEntry(InstalledExe);
        RegisterUpdateTask(InstalledExe);
        NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ASSOCCHANGED, NativeMethods.SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
    }

    public static void Uninstall()
    {
        RemoveUserParts();
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, throwOnMissingSubKey: false);

        if (File.Exists(ShortcutPath))
        {
            File.Delete(ShortcutPath);
        }

        NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ASSOCCHANGED, NativeMethods.SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
        ScheduleInstallFolderRemoval();
    }

    /// <summary>
    /// Run by the .msi after it copies the files: adds the Modern Screen Saver and the right-click menu changes.
    /// If Setup.exe installed the app before, the .msi takes it over, so it's listed only once in Settings › Apps.
    /// </summary>
    public static void SetUpFromMsi()
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Can't tell where this app is running from.");
        AddScreenSaverParts(exe);
        RegisterUpdateTask(exe);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, throwOnMissingSubKey: false);
        NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ASSOCCHANGED, NativeMethods.SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Run by the .msi just before it removes the files (not when it's only updating).</summary>
    public static void RemoveFromMsi()
    {
        RemoveUserParts();
        NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ASSOCCHANGED, NativeMethods.SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
    }

    private static void AddScreenSaverParts(string exe)
    {
        try
        {
            ModernSaverFile.Create(exe);
        }
        catch (IOException) when (File.Exists(Path.Combine(Path.GetDirectoryName(exe) ?? string.Empty, ModernSaverFile.FileName)))
        {
            // The screen saver is running right now; the existing file keeps working.
        }

        RegisterScreenSaverVerbs(exe);
    }

    /// <summary>
    /// What uninstalling removes besides the files: the settings, the design pictures, the right-click menu changes
    /// and the automatic update check.
    /// </summary>
    private static void RemoveUserParts()
    {
        RemoveUpdateTask();
        try
        {
            Updater.DeleteDownloads();
            if (Directory.Exists(Updater.DownloadFolder) && !Directory.EnumerateFileSystemEntries(Updater.DownloadFolder).Any())
            {
                Directory.Delete(Updater.DownloadFolder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not important; it's only leftover downloads.
        }

        // Don't leave Windows pointing at a screen saver that's about to be deleted.
        var settings = ScreenSaverSettingsStore.Load();
        if (ModernSaverFile.IsModernSaver(settings.SaverPath) && IsBeingRemoved(settings.SaverPath!))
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

    /// <summary>One task per Windows user, so each person's own copy keeps itself up to date.</summary>
    private static string UpdateTaskName => "Screen Saver Settings Update " + WindowsIdentity.GetCurrent().User?.Value;

    /// <summary>
    /// A scheduled task that runs "<paramref name="exe"/> --update" once a day and a while after signing in.
    /// It's created for this user only (no admin rights) and does nothing if automatic updates are turned off.
    /// </summary>
    private static void RegisterUpdateTask(string exe)
    {
        try
        {
            // Some PCs don't let ordinary users add sign-in triggers; then just the daily check is used.
            if (CreateTask(exe, withSignIn: true) != 0)
            {
                CreateTask(exe, withSignIn: false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            // Updates can still be installed from the app's own "Update now" button.
        }
    }

    private static int CreateTask(string exe, bool withSignIn)
    {
        var user = SecurityElement.Escape(WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName);
        var signIn = withSignIn
            ? $"<LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId><Delay>PT10M</Delay></LogonTrigger>"
            : string.Empty;
        var xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Author>{AppName}</Author>
                <Description>Keeps Screen Saver Settings up to date. Turn this off in Screen Saver Settings › Updates.</Description>
              </RegistrationInfo>
              <Triggers>
                <CalendarTrigger>
                  <StartBoundary>{DateTime.Today.AddHours(12):yyyy-MM-ddTHH:mm:ss}</StartBoundary>
                  <Enabled>true</Enabled>
                  <RandomDelay>PT2H</RandomDelay>
                  <ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>
                </CalendarTrigger>
                {signIn}
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>LeastPrivilege</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>true</RunOnlyIfNetworkAvailable>
                <ExecutionTimeLimit>PT30M</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{SecurityElement.Escape(exe)}</Command>
                  <Arguments>--update</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;

        var file = Path.Combine(Path.GetTempPath(), $"ScreenSaverSettings-task-{Guid.NewGuid():N}.xml");
        File.WriteAllText(file, xml, Encoding.Unicode);
        try
        {
            return RunSchtasks($"/Create /TN \"{UpdateTaskName}\" /XML \"{file}\" /F");
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static void RemoveUpdateTask()
    {
        try
        {
            RunSchtasks($"/Delete /TN \"{UpdateTaskName}\" /F");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // Already gone.
        }
    }

    private static int RunSchtasks(string arguments)
    {
        using var schtasks = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        }) ?? throw new InvalidOperationException("schtasks didn't start.");
        if (!schtasks.WaitForExit(30_000))
        {
            schtasks.Kill();
            return -1;
        }

        return schtasks.ExitCode;
    }

    /// <summary>True for a file in the install folder, or one that's already gone.</summary>
    private static bool IsBeingRemoved(string path)
    {
        path = path.Trim().Trim('"');
        return !File.Exists(path) || IsInInstallFolder(path);
    }

    /// <summary>True for a file in the install folder, however its path is written (Windows may use a short 8.3 path).</summary>
    public static bool IsInInstallFolder(string path)
    {
        var longPath = new StringBuilder(1024);
        var length = NativeMethods.GetLongPathName(path, longPath, (uint)longPath.Capacity);
        var full = Path.GetFullPath(length > 0 && length < longPath.Capacity ? longPath.ToString() : path);
        return string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(InstallDir).TrimEnd(Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
    }

    private static bool Close(RegistryKey key)
    {
        key.Dispose();
        return true;
    }
}
