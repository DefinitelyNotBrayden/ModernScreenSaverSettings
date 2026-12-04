using System.IO;
using System.Text;
using Microsoft.Win32;
using ScreenSaverSettings.Native;

namespace ScreenSaverSettings.Services;

public sealed record ScreenSaverSettingsState(string? SaverPath, int WaitMinutes, bool RequireSignIn);

/// <summary>
/// Reads and writes the same per-user settings the classic Screen Saver Settings dialog uses
/// (HKCU\Control Panel\Desktop plus SystemParametersInfo), so the two stay in sync.
/// </summary>
public static class ScreenSaverSettingsStore
{
    private const string DesktopKey = @"Control Panel\Desktop";
    private const string SaverValue = "SCRNSAVE.EXE";
    private const int DefaultWaitMinutes = 10;

    public static ScreenSaverSettingsState Load()
    {
        string? saverPath = null;
        using (var key = Registry.CurrentUser.OpenSubKey(DesktopKey))
        {
            if (key?.GetValue(SaverValue) is string value && !string.IsNullOrWhiteSpace(value))
            {
                saverPath = value;
            }
        }

        var seconds = 0;
        NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETSCREENSAVETIMEOUT, 0, ref seconds, 0);
        var minutes = seconds > 0 ? Math.Max(1, (int)Math.Round(seconds / 60.0)) : DefaultWaitMinutes;

        var secure = 0;
        NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETSCREENSAVESECURE, 0, ref secure, 0);

        return new ScreenSaverSettingsState(saverPath, minutes, secure != 0);
    }

    public static void Save(ScreenSaverSettingsState state)
    {
        const uint flags = NativeMethods.SPIF_UPDATEINIFILE | NativeMethods.SPIF_SENDCHANGE;

        using (var key = Registry.CurrentUser.CreateSubKey(DesktopKey, writable: true))
        {
            if (state.SaverPath is null)
            {
                key.DeleteValue(SaverValue, throwOnMissingValue: false);
            }
            else
            {
                key.SetValue(SaverValue, ToPathWindowsCanRun(state.SaverPath), RegistryValueKind.String);
            }
        }

        var active = state.SaverPath is null ? 0u : 1u;
        NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETSCREENSAVEACTIVE, active, IntPtr.Zero, flags);
        NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETSCREENSAVETIMEOUT, (uint)(state.WaitMinutes * 60), IntPtr.Zero, flags);
        NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETSCREENSAVESECURE, state.RequireSignIn ? 1u : 0u, IntPtr.Zero, flags);
    }

    /// <summary>
    /// Screen saver paths with spaces (like "...\Screen Saver Settings\...") have a history of not starting,
    /// so store the short 8.3 form of such a path when the drive has one.
    /// </summary>
    private static string ToPathWindowsCanRun(string path)
    {
        if (!path.Contains(' ') || !File.Exists(path))
        {
            return path;
        }

        var sb = new StringBuilder(1024);
        var length = NativeMethods.GetShortPathName(path, sb, (uint)sb.Capacity);
        var shortPath = length > 0 && length < sb.Capacity ? sb.ToString() : null;
        return shortPath is not null && !shortPath.Contains(' ') ? shortPath : path;
    }

    /// <summary>Path of the current desktop wallpaper, for the preview monitor.</summary>
    public static string? GetWallpaperPath()
    {
        var sb = new StringBuilder(1024);
        if (NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0))
        {
            var path = sb.ToString();
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                return path;
            }
        }

        // Slideshows and Spotlight leave the picture currently on screen here.
        var transcoded = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Windows\Themes\TranscodedWallpaper");
        return File.Exists(transcoded) ? transcoded : null;
    }
}
