using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenSaverSettings.Native;
using ScreenSaverSettings.Services;

namespace ScreenSaverSettings.Screensaver;

public enum SaverMode
{
    /// <summary>/s: run full screen.</summary>
    FullScreen,

    /// <summary>/p &lt;window&gt;: draw inside Windows' small preview box.</summary>
    Preview,

    /// <summary>/c (or no switch): show the options.</summary>
    Configure,
}

/// <summary>Runs the Modern Screen Saver when Windows starts ModernScreenSaver.scr.</summary>
internal static class SaverLauncher
{
    /// <summary>
    /// Reads the switches Windows gives a screen saver: /s, /p &lt;hwnd&gt; and /c[:&lt;hwnd&gt;],
    /// in upper or lower case, with "/" or "-". Our own switches (like --select) never match.
    /// </summary>
    public static bool TryParse(string[] args, bool runningAsScreenSaver, out SaverMode mode, out IntPtr window)
    {
        mode = SaverMode.Configure;
        window = IntPtr.Zero;

        if (args.Length == 0)
        {
            // Double-clicking a .scr file, or "Configure" without a switch, opens its options.
            return runningAsScreenSaver;
        }

        var first = args[0].Trim();
        if (first.Length < 2 || (first[0] != '/' && first[0] != '-'))
        {
            return false;
        }

        var rest = first[2..];
        if (rest.Length > 0 && rest[0] != ':')
        {
            return runningAsScreenSaver; // Something like "--select": not a screen saver switch.
        }

        var value = rest.TrimStart(':');
        if (value.Length == 0 && args.Length > 1)
        {
            value = args[1];
        }

        if (long.TryParse(value, out var handle))
        {
            window = new IntPtr(handle);
        }

        switch (char.ToLowerInvariant(first[1]))
        {
            case 's':
                mode = SaverMode.FullScreen;
                return true;
            case 'p':
            case 'l':
                mode = SaverMode.Preview;
                return window != IntPtr.Zero;
            case 'c':
                mode = SaverMode.Configure;
                return true;
            default:
                return runningAsScreenSaver;
        }
    }

    /// <summary>
    /// Covers every monitor with the screen saver until a key, click or mouse movement.
    /// Used both by the real screen saver and for "Preview" inside the app.
    /// </summary>
    public static void ShowFullScreen(ModernSaverOptions options, Action? finished = null)
    {
        var app = Application.Current;
        var monitors = Monitors.GetAll();
        if (monitors.Count == 0)
        {
            var screen = new NativeMethods.RECT
            {
                Right = (int)SystemParameters.PrimaryScreenWidth,
                Bottom = (int)SystemParameters.PrimaryScreenHeight,
            };
            monitors.Add(new MonitorInfo(screen, string.Empty, true, "Main screen"));
        }

        var windows = monitors
            .Select(monitor => new SaverWindow(
                monitor.Bounds,
                options,
                ShowsTimeOn(monitor, monitors, options.TimeScreens),
                Monitors.KeyFor(monitor),
                ShowsTimeOn(monitor, monitors, options.MessageScreens)))
            .ToList();
        var started = DateTime.UtcNow;
        var done = false;

        void Finish()
        {
            if (done)
            {
                return;
            }

            done = true;
            app.Deactivated -= OnDeactivated;
            foreach (var window in windows)
            {
                window.Close();
            }

            finished?.Invoke();
        }

        // Switching to another app (Alt+Tab, a notification taken over the screen...) also ends it.
        void OnDeactivated(object? sender, EventArgs e)
        {
            if (DateTime.UtcNow - started > SaverWindow.StartupGrace)
            {
                Finish();
            }
        }

        foreach (var window in windows)
        {
            window.ExitRequested += (_, _) => Finish();
            window.Show();
        }

        windows.FirstOrDefault()?.Activate();
        app.Deactivated += OnDeactivated;
    }

    /// <summary>Draws the screen saver inside another program's window (Windows' preview box).</summary>
    public static void RunPreview(Application app, IntPtr parent)
    {
        if (!NativeMethods.IsWindow(parent) || !NativeMethods.GetClientRect(parent, out var area))
        {
            app.Shutdown();
            return;
        }

        var width = Math.Max(1, area.Right - area.Left);
        var height = Math.Max(1, area.Bottom - area.Top);
        var source = new HwndSource(new HwndSourceParameters(ModernSaverFile.DisplayName)
        {
            ParentWindow = parent,
            WindowStyle = NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_CLIPCHILDREN,
            PositionX = 0,
            PositionY = 0,
            Width = width,
            Height = height,
        })
        {
            SizeToContent = SizeToContent.Manual,
            RootVisual = new System.Windows.Controls.Border
            {
                Background = Brushes.Black,
                Child = new SaverScene(ModernSaverOptions.Load(), new Size(640, 400), isPreview: true),
            },
        };

        // Follow the preview box: resize with it, and quit when it goes away.
        var watcher = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        watcher.Tick += (_, _) =>
        {
            if (!NativeMethods.IsWindow(parent))
            {
                watcher.Stop();
                app.Shutdown();
                return;
            }

            if (NativeMethods.GetClientRect(parent, out var now)
                && (now.Right - now.Left != width || now.Bottom - now.Top != height))
            {
                width = Math.Max(1, now.Right - now.Left);
                height = Math.Max(1, now.Bottom - now.Top);
                NativeMethods.SetWindowPos(source.Handle, IntPtr.Zero, 0, 0, width, height,
                    NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            }
        };
        watcher.Start();
        source.Disposed += (_, _) => app.Shutdown();
    }

    /// <summary>
    /// Whether a screen shows the time. A chosen screen that isn't plugged in right now
    /// falls back to the main screen, so the time never disappears everywhere.
    /// </summary>
    public static bool ShowsTimeOn(MonitorInfo monitor, IReadOnlyList<MonitorInfo> all, string choice)
    {
        if (string.Equals(choice, ModernSaverOptions.AllScreens, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var chosen = all.FirstOrDefault(m => string.Equals(m.DeviceName, choice, StringComparison.OrdinalIgnoreCase));
        return chosen is not null
            ? ReferenceEquals(chosen, monitor)
            : monitor.IsPrimary;
    }
}
