using System.Globalization;

namespace ScreenSaverSettings.Screensaver;

/// <summary>The time and date, written the way the PC's region settings say.</summary>
public static class TimeText
{
    /// <summary>Splits the time into "3:45" and "PM" (null where the region uses a 24-hour clock).</summary>
    public static (string Time, string? AmPm) Split(DateTime now)
    {
        var culture = CultureInfo.CurrentCulture;
        var pattern = culture.DateTimeFormat.ShortTimePattern;
        var hasDesignator = pattern.Contains('t');
        var timePattern = pattern.Replace("tt", string.Empty).Replace("t", string.Empty).Trim();
        if (timePattern.Length == 1)
        {
            timePattern = "%" + timePattern;
        }

        var ampm = hasDesignator ? now.ToString("tt", culture) : null;
        return (now.ToString(timePattern, culture), string.IsNullOrWhiteSpace(ampm) ? null : ampm);
    }

    /// <summary>"3:45 PM" or "15:45".</summary>
    public static string Time(DateTime now)
    {
        var (time, ampm) = Split(now);
        return ampm is null ? time : $"{time} {ampm}";
    }

    /// <summary>"Thursday, December 3".</summary>
    public static string Date(DateTime now)
    {
        var culture = CultureInfo.CurrentCulture;
        return $"{now.ToString("dddd", culture)}, {now.ToString(culture.DateTimeFormat.MonthDayPattern, culture)}";
    }
}
