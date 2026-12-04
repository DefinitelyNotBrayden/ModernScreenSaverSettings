using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using ScreenSaverSettings.Services;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ScreenSaverSettings.Views;

public partial class Text3DOptionsWindow : FluentWindow
{
    private const string PictureFilter =
        "Pictures (*.bmp;*.jpg;*.jpeg;*.png;*.gif;*.tif;*.tiff)|*.bmp;*.jpg;*.jpeg;*.png;*.gif;*.tif;*.tiff|All files (*.*)|*.*";

    // Swatches shown for "Solid color". Null = let the screen saver use its default colour.
    private static readonly (string Name, string? Hex)[] Palette =
    {
        ("Default", null),
        ("White", "#FFFFFF"),
        ("Silver", "#9E9E9E"),
        ("Red", "#E81123"),
        ("Orange", "#F7630C"),
        ("Gold", "#FFB900"),
        ("Green", "#10893E"),
        ("Teal", "#00B7C3"),
        ("Blue", "#0078D4"),
        ("Indigo", "#6B69D6"),
        ("Purple", "#8764B8"),
        ("Pink", "#E3008C"),
    };

    private readonly Text3DOptions _options;
    private bool _useTexture;
    private string _texture = string.Empty;
    private bool _useReflection;
    private string _reflection = string.Empty;

    public Text3DOptionsWindow()
    {
        InitializeComponent();
        WindowSizing.FitToWorkArea(this);

        _options = Text3DOptions.Load();
        FontCombo.ItemsSource = GetFontNames(_options.FontFace);
        ShowOptions(_options);

        Loaded += (_, _) => SystemThemeWatcher.Watch(this, WindowBackdropType.Mica, updateAccents: true);
    }

    /// <summary>True once the user saved; the caller restarts the live preview.</summary>
    public bool Saved { get; private set; }

    private Text3DSurface SelectedSurface => (Text3DSurface)Math.Max(0, SurfaceCombo.SelectedIndex);

    private void ShowOptions(Text3DOptions o)
    {
        ShowCombo.SelectedIndex = o.ShowTime ? 1 : 0;
        CustomTextBox.Text = o.Text;
        SelectFont(o.FontFace);
        BoldToggle.IsChecked = o.Bold;
        ItalicToggle.IsChecked = o.Italic;

        RotationCombo.SelectedIndex = (int)o.Rotation;
        SpeedSlider.Value = o.RotationSpeed;
        SizeSlider.Value = o.Size;
        ResolutionSlider.Value = o.Resolution;

        SurfaceCombo.SelectedIndex = (int)o.Surface;
        BuildSwatches(o.UseCustomColor ? o.Color : null);

        _useTexture = o.UseCustomTexture && o.CustomTexture.Length > 0;
        _texture = o.CustomTexture;
        _useReflection = o.UseCustomReflection && o.CustomReflection.Length > 0;
        _reflection = o.CustomReflection;

        SpecularToggle.IsChecked = o.Specular;
        UpdateDependentCards();
    }

