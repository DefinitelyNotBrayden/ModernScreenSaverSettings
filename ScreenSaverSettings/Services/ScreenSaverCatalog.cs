using System.IO;
using System.Text;
using ScreenSaverSettings.Native;

namespace ScreenSaverSettings.Services;

/// <summary>How a screen saver's options are shown.</summary>
public enum ScreenSaverOptionsKind
{
    /// <summary>Nothing to set (Bubbles, Mystify, Ribbons, Blank, or "None").</summary>
    NoOptions,

    /// <summary>Our own modern page for 3D Text.</summary>
    Text3D,

    /// <summary>Our own modern page for Photos.</summary>
    Photos,

    /// <summary>Our own Modern Screen Saver.</summary>
    Modern,

    /// <summary>A third-party screen saver: open its own settings window.</summary>
    External,
}

/// <summary>One entry in the screen saver list.</summary>
public sealed class ScreenSaverInfo
{
    public static readonly ScreenSaverInfo None =
        new(null, "None", "Nothing plays. Your screen stays as it is when your PC is idle.", ScreenSaverOptionsKind.NoOptions);

    public ScreenSaverInfo(string? path, string displayName, string description, ScreenSaverOptionsKind optionsKind)
    {
        Path = path;
        DisplayName = displayName;
        Description = description;
        OptionsKind = optionsKind;
    }

    public ScreenSaverOptionsKind OptionsKind { get; }

    /// <summary>Full path to the .scr file, or null for "None".</summary>
    public string? Path { get; }

    public string DisplayName { get; }

    public string Description { get; }

    public bool IsNone => Path is null;

    public override string ToString() => DisplayName;
}

/// <summary>Finds the screen savers installed on this PC.</summary>
public static class ScreenSaverCatalog
{
    private static readonly Dictionary<string, string> KnownDescriptions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bubbles.scr"] = "Glassy bubbles float and bounce around your desktop.",
        ["mystify.scr"] = "Colorful lines twist, fold and fade into each other.",
        ["ribbons.scr"] = "Ribbons of light weave across a dark background.",
        ["sstext3d.scr"] = "Your own message, or the time, spinning in 3D.",
        ["photoscreensaver.scr"] = "A slideshow of pictures from a folder you choose.",
        ["scrnsave.scr"] = "Turns the screen black.",
    };

    public static IReadOnlyList<ScreenSaverInfo> Discover(string? currentPath)
    {
        var folders = new List<string>
        {
            Environment.SystemDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        };

        var current = NormalizePath(currentPath);
        if (current is not null && Path.GetDirectoryName(current) is { } currentFolder)
        {
            folders.Add(currentFolder);
        }

        // Our own Modern Screen Saver is listed first (and only once).
        var modern = ModernSaverFile.Locate();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ModernSaverFile.FileName };
        var found = new List<ScreenSaverInfo>();

        foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(folder, "*.scr", SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                if (seen.Add(Path.GetFileName(file)))
                {
                    found.Add(Create(file));
                }
            }
        }

        // Screen savers added with "Add a screen saver file", and one installed somewhere unusual
        // that's the current one, show up too.
        var others = AppSettings.ExtraScreenSavers.Append(current).OfType<string>();
        foreach (var file in others)
        {
            if (File.Exists(file) && seen.Add(Path.GetFileName(file)))
            {
                found.Add(Create(file));
            }
        }

        // The current screen saver can be the Modern one even if it lives somewhere else.
        if (modern is null && current is not null && ModernSaverFile.IsModernSaver(current) && File.Exists(current))
        {
            modern = current;
        }

        var list = new List<ScreenSaverInfo> { ScreenSaverInfo.None };
        if (modern is not null)
        {
            list.Add(Create(modern));
        }

        list.AddRange(found.OrderBy(s => s.DisplayName, StringComparer.CurrentCultureIgnoreCase));
        return list;
    }

    public static bool SamePath(string? a, string? b)
    {
        var na = NormalizePath(a);
        var nb = NormalizePath(b);
        if (na is null || nb is null)
        {
            return na is null && nb is null;
        }

        // Compare by file name too, because the registry can point at System32 while
        // the list found the same file through another folder.
        return string.Equals(na, nb, StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFileName(na), Path.GetFileName(nb), StringComparison.OrdinalIgnoreCase);
    }

    public static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')));
            var sb = new StringBuilder(1024);
            var len = NativeMethods.GetLongPathName(full, sb, (uint)sb.Capacity);
            return len > 0 && len < sb.Capacity ? sb.ToString() : full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    public static ScreenSaverInfo Create(string path)
    {
        if (ModernSaverFile.IsModernSaver(path))
        {
            return new ScreenSaverInfo(path, ModernSaverFile.DisplayName, ModernSaverFile.Description, ScreenSaverOptionsKind.Modern);
        }

        var fileName = Path.GetFileName(path);
        var description = KnownDescriptions.TryGetValue(fileName, out var known)
            ? known
            : "A screen saver installed on this PC.";
        return new ScreenSaverInfo(path, GetDisplayName(path), description, GetOptionsKind(fileName));
    }

    private static ScreenSaverOptionsKind GetOptionsKind(string fileName) => fileName.ToLowerInvariant() switch
    {
        "sstext3d.scr" => ScreenSaverOptionsKind.Text3D,
        "photoscreensaver.scr" => ScreenSaverOptionsKind.Photos,
        // These only ever show "This screen saver has no options that you can set."
        "bubbles.scr" or "mystify.scr" or "ribbons.scr" or "scrnsave.scr" => ScreenSaverOptionsKind.NoOptions,
        _ => ScreenSaverOptionsKind.External,
    };

    /// <summary>
    /// Screen savers keep their friendly name in string resource #1, which is what the
    /// classic dialog shows (for example ssText3d.scr is "3D Text").
    /// </summary>
    private static string GetDisplayName(string path)
    {
        var module = NativeMethods.LoadLibraryEx(
            path, IntPtr.Zero,
            NativeMethods.LOAD_LIBRARY_AS_DATAFILE | NativeMethods.LOAD_LIBRARY_AS_IMAGE_RESOURCE);

        if (module != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(256);
                if (NativeMethods.LoadString(module, 1, sb, sb.Capacity) > 0)
                {
                    var name = sb.ToString().Trim();
                    if (name.Length > 0)
                    {
                        return name;
                    }
                }
            }
            finally
            {
                NativeMethods.FreeLibrary(module);
            }
        }

        return Path.GetFileNameWithoutExtension(path);
    }
}
