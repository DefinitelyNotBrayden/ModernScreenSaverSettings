using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using ScreenSaverSettings.Native;

namespace ScreenSaverSettings.Controls;

/// <summary>
/// Hosts a native child window and runs a screen saver inside it with the standard
/// "/p &lt;hwnd&gt;" preview switch, the same way the classic dialog's little monitor works.
/// </summary>
public sealed class ScreenSaverPreviewHost : HwndHost
{
    private IntPtr _hwnd;
    private Process? _process;
    private string? _path;
    private Size _boxSize;        // latest size of the child window, in device pixels
    private Size _startedAtSize;  // _boxSize when the running preview was started

    /// <summary>Starts (or switches) the live preview.</summary>
    public void Play(string path)
    {
        _path = path;
        Restart();
    }

    /// <summary>Stops the live preview.</summary>
    public void Stop()
    {
        _path = null;
        StopProcess();
    }

    /// <summary>Starts the current preview again, for example after its settings changed.</summary>
    public void Restart()
    {
        StopProcess();
        TryStart();
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _hwnd = NativeMethods.CreateWindowEx(
            0, "static", string.Empty,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_CLIPCHILDREN | NativeMethods.SS_BLACKRECT,
            0, 0, 1, 1,
            hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

        return new HandleRef(this, _hwnd);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        StopProcess();
        NativeMethods.DestroyWindow(hwnd.Handle);
        _hwnd = IntPtr.Zero;
    }

    protected override void OnWindowPositionChanged(Rect rcBoundingBox)
    {
        base.OnWindowPositionChanged(rcBoundingBox);
        _boxSize = rcBoundingBox.Size;

        // Screen savers read the window size once when they start, so (re)start once we
        // have a real size, and again if the size changes (for example a DPI change).
        if (_path is not null && _boxSize != _startedAtSize)
        {
            Restart();
        }
    }

    private void TryStart()
    {
        if (_path is null || _hwnd == IntPtr.Zero || _boxSize.Width < 1 || _boxSize.Height < 1)
        {
            return;
        }

        try
        {
            _process = Process.Start(new ProcessStartInfo(_path, $"/p {_hwnd.ToInt64()}")
            {
                UseShellExecute = false,
            });
            _startedAtSize = _boxSize;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _process = null;
        }
    }

    private void StopProcess()
    {
        var process = _process;
        _process = null;
        _startedAtSize = default;

        if (process is not null)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    process.WaitForExit(1000);
                }
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                // It already closed on its own.
            }
            finally
            {
                process.Dispose();
            }
        }

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, true);
        }
    }
}
