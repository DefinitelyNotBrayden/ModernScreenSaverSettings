using System.IO;
using Microsoft.Win32;

namespace ScreenSaverSettings.Services;

/// <summary>This app's own per-user settings (HKCU\Software\ScreenSaverSettings).</summary>
public static class AppSettings
{
    public const string KeyPath = @"Software\ScreenSaverSettings";

    /// <summary>Screen saver files the user added with "Add a screen saver file".</summary>
    public static IReadOnlyList<string> ExtraScreenSavers
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
            return (key?.GetValue("ExtraScreenSavers") as string[] ?? Array.Empty<string>())
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .ToList();
        }
    }

    public static void AddExtraScreenSaver(string path)
    {
        var list = ExtraScreenSavers.ToList();
        if (!list.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)))
        {
            list.Add(path);
        }

        using var key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true);
        key.SetValue("ExtraScreenSavers", list.Where(File.Exists).ToArray(), RegistryValueKind.MultiString);
    }

    /// <summary>Install new versions from GitHub by itself (on unless turned off).</summary>
    public static bool AutoUpdate
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
            return key?.GetValue("AutoUpdate") is not int value || value != 0;
        }

        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true);
            key.SetValue("AutoUpdate", value ? 1 : 0, RegistryValueKind.DWord);
        }
    }

    /// <summary>Removes everything this app stored (used by uninstall).</summary>
    public static void DeleteAll() =>
        Registry.CurrentUser.DeleteSubKeyTree(KeyPath, throwOnMissingSubKey: false);
}
