using System.IO;
using ScreenSaverSettings.Native;

namespace ScreenSaverSettings.Services;

/// <summary>
/// Windows only runs screen savers from .scr files, so the app puts a ModernScreenSaver.scr next to itself.
/// It's a hard link to the app's own file (no extra disk space); started as a .scr, the app runs as the screen saver.
/// </summary>
public static class ModernSaverFile
{
    public const string FileName = "ModernScreenSaver.scr";
    public const string DisplayName = "Modern Screen Saver";
    public const string Description = "Flowing colors, a big clock, your photos or your own messages. Made for Windows 11.";

    public static bool IsModernSaver(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && string.Equals(Path.GetFileName(path.Trim().Trim('"')), FileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The .scr next to the installed app, or next to this copy of the app.</summary>
    public static string? Locate()
    {
        var folders = new List<string> { Installer.InstallDir };
        if (Path.GetDirectoryName(Environment.ProcessPath) is { } here)
        {
            folders.Add(here);
        }

        return folders
            .Select(folder => Path.Combine(folder, FileName))
            .FirstOrDefault(File.Exists);
    }

    /// <summary>Creates (or refreshes) the .scr next to <paramref name="appExe"/>.</summary>
    public static string Create(string appExe)
    {
        var folder = Path.GetDirectoryName(appExe) ?? throw new ArgumentException("No folder in the app's path.", nameof(appExe));
        var scr = Path.Combine(folder, FileName);
        if (File.Exists(scr))
        {
            File.Delete(scr);
        }

        if (!NativeMethods.CreateHardLink(scr, appExe, IntPtr.Zero))
        {
            File.Copy(appExe, scr); // Some drives don't support hard links.
        }

        return scr;
    }
}
