using System.Runtime.InteropServices;
using ScreenSaverSettings.Native;
using ScreenSaverSettings.Services;

namespace ScreenSaverSettings.Screensaver;

/// <summary>One monitor: where it is (in real pixels), Windows' name for it, and a friendly label.</summary>
internal sealed record MonitorInfo(NativeMethods.RECT Bounds, string DeviceName, bool IsPrimary, string Label);

internal static class Monitors
{
    /// <summary>
    /// All monitors, main one first. Others are named by where they sit next to the main one ("Left screen"),
    /// because Windows' internal numbers (like DISPLAY5) don't match what people see in Settings.
    /// </summary>
    public static List<MonitorInfo> GetAll()
    {
        var found = new List<(NativeMethods.RECT Bounds, string Device, bool Primary)>();
        NativeMethods.MonitorEnumProc callback = (IntPtr monitor, IntPtr _, ref NativeMethods.RECT bounds, IntPtr _) =>
        {
            var info = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
            var ok = NativeMethods.GetMonitorInfo(monitor, ref info);
            found.Add((bounds, ok ? info.szDevice : $"Monitor{found.Count}", ok && (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0));
            return true;
        };
        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);

        if (found.Count == 0)
        {
            return new List<MonitorInfo>();
        }

        if (!found.Any(m => m.Primary))
        {
            found[0] = (found[0].Bounds, found[0].Device, true);
        }

        var main = found.First(m => m.Primary);
        var (mainX, mainY) = Center(main.Bounds);

        var others = found
            .Where(m => !m.Primary)
            .Select(m =>
            {
                var (x, y) = Center(m.Bounds);
                var dx = x - mainX;
                var dy = y - mainY;
                var side = Math.Abs(dx) >= Math.Abs(dy)
                    ? (dx < 0 ? "Left screen" : "Right screen")
                    : (dy < 0 ? "Screen above" : "Screen below");
                return (m.Bounds, m.Device, Side: side, Order: Math.Abs(dx) >= Math.Abs(dy) ? Math.Abs(dx) : Math.Abs(dy));
            })
            .ToList();

        var result = new List<MonitorInfo> { new(main.Bounds, main.Device, true, "Main screen") };
        foreach (var group in others.GroupBy(o => o.Side))
        {
            var ordered = group.OrderBy(o => o.Order).ToList();
            for (var i = 0; i < ordered.Count; i++)
            {
                // Two screens on the same side become "Left screen 1" (nearest) and "Left screen 2".
                var label = ordered.Count == 1 ? group.Key : $"{group.Key} {i + 1}";
                result.Add(new MonitorInfo(ordered[i].Bounds, ordered[i].Device, false, label));
            }
        }

        return result;
    }

    /// <summary>How a design refers to a screen: "Main" for the main one, otherwise its label ("Left screen").</summary>
    public static string KeyFor(MonitorInfo? monitor) =>
        monitor is null || monitor.IsPrimary ? ModernSaverOptions.MainScreen : monitor.Label;

    private static (double X, double Y) Center(NativeMethods.RECT r) => ((r.Left + r.Right) / 2.0, (r.Top + r.Bottom) / 2.0);
}
