using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using ScreenSaverSettings.Services;

namespace ScreenSaverSettings.Screensaver;

/// <summary>
/// Turns the items of a custom design into things on screen. The designer and the running screen saver
/// both use this, which is what makes the designer "what you see is what you get".
/// </summary>
internal static class DesignRenderer
{
    private const int PictureCacheLimit = 24;
    private static readonly Dictionary<string, BitmapSource?> PictureCache = new(StringComparer.OrdinalIgnoreCase);

    public static FrameworkElement Create(DesignItem item, DateTime now)
    {
        FrameworkElement element = item.Kind switch
        {
            DesignItemKind.Picture => CreatePicture(item),
            DesignItemKind.Shape => new Border
            {
                Background = BrushFrom(item.Color, Colors.Black),
                CornerRadius = new CornerRadius(Math.Max(0, item.CornerRadius)),
            },
            _ => CreateText(item, now),
        };

        element.Opacity = Math.Clamp(item.Opacity, 0.05, 1);
        if (item.Shadow)
        {
            element.Effect = new DropShadowEffect
            {
                BlurRadius = item.IsText ? 28 : 40,
                ShadowDepth = item.IsText ? 0 : 8,
                Direction = 270,
                Opacity = item.IsText ? 0.55 : 0.45,
                Color = Colors.Black,
                RenderingBias = RenderingBias.Performance,
            };
        }

        return element;
    }

    /// <summary>Puts an item where it belongs on a screen <paramref name="width"/> by <paramref name="height"/> units.</summary>
    public static void Place(FrameworkElement element, DesignItem item, double width, double height)
    {
        Canvas.SetLeft(element, item.X * width);
        Canvas.SetTop(element, item.Y * height);
        element.Width = Math.Max(1, item.Width * width);
        element.Height = item.IsText ? double.NaN : Math.Max(1, item.Height * height);
    }

    public static string TextFor(DesignItem item, DateTime now) => item.Kind switch
    {
        DesignItemKind.Clock => TimeText.Time(now),
        DesignItemKind.Date => TimeText.Date(now),
        _ => string.IsNullOrEmpty(item.Text) ? " " : item.Text,
    };

    public static SolidColorBrush BrushFrom(string? hex, Color fallback)
    {
        var brush = new SolidColorBrush(TryParseColor(hex, out var color) ? color : fallback);
        brush.Freeze();
        return brush;
    }

    public static bool TryParseColor(string? hex, out Color color)
    {
        color = Colors.White;
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        var text = hex.Trim();
        if (!text.StartsWith('#'))
        {
            text = "#" + text;
        }

        if (text.Length is not (4 or 7 or 9))
        {
            return false;
        }

        try
        {
            color = (Color)ColorConverter.ConvertFromString(text);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static BitmapSource? LoadPicture(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        lock (PictureCache)
        {
            if (PictureCache.TryGetValue(path, out var cached))
            {
                return cached;
            }
        }

        var picture = PictureLoader.TryLoad(path, new Size(1920, 1920));
        lock (PictureCache)
        {
            if (PictureCache.Count >= PictureCacheLimit)
            {
                PictureCache.Clear();
            }

            PictureCache[path] = picture;
        }

        return picture;
    }

    private static TextBlock CreateText(DesignItem item, DateTime now)
    {
        var text = new TextBlock
        {
            Text = TextFor(item, now),
            FontFamily = new FontFamily($"{item.Font}, Segoe UI"),
            FontSize = Math.Clamp(item.FontSize, 6, 1000),
            FontWeight = item.Bold ? FontWeights.SemiBold : FontWeights.Normal,
            FontStyle = item.Italic ? FontStyles.Italic : FontStyles.Normal,
            Foreground = BrushFrom(item.Color, Colors.White),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = item.Align switch
            {
                DesignAlign.Left => TextAlignment.Left,
                DesignAlign.Right => TextAlignment.Right,
                _ => TextAlignment.Center,
            },
        };

        TextOptions.SetTextFormattingMode(text, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(text, TextRenderingMode.Grayscale);
        return text;
    }

    private static FrameworkElement CreatePicture(DesignItem item)
    {
        var picture = LoadPicture(item.PicturePath);
        var border = new Border { CornerRadius = new CornerRadius(Math.Max(0, item.CornerRadius)) };
        if (picture is not null)
        {
            var brush = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            brush.Freeze();
            border.Background = brush;
        }
        else
        {
            // The picture went missing: keep a visible placeholder rather than an invisible gap.
            border.Background = BrushFrom("#40FFFFFF", Colors.Gray);
            border.Child = new TextBlock
            {
                Text = "Picture not found",
                Foreground = Brushes.White,
                FontSize = 28,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        return border;
    }
}
