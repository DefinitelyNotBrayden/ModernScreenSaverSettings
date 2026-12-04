using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace ScreenSaverSettings.Services;

/// <summary>How this PC got the app, which decides which installer an update uses.</summary>
public enum InstallKind
{
    NotInstalled,
    Setup,
    Msi,
}

/// <param name="VersionText">As written in the file name and the release tag, for example "1.3.0".</param>
public sealed record AvailableUpdate(Version Version, string VersionText, string FileName, string Sha256, InstallKind Kind);

/// <summary>
/// Keeps the installed app up to date from the GitHub releases.
/// Every release includes SHA256SUMS.txt, which lists its installers (and so the newest version) and their checksums;
/// a download is only used if it matches. Runs from the scheduled task (<c>--update</c>) and from the main window.
/// </summary>
public static class Updater
{
    public const string Repository = "DefinitelyNotBrayden/ModernScreenSaverSettings";
    public const string ReleasesPage = "https://github.com/" + Repository + "/releases/latest";

    private const string LatestChecksums = "https://github.com/" + Repository + "/releases/latest/download/SHA256SUMS.txt";
    private const string DownloadBase = "https://github.com/" + Repository + "/releases/download/";

    private static readonly Regex ChecksumLine = new(@"^(?<hash>[0-9a-fA-F]{64})\s+\*?(?<name>\S+)\s*$", RegexOptions.Multiline);
    private static readonly Regex SetupFile = new(@"^ScreenSaverSettings-Setup-(?<v>\d+(\.\d+){1,3})\.exe$", RegexOptions.IgnoreCase);
    private static readonly Regex MsiFile = new(@"^ScreenSaverSettings-(?<v>\d+(\.\d+){1,3})\.msi$", RegexOptions.IgnoreCase);

    public static string DownloadFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenSaverSettings", "Updates");

    public static InstallKind Installed =>
        Installer.FindMsiProductCode() is not null ? InstallKind.Msi
        : Installer.IsInstalled ? InstallKind.Setup
        : InstallKind.NotInstalled;

    /// <summary>The newest release, if it's newer than this app. Throws if GitHub can't be reached.</summary>
    public static async Task<AvailableUpdate?> CheckAsync(CancellationToken cancel = default)
    {
        using var http = CreateClient();
        var checksums = await http.GetStringAsync(LatestChecksums, cancel).ConfigureAwait(false);

        var kind = Installed;
        var wanted = kind == InstallKind.Msi ? MsiFile : SetupFile;
        AvailableUpdate? newest = null;
        foreach (Match line in ChecksumLine.Matches(checksums))
        {
            var name = line.Groups["name"].Value;
            var file = wanted.Match(name);
            if (file.Success && Version.TryParse(file.Groups["v"].Value, out var version)
                && (newest is null || Normalize(version) > Normalize(newest.Version)))
            {
                newest = new AvailableUpdate(version, file.Groups["v"].Value, name, line.Groups["hash"].Value.ToLowerInvariant(), kind);
            }
        }

        var current = Version.Parse(AppInfo.Version);
        return newest is not null && Normalize(newest.Version) > Normalize(current) ? newest : null;
    }

    /// <summary>Downloads the update's installer and checks it against its checksum. Returns where it was saved.</summary>
    public static async Task<string> DownloadAsync(AvailableUpdate update, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        DeleteDownloads();
        Directory.CreateDirectory(DownloadFolder);
        var target = Path.Combine(DownloadFolder, update.FileName);
        var partial = target + ".download";

        string hash;
        using (var http = CreateClient())
        using (var response = await http.GetAsync(
                   $"{DownloadBase}v{update.VersionText}/{Uri.EscapeDataString(update.FileName)}",
                   HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength;
            await using var source = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            await using var file = File.Create(partial);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[128 * 1024];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                sha.AppendData(buffer, 0, read);
                done += read;
                if (total > 0)
                {
                    progress?.Report((double)done / total.Value);
                }
            }

            hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        }

        if (hash != update.Sha256)
        {
            File.Delete(partial);
            throw new InvalidDataException("The download didn't match its checksum, so it wasn't used.");
        }

        File.Move(partial, target, overwrite: true);
        return target;
    }

    /// <summary>
    /// Runs the downloaded installer quietly, a few seconds after this program has closed (it can't replace its
    /// own file while it's running). With <paramref name="reopen"/>, the app opens again afterwards.
    /// </summary>
    public static void StartInstall(string installer, InstallKind kind, bool reopen)
    {
        var system = Environment.SystemDirectory;
        var log = Path.Combine(DownloadFolder, "update.log");
        var install = kind == InstallKind.Msi
            ? $"start \"\" /wait \"{Path.Combine(system, "msiexec.exe")}\" /i \"{installer}\" /qn /norestart /l*v \"{log}\""
            : $"start \"\" /wait \"{installer}\" --install --quiet";
        var then = reopen ? $" & start \"\" \"{Installer.InstalledExe}\"" : string.Empty;

        Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(system, "cmd.exe"),
            Arguments = $"/d /c ping 127.0.0.1 -n 4 >nul & {install}{then}",
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath(),
        })?.Dispose();
    }

    /// <summary>The scheduled check (<c>--update</c>): quietly installs a newer version if there is one.</summary>
    public static async Task RunScheduledAsync()
    {
        var kind = Installed;
        if (!AppSettings.AutoUpdate || kind == InstallKind.NotInstalled || IsAppInUse())
        {
            return;
        }

        var update = await CheckAsync().ConfigureAwait(false);
        if (update is null)
        {
            DeleteDownloads();
            return;
        }

        var installer = await DownloadAsync(update).ConfigureAwait(false);

        // Don't pull the app out from under someone who started using it meanwhile; it's tried again next time.
        if (!IsAppInUse())
        {
            StartInstall(installer, kind, reopen: false);
        }
    }

    /// <summary>
    /// True if the installed app or its screen saver is running in another process, which an update would have to replace.
    /// Copies run from anywhere else (or by other people on the same PC) don't count.
    /// </summary>
    public static bool IsAppInUse()
    {
        var self = Environment.ProcessId;
        foreach (var name in new[] { "ScreenSaverSettings", Path.GetFileNameWithoutExtension(ModernSaverFile.FileName) })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    try
                    {
                        if (process.Id != self && process.MainModule?.FileName is { } file && Installer.IsInInstallFolder(file))
                        {
                            return true;
                        }
                    }
                    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                    {
                        // Someone else's process (or one that just closed): it isn't using this person's copy.
                    }
                }
            }
        }

        return false;
    }

    /// <summary>Removes downloaded installers (they're only needed until they've run).</summary>
    public static void DeleteDownloads()
    {
        if (!Directory.Exists(DownloadFolder))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(DownloadFolder))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still running (an installer that's updating right now); it goes next time.
            }
        }
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"ScreenSaverSettings/{AppInfo.Version}");
        return http;
    }

    /// <summary>"1.3" and "1.3.0" are the same version.</summary>
    private static Version Normalize(Version v) =>
        new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
}