    private void UpdateDependentCards()
    {
        if (!IsInitialized)
        {
            return;
        }

        TextCard.IsEnabled = ShowCombo.SelectedIndex == 0;
        SpeedCard.IsEnabled = RotationCombo.SelectedIndex != (int)Text3DRotation.None;

        var surface = SelectedSurface;
        ColorCard.Visibility = surface == Text3DSurface.SolidColor ? Visibility.Visible : Visibility.Collapsed;
        PictureCard.Visibility = surface == Text3DSurface.SolidColor ? Visibility.Collapsed : Visibility.Visible;

        var isTexture = surface == Text3DSurface.Texture;
        var useCustom = isTexture ? _useTexture : _useReflection;
        var file = isTexture ? _texture : _reflection;

        PictureTitle.Text = isTexture ? "Texture picture" : "Reflection picture";
        PictureDescription.Text = useCustom
            ? file
            : isTexture ? "Built-in texture. Pick your own picture to wrap it around the letters."
                        : "Built-in reflection. Pick your own picture to mirror it in the letters.";
        PictureResetButton.Visibility = useCustom ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateDependentCards();

    private void RotationCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateDependentCards();

    private void SurfaceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateDependentCards();

    // ----- Colour swatches -----

    private void BuildSwatches(int? selectedColorRef)
    {
        SwatchPanel.Children.Clear();
        var style = (Style)FindResource("ColorSwatch");
        var matched = false;

        foreach (var (name, hex) in Palette)
        {
            int? colorRef = hex is null ? null : ToColorRef((Color)ColorConverter.ConvertFromString(hex));
            var swatch = CreateSwatch(style, name, colorRef);
            if (colorRef == selectedColorRef)
            {
                swatch.IsChecked = true;
                matched = true;
            }

            SwatchPanel.Children.Add(swatch);
        }

        // Keep a colour chosen earlier in the classic dialog that isn't in our palette.
        if (!matched && selectedColorRef is { } custom)
        {
            var swatch = CreateSwatch(style, "Current color", custom);
            swatch.IsChecked = true;
            SwatchPanel.Children.Add(swatch);
        }
    }

    private static RadioButton CreateSwatch(Style style, string name, int? colorRef)
    {
        Brush background = colorRef is { } c
            ? new SolidColorBrush(FromColorRef(c))
            : new LinearGradientBrush(
                new GradientStopCollection
                {
                    new(Color.FromRgb(0xFF, 0x8A, 0x80), 0),
                    new(Color.FromRgb(0xFF, 0xD5, 0x4F), 0.35),
                    new(Color.FromRgb(0x69, 0xF0, 0xAE), 0.65),
                    new(Color.FromRgb(0x82, 0xB1, 0xFF), 1),
                },
                45);

        var swatch = new RadioButton
        {
            Style = style,
            GroupName = "TextColor",
            Background = background,
            Tag = colorRef,
            ToolTip = name,
        };
        AutomationProperties.SetName(swatch, name);
        return swatch;
    }

    private int? SelectedColorRef =>
        SwatchPanel.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as int?;

    private static int ToColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    private static Color FromColorRef(int c) => Color.FromRgb((byte)(c & 0xFF), (byte)((c >> 8) & 0xFF), (byte)((c >> 16) & 0xFF));

    // ----- Fonts -----

    private static List<string> GetFontNames(string current)
    {
        var english = XmlLanguage.GetLanguage("en-us");
        var names = Fonts.SystemFontFamilies
            .Select(f => f.FamilyNames.TryGetValue(english, out var n) ? n : f.Source)
            .Where(n => !string.IsNullOrWhiteSpace(n) && !n.StartsWith("Global ", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        if (!string.IsNullOrWhiteSpace(current) && !names.Contains(current, StringComparer.OrdinalIgnoreCase))
        {
            names.Insert(0, current);
        }

        return names;
    }

    private void SelectFont(string face)
    {
        var names = (List<string>)FontCombo.ItemsSource;
        FontCombo.SelectedItem = names.FirstOrDefault(n => n.Equals(face, StringComparison.OrdinalIgnoreCase))
                                 ?? names.FirstOrDefault(n => n.Equals("Tahoma", StringComparison.OrdinalIgnoreCase));
    }

    // ----- Texture / reflection pictures -----

    private void PictureBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = PictureTitle.Text,
            Filter = PictureFilter,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var file = EnsureBitmapFile(dialog.FileName);
            if (SelectedSurface == Text3DSurface.Texture)
            {
                _texture = file;
                _useTexture = true;
            }
            else
            {
                _reflection = file;
                _useReflection = true;
            }

            ErrorText.Text = string.Empty;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException
                                       or FileFormatException or ArgumentException)
        {
            ErrorText.Text = $"That picture couldn't be used: {ex.Message}";
        }

        UpdateDependentCards();
    }

    private void PictureReset_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedSurface == Text3DSurface.Texture)
        {
            _useTexture = false;
        }
        else
        {
            _useReflection = false;
        }

        UpdateDependentCards();
    }

    /// <summary>
    /// The 3D Text screen saver only reads .bmp files, so other picture types are converted
    /// to a .bmp copy in the app's own folder.
    /// </summary>
    private static string EnsureBitmapFile(string path)
    {
        if (string.Equals(Path.GetExtension(path), ".bmp", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ScreenSaverSettings", "Pictures");
        Directory.CreateDirectory(folder);

        var decoder = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];

        // Keep it a sensible size for a texture.
        const double maxSide = 1024;
        var scale = Math.Min(1.0, maxSide / Math.Max(frame.PixelWidth, frame.PixelHeight));
        if (scale < 1.0)
        {
            frame = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
        }

        var rgb = new FormatConvertedBitmap(frame, PixelFormats.Bgr24, null, 0);
        var target = Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + ".bmp");

        var encoder = new BmpBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rgb));
        using (var stream = File.Create(target))
        {
            encoder.Save(stream);
        }

        return target;
    }

    // ----- Footer -----

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        ShowOptions(new Text3DOptions());
        ErrorText.Text = string.Empty;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var showTime = ShowCombo.SelectedIndex == 1;
        var text = CustomTextBox.Text.Trim();
        if (!showTime && text.Length == 0)
        {
            ErrorText.Text = "Type some text, or choose \"Current time\".";
            CustomTextBox.Focus();
            return;
        }

        _options.ShowTime = showTime;
        _options.Text = text.Length > 0 ? text : _options.Text;
        _options.FontFace = FontCombo.SelectedItem as string ?? _options.FontFace;
        _options.Bold = BoldToggle.IsChecked == true;
        _options.Italic = ItalicToggle.IsChecked == true;
        _options.Rotation = (Text3DRotation)Math.Max(0, RotationCombo.SelectedIndex);
        _options.RotationSpeed = (int)SpeedSlider.Value;
        _options.Size = (int)SizeSlider.Value;
        _options.Resolution = (int)ResolutionSlider.Value;
        _options.Surface = SelectedSurface;
        _options.Specular = SpecularToggle.IsChecked == true;

        if (SelectedColorRef is { } color)
        {
            _options.UseCustomColor = true;
            _options.Color = color;
        }
        else
        {
            _options.UseCustomColor = false;
        }

        _options.UseCustomTexture = _useTexture;
        _options.CustomTexture = _texture;
        _options.UseCustomReflection = _useReflection;
        _options.CustomReflection = _reflection;

        try
        {
            _options.Save();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            ErrorText.Text = $"Couldn't save: {ex.Message}";
            return;
        }

        Saved = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
