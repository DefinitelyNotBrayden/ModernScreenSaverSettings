using System.Windows;

namespace ScreenSaverSettings.Views;

internal static class WindowSizing
{
    /// <summary>Shrinks a window so it fits on small screens (common on classroom laptops).</summary>
    public static void FitToWorkArea(Window window)
    {
        var area = SystemParameters.WorkArea;
        window.Height = Math.Min(window.Height, Math.Max(window.MinHeight, area.Height - 24));
        window.Width = Math.Min(window.Width, Math.Max(window.MinWidth, area.Width - 24));
    }
}
