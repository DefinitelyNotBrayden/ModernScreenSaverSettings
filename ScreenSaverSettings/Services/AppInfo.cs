namespace ScreenSaverSettings.Services;

/// <summary>App details shown in the UI. The version comes from &lt;Version&gt; in ScreenSaverSettings.csproj.</summary>
public static class AppInfo
{
    public static string Version { get; } = GetVersion();

    private static string GetVersion()
    {
        var v = typeof(AppInfo).Assembly.GetName().Version;
        return v is null ? "1.0.0" : $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
    }
}
