<div align="center">

<img src="ScreenSaverSettings/Assets/app-64.png" width="80" alt="" />

# Screen Saver Settings

**A modern, Windows 11-style replacement for the classic Windows Screen Saver Settings window,
with a brand-new screen saver you can design yourself.**

[![Latest release](https://img.shields.io/github/v/release/DefinitelyNotBrayden/ModernScreenSaverSettings?label=latest&color=6E56CF)](../../releases/latest)
[![Downloads](https://img.shields.io/github/downloads/DefinitelyNotBrayden/ModernScreenSaverSettings/total?color=2F80ED)](../../releases)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows)
![.NET 8](https://img.shields.io/badge/.NET-8-512BD4)

### [⬇️ Download the latest version](../../releases/latest)

Made with ❤️ by Brayden

</div>

![Screen Saver Settings](docs/main.png)

## Features

- **A brand-new Modern Screen Saver** with five styles:
  - **Aurora**: soft glows of color drifting across the screen, in four color themes.
  - **Clock**: a big, clear clock and date over a blurred copy of your wallpaper. It glides around slowly so nothing burns in.
  - **Photos**: your pictures with a slow zoom and pan, smooth crossfades, the right way up even if your phone saved them sideways,
    and optional captions from the file names.
  - **Messages**: your own messages, optionally mixed with "Did you know?" facts.
  - **Custom**: design your own screen in a what-you-see-is-what-you-get **designer**. Drag in text, the time, the date,
    pictures and shapes, then pick fonts, colors, sizes and a background. What you see in the designer is exactly what
    shows on screen. With more than one screen, design each screen and pick which screen each thing shows on.
- **Made for more than one screen.** The screen saver fills every screen, and you choose where the time and messages
  show: on all of them, only the main one, or one particular screen.
- **Add any screen saver file** (`.scr`) from anywhere on your PC. The classic window only lists ones in the Windows folder.
- **Fits in on Windows 11.** Fluent design with the Mica background, light and dark mode, and your accent color.
- **Live preview.** The selected screen saver plays inside the little monitor, just like the classic window.
- **Modern option pages** for the built-in **3D Text** and **Photos** screen savers, replacing their old dialogs.
- **Same settings as Windows.** It reads and writes the exact settings the classic window uses, so the two always agree.
- **Keeps itself up to date.** New versions published here install automatically in the background (you can turn this off).
- **Easy to install and remove.** It installs just for you with no admin rights, appears in Start, and updates the right-click
  **Configure** / **Install** options on screen saver files. Remove it any time from **Settings › Apps**.

| Modern Screen Saver options | 3D Text options |
| --- | --- |
| ![Modern Screen Saver options](docs/modern-screen-saver.png) | ![3D Text options](docs/3d-text-options.png) |

![The Modern Screen Saver styles](docs/styles.png)

![The designer for the Custom style](docs/designer.png)

## Install

Go to the [latest release](../../releases/latest) and download **one** of these:

| File | Best for |
| --- | --- |
| `ScreenSaverSettings-Setup-<version>.exe` | **Most people.** Double-click it and click **Install**. |
| `ScreenSaverSettings-<version>.msi` | IT admins, scripts and anyone who prefers a Windows Installer package. |

Both install the same app, just for you, with no admin rights. Afterwards, search **"screen saver"** in Start to open it.

If Windows shows "Windows protected your PC", click **More info → Run anyway**. The app isn't code-signed, which costs
money every year. `SHA256SUMS.txt` in each release lists the files' checksums if you'd like to check your download.

To install the .msi without any windows:

```powershell
msiexec /i ScreenSaverSettings-<version>.msi /qn
```

The "Screen saver" link inside Windows Settings still opens the classic window. Windows protects that link, and changing it
would mean editing system files. The classic window also doesn't list the Modern Screen Saver, because it only looks in the
Windows folder. Pick it in Screen Saver Settings instead.

## Updates

Once installed, the app keeps itself up to date. It checks this page's latest release once a day (and a little while after
you sign in), and if there's a newer version it downloads the right installer, checks it against the release's
`SHA256SUMS.txt`, and installs it quietly. It never updates while the screen saver or the app is open. When you open the
app it also checks, and shows **Update now** if a new version is out.

To turn automatic updates off, open Screen Saver Settings and switch off **Updates › Install updates automatically**.
For many PCs at once, set the DWORD `AutoUpdate` to `0` under `HKEY_CURRENT_USER\Software\ScreenSaverSettings`.

## Build it yourself

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows 10 or 11.

```powershell
# Run the app
dotnet run --project ScreenSaverSettings

# Build both installers and their checksums into dist\
.\build-setup.ps1
```

The .msi is made with the [WiX Toolset](https://wixtoolset.org), which `dotnet` downloads on the first build.

### Releasing an update

1. Raise `<Version>` in `ScreenSaverSettings/ScreenSaverSettings.csproj` and run `build-setup.ps1`.
2. Create a GitHub release tagged `v<version>` (for example `v1.3.0`) and attach **all three** files from `dist\`:
   the Setup .exe, the .msi and `SHA256SUMS.txt`.

Installed copies find the new release by its `SHA256SUMS.txt`, so leave the file names as the build script makes them.

## Command line

| Switch | What it does |
| --- | --- |
| *(none)* | Opens Screen Saver Settings |
| `--install` | Opens Setup (a file named `...Setup.exe` does this automatically) |
| `--uninstall` | Opens the uninstaller (for an .msi install, Windows Installer's) |
| `--quiet` | With `--install` or `--uninstall`: no windows, for scripts and IT admins |
| `--update` | Installs a newer version from GitHub if there is one (what the daily check runs) |
| `--options <file.scr>` | Opens that screen saver's options |
| `--select <file.scr>` | Opens Screen Saver Settings with that screen saver picked |
| `--designer` | Opens the designer for the Modern Screen Saver's Custom style |
| `/s`, `/p <window>`, `/c` | The standard screen saver switches, used when Windows runs `ModernScreenSaver.scr` |

## Built with

.NET 8 WPF, [WPF-UI](https://github.com/lepoco/wpfui) and the [WiX Toolset](https://wixtoolset.org).
