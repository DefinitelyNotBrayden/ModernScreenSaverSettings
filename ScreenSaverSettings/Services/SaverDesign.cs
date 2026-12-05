using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenSaverSettings.Services;

public enum DesignBackground
{
    Colors = 0,
    Wallpaper = 1,
    Picture = 2,
    Solid = 3,
}

public enum DesignItemKind
{
    Text = 0,
    Clock = 1,
    Date = 2,
    Picture = 3,
    Shape = 4,
}

public enum DesignAlign
{
    Left = 0,
    Center = 1,
    Right = 2,
}

/// <summary>
/// One thing on a custom screen. Position and size are fractions of the screen (0 to 1), so a design
/// fits any screen shape; font sizes and corner radii are in units of a 1080-pixel-tall screen.
/// </summary>
public sealed class DesignItem
{
    public DesignItemKind Kind { get; set; } = DesignItemKind.Text;

    public double X { get; set; } = 0.3;

    public double Y { get; set; } = 0.4;

    public double Width { get; set; } = 0.4;

    /// <summary>Pictures and shapes only; text is as tall as it needs to be.</summary>
    public double Height { get; set; } = 0.25;

    public string Text { get; set; } = string.Empty;

    public string Font { get; set; } = "Segoe UI Variable Display";

    public double FontSize { get; set; } = 72;

    public bool Bold { get; set; }

    public bool Italic { get; set; }

    public DesignAlign Align { get; set; } = DesignAlign.Center;

    /// <summary>"#RRGGBB" (text and shape color).</summary>
    public string Color { get; set; } = "#FFFFFF";

    public double Opacity { get; set; } = 1;

    public bool Shadow { get; set; } = true;

    public double CornerRadius { get; set; } = 16;

    public string? PicturePath { get; set; }

    /// <summary>
    /// Which screen it shows on: "All", "Main", or another screen's label such as "Left screen".
    /// Null in designs made before screens could be picked: then it shows everywhere,
    /// except the clock and date, which follow "Show the time on".
    /// </summary>
    public string? Screen { get; set; }

    /// <summary>True if it shows on the screen with this key ("Main" or a label like "Left screen").</summary>
    public bool ShowsOn(string screenKey) =>
        Screen is null
        || string.Equals(Screen, ModernSaverOptions.AllScreens, StringComparison.OrdinalIgnoreCase)
        || string.Equals(Screen, screenKey, StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsText => Kind is DesignItemKind.Text or DesignItemKind.Clock or DesignItemKind.Date;

    [JsonIgnore]
    public bool ShowsTime => Kind is DesignItemKind.Clock or DesignItemKind.Date;
}

/// <summary>A screen you design yourself in the designer: a background plus text, the time, pictures and shapes.</summary>
public sealed class SaverDesign
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public DesignBackground Background { get; set; } = DesignBackground.Colors;

    public SaverColors Colors { get; set; } = SaverColors.Bloom;

    public string SolidColor { get; set; } = "#101820";

    public string? BackgroundPicture { get; set; }

    /// <summary>Glide everything a little every so often, so nothing burns into the screen.</summary>
    public bool Drift { get; set; } = true;

    public List<DesignItem> Items { get; set; } = new();

    /// <summary>Folder for pictures added to a design, so it keeps working if the originals are moved.</summary>
    public static string PictureFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenSaverSettings", "Design");

    /// <summary>What you start with: the time, the date and a line of text over flowing colors.</summary>
    public static SaverDesign CreateStarter() => new()
    {
        Items =
        {
            new DesignItem { Kind = DesignItemKind.Clock, X = 0.2, Y = 0.27, Width = 0.6, FontSize = 200, Bold = true },
            new DesignItem { Kind = DesignItemKind.Date, X = 0.2, Y = 0.53, Width = 0.6, FontSize = 48, Opacity = 0.9 },
            new DesignItem { Kind = DesignItemKind.Text, X = 0.2, Y = 0.7, Width = 0.6, FontSize = 40, Opacity = 0.85, Text = "Have a great day!" },
        },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static SaverDesign? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var design = JsonSerializer.Deserialize<SaverDesign>(json, Json);
            if (design is not null)
            {
                design.Items ??= new List<DesignItem>();
                design.Items.RemoveAll(item => item is null);
            }

            return design;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return null;
        }
    }

    public SaverDesign Clone() => FromJson(ToJson()) ?? CreateStarter();

    public static DesignItem CloneItem(DesignItem item) =>
        JsonSerializer.Deserialize<DesignItem>(JsonSerializer.Serialize(item, Json), Json) ?? new DesignItem();

    /// <summary>Copies a picture into the design folder and returns the copy's path.</summary>
    public static string KeepPicture(string source)
    {
        var folder = PictureFolder;
        var full = Path.GetFullPath(source);
        if (full.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return full;
        }

        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, Guid.NewGuid().ToString("N") + Path.GetExtension(full).ToLowerInvariant());
        File.Copy(full, copy);
        return copy;
    }

    /// <summary>Deletes copied pictures that <paramref name="design"/> no longer uses (tried and then removed).</summary>
    public static void DeleteUnusedPictures(SaverDesign design)
    {
        if (!Directory.Exists(PictureFolder))
        {
            return;
        }

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in design.Items.Select(i => i.PicturePath).Append(design.BackgroundPicture))
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                used.Add(Path.GetFullPath(path));
            }
        }

        foreach (var file in Directory.EnumerateFiles(PictureFolder))
        {
            if (!used.Contains(Path.GetFullPath(file)))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // In use right now; it goes next time.
                }
            }
        }
    }

    /// <summary>Removes the design pictures (used by uninstall).</summary>
    public static void DeletePictures()
    {
        if (Directory.Exists(PictureFolder))
        {
            Directory.Delete(PictureFolder, recursive: true);
        }
    }
}
