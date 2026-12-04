using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;
using ScreenSaverSettings.Native;

namespace ScreenSaverSettings.Services;

/// <summary>
/// "Pause screen saver": for presentations and videos. A small hidden copy of the app runs for as long as the pause lasts.
/// It turns the screen saver off for this session only (never saved to your settings) and keeps the screen on.
/// When the time is up, you resume, or the helper ends for any reason (even a crash or restart),
/// your normal setting comes back by itself.
/// </summary>
public static class PauseService
{
    private const string MutexName = @"Local\ScreenSaverSettings.Pause";
    private const string ResumeEventName = @"Local\ScreenSaverSettings.Resume";

    // A volatile key: Windows deletes it when you sign out or restart.
    private const string StateKeyPath = AppSettings.KeyPath + @"\Pause";
    private const string UntilValue = "Until";
    private const string Forever = "forever";

    public static bool IsPaused
    {
        get
        {
            if (Mutex.TryOpenExisting(MutexName, out var mutex))
            {
                mutex.Dispose();
                return true;
            }

            return false;
        }
    }

    /// <summary>When the pause ends; null while paused "until I resume" (or when not paused).</summary>
    public static DateTime? PausedUntil
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(StateKeyPath);
            return key?.GetValue(UntilValue) is string text
                   && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var until)
                ? until
                : null;
        }
    }

    /// <summary>Starts a pause; <paramref name="duration"/> null means until you resume.</summary>
    public static async Task PauseAsync(TimeSpan? duration)
    {
        if (IsPaused)
        {
            await ResumeAsync();
        }

        var minutes = duration is { } d ? Math.Max(1, (int)Math.Round(d.TotalMinutes)) : 0;
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Can't tell where this app is running from.");
        Process.Start(new ProcessStartInfo(exe, $"--pause {minutes}") { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
        await WaitUntilAsync(() => IsPaused, TimeSpan.FromSeconds(10));
    }

    public static async Task ResumeAsync()
    {
        if (EventWaitHandle.TryOpenExisting(ResumeEventName, out var resume))
        {
            using (resume)
            {
                resume.Set();
            }
        }

        await WaitUntilAsync(() => !IsPaused, TimeSpan.FromSeconds(5));
    }

    /// <summary>Ends a pause without waiting (used when uninstalling).</summary>
    public static void RequestResume()
    {
        if (EventWaitHandle.TryOpenExisting(ResumeEventName, out var resume))
        {
            using (resume)
            {
                resume.Set();
            }
        }
    }

    /// <summary>Saving settings turns the screen saver back on, so re-apply a pause that's still running.</summary>
    public static void ReapplyIfPaused()
    {
        if (IsPaused)
        {
            SetActiveForThisSession(false);
        }
    }

    /// <summary>If a pause helper ever disappeared without tidying up, put the normal setting back.</summary>
    public static void RepairIfStale()
    {
        if (!IsPaused && HasState())
        {
            RestoreSavedSetting();
            ClearState();
        }
    }

    /// <summary>The hidden helper (started with --pause &lt;minutes&gt;; 0 means until resumed).</summary>
    public static void RunPause(int minutes)
    {
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            return; // Already paused.
        }

        using var resume = new EventWaitHandle(false, EventResetMode.AutoReset, ResumeEventName);
        DateTime? until = minutes > 0 ? DateTime.Now.AddMinutes(minutes) : null;
        WriteState(until);

        try
        {
            SetActiveForThisSession(false);
            NativeMethods.SetThreadExecutionState(
                NativeMethods.ES_CONTINUOUS | NativeMethods.ES_DISPLAY_REQUIRED | NativeMethods.ES_SYSTEM_REQUIRED);

            // Check the clock once a minute, so time spent asleep counts too.
            while (until is null || DateTime.Now < until)
            {
                var wait = until is { } end
                    ? TimeSpan.FromMilliseconds(Math.Clamp((end - DateTime.Now).TotalMilliseconds, 0, 60_000))
                    : TimeSpan.FromMinutes(1);
                if (resume.WaitOne(wait))
                {
                    break;
                }
            }
        }
        finally
        {
            NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS);
            RestoreSavedSetting();
            ClearState();
            mutex.ReleaseMutex();
        }
    }

    /// <summary>Changes whether the screen saver can start, for this session only (not saved to your profile).</summary>
    private static void SetActiveForThisSession(bool active) =>
        NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETSCREENSAVEACTIVE, active ? 1u : 0u, IntPtr.Zero, 0);

    private static void RestoreSavedSetting()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
        var saved = key?.GetValue("ScreenSaveActive") as string;
        SetActiveForThisSession(saved != "0");
    }

    private static void WriteState(DateTime? until)
    {
        // Make sure the app's own key exists as a normal key first (a volatile key can't hold normal ones).
        Registry.CurrentUser.CreateSubKey(AppSettings.KeyPath)?.Dispose();
        using var key = Registry.CurrentUser.CreateSubKey(StateKeyPath, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryOptions.Volatile);
        key.SetValue(UntilValue, until?.ToString("o", CultureInfo.InvariantCulture) ?? Forever, RegistryValueKind.String);
    }

    private static bool HasState()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StateKeyPath);
        return key?.GetValue(UntilValue) is not null;
    }

    private static void ClearState() =>
        Registry.CurrentUser.DeleteSubKeyTree(StateKeyPath, throwOnMissingSubKey: false);

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < timeout)
        {
            await Task.Delay(100);
        }
    }
}
