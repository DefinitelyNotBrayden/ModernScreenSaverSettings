using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ScreenSaverSettings.Native;
using ScreenSaverSettings.Services;

namespace ScreenSaverSettings.Screensaver;

/// <summary>One full-screen window of the running screen saver, covering a single monitor.</summary>
internal sealed class SaverWindow : Window
{
    /// <summary>Ignore the little bumps that happen right as the screen saver starts.</summary>
    public static readonly TimeSpan StartupGrace = TimeSpan.FromMilliseconds(800);

    private const int MoveThreshold = 12;

    private readonly NativeMethods.RECT _bounds;
    private readonly DateTime _shownAt = DateTime.UtcNow;
    private NativeMethods.POINT? _mouseStart;

    public SaverWindow(NativeMethods.RECT bounds, ModernSaverOptions options, bool showTime, string screenKey, bool showMessages)
    {
        _bounds = bounds;
        var width = bounds.Right - bounds.Left;
        var height = bounds.Bottom - bounds.Top;

        Title = ModernSaverFile.DisplayName;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = Cursors.None;
        WindowStartupLocation = WindowStartupLocation.Manual;

        // Rough placement; the exact pixel position is set as soon as the window exists.
        Left = bounds.Left;
        Top = bounds.Top;
        Width = width;
        Height = height;

        Content = new SaverScene(options, new Size(width, height), isPreview: false, showTime, screenKey, showMessages);

        SourceInitialized += (_, _) => Place();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        Loaded += (_, _) => Place();
    }

    /// <summary>Any key, click, touch or real mouse movement ends the screen saver.</summary>
    public event EventHandler? ExitRequested;

    private bool InGrace => DateTime.UtcNow - _shownAt < StartupGrace;

    /// <summary>Covers the monitor exactly, in real pixels, whatever its scaling.</summary>
    private void Place()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST,
                _bounds.Left, _bounds.Top, _bounds.Right - _bounds.Left, _bounds.Bottom - _bounds.Top,
                NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOACTIVATE);
        }
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (!NativeMethods.GetCursorPos(out var now))
        {
            return;
        }

        if (_mouseStart is not { } start || InGrace)
        {
            _mouseStart = now;
            return;
        }

        if (Math.Abs(now.X - start.X) > MoveThreshold || Math.Abs(now.Y - start.Y) > MoveThreshold)
        {
            RequestExit();
        }
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        e.Handled = true;
        RequestExit();
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        e.Handled = true;
        RequestExit();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        e.Handled = true;
        RequestExit();
    }

    protected override void OnPreviewTouchDown(TouchEventArgs e)
    {
        base.OnPreviewTouchDown(e);
        RequestExit();
    }

    protected override void OnPreviewStylusDown(StylusDownEventArgs e)
    {
        base.OnPreviewStylusDown(e);
        RequestExit();
    }

    private void RequestExit() => ExitRequested?.Invoke(this, EventArgs.Empty);
}
