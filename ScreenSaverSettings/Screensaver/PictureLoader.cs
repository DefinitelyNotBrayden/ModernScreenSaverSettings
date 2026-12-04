using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ScreenSaverSettings.Screensaver;

/// <summary>Finds and loads pictures for the slideshow and the clock's wallpaper background.</summary>
internal static class PictureLoader
{
    private const int FindLimit = 5000;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".dib", ".gif", ".tif", ".tiff",
        ".jxr", ".wdp", ".webp", ".heic", ".heif",
    };

    // Names cameras and phones give pictures (IMG_1234, PXL_20240101_..., Screenshot 2024-...), which make poor captions.
    private static readonly Regex CameraPrefix = new(
        @"^(img|dsc[nf]?|pxl|mvimg|vid|pano|photo|screenshot|screen shot|wp|dcim|p)[\s\-]*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly object CacheGate = new();
    private static (string Folder, DateTime FoundAt, List<string> Files)? _cache;

    /// <summary>Pictures in a folder and its subfolders (sorted), remembered for a minute so previews stay quick.</summary>
    public static List<string> Find(string folder)
    {
        lock (CacheGate)
        {
            if (_cache is { } c
                && string.Equals(c.Folder, folder, StringComparison.OrdinalIgnoreCase)
                && DateTime.UtcNow - c.FoundAt < TimeSpan.FromMinutes(1))
            {
                return new List<string>(c.Files);
            }
        }

        var files = new List<string>();
        if (Directory.Exists(folder))
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            };

            try
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*", options))
                {
                    if (Extensions.Contains(Path.GetExtension(file)))
                    {
                        files.Add(file);
                        if (files.Count >= FindLimit)
                        {
                            break;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Use whatever was found before the problem.
            }
        }

        files.Sort(StringComparer.CurrentCultureIgnoreCase);
        lock (CacheGate)
        {
            _cache = (folder, DateTime.UtcNow, files);
        }

        return new List<string>(files);
    }

    /// <summary>"Beach_day.jpg" → "Beach day". Camera-style names (IMG_1234) get no caption.</summary>
    public static string? CaptionFor(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path).Replace('_', ' ').Trim();
        var meaningful = CameraPrefix.Replace(name, string.Empty);
        return meaningful.Count(char.IsLetter) >= 3 ? name : null;
    }

    /// <summary>
    /// Loads a picture no bigger than it needs to be to fit inside <paramref name="fit"/> (in pixels),
    /// turned the right way up (phones save many photos sideways and say so in the file).
    /// Returns null for anything that can't be read.
    /// </summary>
    public static BitmapSource? TryLoad(string path, Size fit)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            var orientation = ReadOrientation(frame);
            double width = frame.PixelWidth;
            double height = frame.PixelHeight;
            if (width < 1 || height < 1)
            {
                return null;
            }

            var sideways = orientation is >= 5 and <= 8;
            var (shownWidth, shownHeight) = sideways ? (height, width) : (width, height);
            var scale = Math.Min(1.0, Math.Min(fit.Width / shownWidth, fit.Height / shownHeight));

            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (scale < 1)
            {
                // Decoding small is much faster and lighter than decoding a 50-megapixel photo in full.
                image.DecodePixelWidth = Math.Max(1, (int)Math.Round(width * scale));
            }

            image.EndInit();

            BitmapSource result = image;
            if (OrientationTransform(orientation) is { } transform)
            {
                result = new TransformedBitmap(image, transform);
            }

            result.Freeze();
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                       or FileFormatException or ArgumentException or InvalidOperationException
                                       or OverflowException or COMException)
        {
            return null;
        }
    }

    private static int ReadOrientation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is BitmapMetadata metadata
                && metadata.ContainsQuery("System.Photo.Orientation")
                && metadata.GetQuery("System.Photo.Orientation") is ushort orientation)
            {
                return orientation;
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException or COMException)
        {
            // No readable orientation: show it as stored.
        }

        return 1;
    }

    private static Transform? OrientationTransform(int orientation) => orientation switch
    {
        2 => new ScaleTransform(-1, 1),
        3 => new RotateTransform(180),
        4 => new ScaleTransform(1, -1),
        5 => new TransformGroup { Children = { new RotateTransform(90), new ScaleTransform(-1, 1) } },
        6 => new RotateTransform(90),
        7 => new TransformGroup { Children = { new RotateTransform(270), new ScaleTransform(-1, 1) } },
        8 => new RotateTransform(270),
        _ => null,
    };
}
