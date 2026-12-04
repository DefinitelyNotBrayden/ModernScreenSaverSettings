using Microsoft.Win32;

namespace ScreenSaverSettings.Services;

public enum Text3DSurface
{
    SolidColor = 0,
    Reflection = 1,
    Texture = 2,
}

public enum Text3DRotation
{
    None = 0,
    Spin = 1,
    SeeSaw = 2,
    Wobble = 3,
    Tumble = 4,
}

/// <summary>
/// Options for the built-in "3D Text" screen saver (ssText3d.scr).
/// Value names, ranges and encodings match what Windows' own 3D Text dialog writes.
/// </summary>
public sealed class Text3DOptions
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Screensavers\ssText3d";

    // Raw LOGFONT bytes the classic dialog stores; kept as-is so the screen saver reads them the same way.
    private const int DefaultFontHeight = 96;
    private const int DefaultFontItalicRaw = 0x01000000;
    private const int DefaultFontCharSet = 1;
    private const int DefaultFontPitchFamily = 0x61000000;

    public bool ShowTime { get; set; }

    public string Text { get; set; } = "Windows";

    public string FontFace { get; set; } = "Tahoma";

    public bool Bold { get; set; }

    public bool Italic { get; set; }

    /// <summary>1 (low) to 10 (high). Stored as MeshQuality = value × 100.</summary>
    public int Resolution { get; set; } = 5;

    /// <summary>1 (small) to 10 (large).</summary>
    public int Size { get; set; } = 10;

    public Text3DRotation Rotation { get; set; } = Text3DRotation.Spin;

    /// <summary>1 (slow) to 20 (fast).</summary>
    public int RotationSpeed { get; set; } = 10;

    public Text3DSurface Surface { get; set; } = Text3DSurface.Reflection;

    public bool UseCustomColor { get; set; }

    /// <summary>Win32 COLORREF (0x00BBGGRR).</summary>
    public int Color { get; set; } = 0x777777;

    public bool UseCustomTexture { get; set; }

    public string CustomTexture { get; set; } = string.Empty;

    public bool UseCustomReflection { get; set; }

    public string CustomReflection { get; set; } = string.Empty;

    public bool Specular { get; set; } = true;

    // Preserved untouched between load and save.
    private int _fontHeight = DefaultFontHeight;
    private int _fontItalicRaw = DefaultFontItalicRaw;
    private int _fontCharSet = DefaultFontCharSet;
    private int _fontPitchFamily = DefaultFontPitchFamily;
    private int _allScreensSame;

    public static Text3DOptions Load()
    {
        var o = new Text3DOptions();
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
        if (key is null)
        {
            return o;
        }

        o.ShowTime = ReadInt(key, "DisplayTime", 0) != 0;
        o.Text = ReadString(key, "DisplayString", o.Text);
        o.FontFace = ReadString(key, "FontFace", o.FontFace);
        o.Bold = ReadInt(key, "FontWeight", 0) >= 600;
        o._fontItalicRaw = ReadInt(key, "FontItalic", DefaultFontItalicRaw);
        o.Italic = (o._fontItalicRaw & 0xFF) != 0;
        o._fontHeight = ReadInt(key, "FontHeight", DefaultFontHeight);
        o._fontCharSet = ReadInt(key, "FontCharSet", DefaultFontCharSet);
        o._fontPitchFamily = ReadInt(key, "FontPitchFamily", DefaultFontPitchFamily);
        o._allScreensSame = ReadInt(key, "AllScreensSame", 0);

        o.Resolution = Math.Clamp((int)Math.Round(ReadInt(key, "MeshQuality", 500) / 100.0), 1, 10);
        o.Size = Math.Clamp(ReadInt(key, "Size", o.Size), 1, 10);
        o.Rotation = (Text3DRotation)Math.Clamp(ReadInt(key, "RotationStyle", (int)o.Rotation), 0, 4);
        o.RotationSpeed = Math.Clamp(ReadInt(key, "RotationSpeed", o.RotationSpeed), 1, 20);
        o.Surface = (Text3DSurface)Math.Clamp(ReadInt(key, "SurfaceType", (int)o.Surface), 0, 2);
        o.Specular = ReadInt(key, "Specular", 1) != 0;

        o.UseCustomColor = ReadInt(key, "UseCustomColor", 0) != 0;
        o.Color = ReadInt(key, "SurfaceColor", o.Color) & 0xFFFFFF;
        o.UseCustomTexture = ReadInt(key, "UseCustomTexture", 0) != 0;
        o.CustomTexture = ReadString(key, "CustomTexture", string.Empty);
        o.UseCustomReflection = ReadInt(key, "UseCustomEnvironment", 0) != 0;
        o.CustomReflection = ReadString(key, "CustomEnvironment", string.Empty);
        return o;
    }

    public void Save()
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true);

        key.SetValue("AllScreensSame", _allScreensSame, RegistryValueKind.DWord);
        key.SetValue("SurfaceType", (int)Surface, RegistryValueKind.DWord);
        key.SetValue("Specular", Specular ? 1 : 0, RegistryValueKind.DWord);
        key.SetValue("SurfaceColor", Color & 0xFFFFFF, RegistryValueKind.DWord);
        key.SetValue("CustomTexture", CustomTexture ?? string.Empty, RegistryValueKind.String);
        key.SetValue("CustomEnvironment", CustomReflection ?? string.Empty, RegistryValueKind.String);
        key.SetValue("UseCustomColor", UseCustomColor ? 1 : 0, RegistryValueKind.DWord);
        key.SetValue("UseCustomTexture", UseCustomTexture ? 1 : 0, RegistryValueKind.DWord);
        key.SetValue("UseCustomEnvironment", UseCustomReflection ? 1 : 0, RegistryValueKind.DWord);
        key.SetValue("MeshQuality", Math.Clamp(Resolution, 1, 10) * 100, RegistryValueKind.DWord);
        key.SetValue("Size", Math.Clamp(Size, 1, 10), RegistryValueKind.DWord);
        key.SetValue("RotationSpeed", Math.Clamp(RotationSpeed, 1, 20), RegistryValueKind.DWord);
        key.SetValue("RotationStyle", (int)Rotation, RegistryValueKind.DWord);
        key.SetValue("DisplayString", string.IsNullOrWhiteSpace(Text) ? "Windows" : Text, RegistryValueKind.String);
        key.SetValue("DisplayTime", ShowTime ? 1 : 0, RegistryValueKind.DWord);
        key.SetValue("FontWeight", Bold ? 700 : 0, RegistryValueKind.DWord);
        key.SetValue("FontHeight", _fontHeight, RegistryValueKind.DWord);
        key.SetValue("FontItalic", (_fontItalicRaw & ~0xFF) | (Italic ? 1 : 0), RegistryValueKind.DWord);
        key.SetValue("FontCharSet", _fontCharSet, RegistryValueKind.DWord);
        key.SetValue("FontPitchFamily", _fontPitchFamily, RegistryValueKind.DWord);
        key.SetValue("FontFace", string.IsNullOrWhiteSpace(FontFace) ? "Tahoma" : FontFace, RegistryValueKind.String);
    }

    private static int ReadInt(RegistryKey key, string name, int fallback) =>
        key.GetValue(name) switch
        {
            int i => i,
            long l => unchecked((int)l),
            string s when int.TryParse(s, out var parsed) => parsed,
            _ => fallback,
        };

    private static string ReadString(RegistryKey key, string name, string fallback) =>
        key.GetValue(name) is string s ? s : fallback;
}
