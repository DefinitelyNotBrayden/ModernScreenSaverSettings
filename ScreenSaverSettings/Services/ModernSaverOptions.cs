using Microsoft.Win32;

namespace ScreenSaverSettings.Services;

public enum SaverStyle
{
    Aurora = 0,
    Clock = 1,
    Slideshow = 2,
    Messages = 3,
    Custom = 4,
}

public enum SaverColors
{
    Bloom = 0,
    Sunset = 1,
    Forest = 2,
    Ocean = 3,
}

/// <summary>Options for our own "Modern Screen Saver".</summary>
public sealed class ModernSaverOptions
{
    /// <summary><see cref="TimeScreens"/>: every screen shows the time.</summary>
    public const string AllScreens = "All";

    /// <summary><see cref="TimeScreens"/>: only the main screen shows the time.</summary>
    public const string MainScreen = "Main";

    private const string KeyPath = AppSettings.KeyPath + @"\ModernScreenSaver";

    public SaverStyle Style { get; set; } = SaverStyle.Aurora;

    public SaverColors Colors { get; set; } = SaverColors.Bloom;

    /// <summary>Small clock in the corner (Aurora, Slideshow, Messages). The Clock style always shows one.</summary>
    public bool ShowClock { get; set; } = true;

    /// <summary>
    /// With more than one screen, where the time appears: <see cref="AllScreens"/>, <see cref="MainScreen"/>,
    /// or one screen's Windows name (like \.\DISPLAY2).
    /// </summary>
    public string TimeScreens { get; set; } = AllScreens;

    /// <summary>Messages style, with more than one screen: where the messages appear (same values as <see cref="TimeScreens"/>).</summary>
    public string MessageScreens { get; set; } = AllScreens;

    /// <summary>Clock style: a soft, blurred copy of your wallpaper behind the clock (otherwise the colors).</summary>
    public bool ClockUsesWallpaper { get; set; } = true;

    /// <summary>Folder for the slideshow; null means your Pictures folder.</summary>
    public string? PhotoFolder { get; set; }

    public int SlideSeconds { get; set; } = 10;

    public bool Shuffle { get; set; } = true;

    /// <summary>Show the file name under each picture ("Animal cell.jpg" → "Animal cell").</summary>
    public bool ShowCaptions { get; set; } = true;

    /// <summary>Your own messages, shown in order.</summary>
    public List<string> Messages { get; set; } = new();

    public bool IncludeFunFacts { get; set; } = true;

    public int MessageSeconds { get; set; } = 12;

    /// <summary>The Custom style's screen, made in the designer.</summary>
    public SaverDesign Design { get; set; } = SaverDesign.CreateStarter();

    public string EffectivePhotoFolder =>
        string.IsNullOrWhiteSpace(PhotoFolder)
            ? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
            : PhotoFolder!;

    public ModernSaverOptions Clone()
    {
        var copy = (ModernSaverOptions)MemberwiseClone();
        copy.Messages = new List<string>(Messages);
        copy.Design = Design.Clone();
        return copy;
    }

    public static ModernSaverOptions Load()
    {
        var o = new ModernSaverOptions();
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
        if (key is null)
        {
            return o;
        }

        o.Style = (SaverStyle)Math.Clamp(ReadInt(key, "Style", (int)o.Style), 0, 4);
        o.Colors = (SaverColors)Math.Clamp(ReadInt(key, "Colors", (int)o.Colors), 0, 3);
        o.ShowClock = ReadInt(key, "ShowClock", 1) != 0;
        o.ClockUsesWallpaper = ReadInt(key, "ClockUsesWallpaper", 1) != 0;
        o.TimeScreens = key.GetValue("TimeScreens") is string screens && screens.Length > 0 ? screens : AllScreens;
        o.MessageScreens = key.GetValue("MessageScreens") is string messageScreens && messageScreens.Length > 0 ? messageScreens : AllScreens;
        o.PhotoFolder = key.GetValue("PhotoFolder") as string;
        o.SlideSeconds = Math.Clamp(ReadInt(key, "SlideSeconds", o.SlideSeconds), 3, 120);
        o.Shuffle = ReadInt(key, "Shuffle", 1) != 0;
        o.ShowCaptions = ReadInt(key, "ShowCaptions", 1) != 0;
        o.Messages = (key.GetValue("Messages") as string[] ?? Array.Empty<string>())
            .Select(m => m.Trim()).Where(m => m.Length > 0).ToList();
        o.IncludeFunFacts = ReadInt(key, "IncludeFunFacts", 1) != 0;
        o.MessageSeconds = Math.Clamp(ReadInt(key, "MessageSeconds", o.MessageSeconds), 3, 120);
        o.Design = SaverDesign.FromJson(key.GetValue("Design") as string) ?? SaverDesign.CreateStarter();
        return o;
    }

    public void Save()
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true);
        key.SetValue("Style", (int)Style, RegistryValueKind.DWord);
        key.SetValue("Colors", (int)Colors, RegistryValueKind.DWord);
        key.SetValue("ShowClock", ShowClock ? 1 : 0, RegistryValueKind.DWord);
        key.SetValue("ClockUsesWallpaper", ClockUsesWallpaper ? 1 : 0, RegistryValueKind.DWord);
        key.SetValue("TimeScreens", string.IsNullOrWhiteSpace(TimeScreens) ? AllScreens : TimeScreens, RegistryValueKind.String);
        key.SetValue("MessageScreens", string.IsNullOrWhiteSpace(MessageScreens) ? AllScreens : MessageScreens, RegistryValueKind.String);
        if (string.IsNullOrWhiteSpace(PhotoFolder))
        {
            key.DeleteValue("PhotoFolder", throwOnMissingValue: false);
        }
        else
        {
            key.SetValue("PhotoFolder", PhotoFolder!, RegistryValueKind.String);
        }

        key.SetValue("SlideSeconds", SlideSeconds, RegistryValueKind.DWord);
        key.SetValue("Shuffle", Shuffle ? 1 : 0, RegistryValueKind.DWord);
        key.SetValue("ShowCaptions", ShowCaptions ? 1 : 0, RegistryValueKind.DWord);
        key.SetValue("Messages", Messages.Where(m => !string.IsNullOrWhiteSpace(m)).ToArray(), RegistryValueKind.MultiString);
        key.SetValue("IncludeFunFacts", IncludeFunFacts ? 1 : 0, RegistryValueKind.DWord);
        key.SetValue("MessageSeconds", MessageSeconds, RegistryValueKind.DWord);
        key.SetValue("Design", Design.ToJson(), RegistryValueKind.String);
    }

    /// <summary>Saves just the design (the designer's Save button).</summary>
    public static void SaveDesign(SaverDesign design)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true);
        key.SetValue("Design", design.ToJson(), RegistryValueKind.String);
    }

    private static int ReadInt(RegistryKey key, string name, int fallback) =>
        key.GetValue(name) is int i ? i : fallback;
}
