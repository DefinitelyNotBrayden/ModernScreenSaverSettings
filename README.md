# Screen Saver Settings

A modern, Windows 11-style replacement for the classic Windows **Screen Saver Settings** window.

Made with ❤️ by Brayden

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
    shows on screen.
- **Made for more than one screen.** The screen saver fills every screen, and you choose where the time shows:
  on all of them, only the main one, or one particular screen.
- **Add any screen saver file** (`.scr`) from anywhere on your PC. The classic window only lists ones in the Windows folder.
- **Fits in on Windows 11.** Fluent design with the Mica background, light and dark mode, and your accent color.
- **Live preview.** The selected screen saver plays inside the little monitor, just like the classic window.
- **Modern option pages** for the built-in **3D Text** and **Photos** screen savers, replacing their old dialogs.
- **Same settings as Windows.** It reads and writes the exact settings the classic window uses, so the two always agree.
- **Easy to install and remove.** It installs just for you with no admin rights, appears in Start, and updates the right-click
  **Configure** / **Install** options on screen saver files. Remove it any time from **Settings › Apps**.

| Modern Screen Saver options | 3D Text options |
| --- | --- |
| ![Modern Screen Saver options](docs/modern-screen-saver.png) | ![3D Text options](docs/3d-text-options.png) |

![The Modern Screen Saver styles](docs/styles.png)

![The designer for the Custom style](docs/designer.png)

## Install

1. Get **Screen Saver Settings Setup.exe**, either from the [Releases](../../releases) page once one is published,
   or by building it yourself (see below).
2. Run it and click **Install**.
   If Windows shows "Windows protected your PC", click **More info → Run anyway** (the app isn't code-signed).
3. Search **"screen saver"** in Start to open it.

The "Screen saver" link inside Windows Settings still opens the classic window. Windows protects that link, and changing it
would mean editing system files. The classic window also doesn't list the Modern Screen Saver, because it only looks in the
Windows folder. Pick it in Screen Saver Settings instead.

## Build it yourself

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows 10 or 11.

```powershell
# Run the app
dotnet run --project ScreenSaverSettings

# Build the one-file installer -> dist\Screen Saver Settings Setup.exe
.\build-setup.ps1
```

To release an update, raise `<Version>` in `ScreenSaverSettings/ScreenSaverSettings.csproj`, run `build-setup.ps1`,
and attach the new Setup file to a new GitHub release. Running the new Setup updates an existing install.

## Command line

| Switch | What it does |
| --- | --- |
| *(none)* | Opens Screen Saver Settings |
| `--install` | Opens Setup (a file named `...Setup.exe` does this automatically) |
| `--uninstall` | Opens the uninstaller |
| `--quiet` | With `--install` or `--uninstall`: no windows, for scripts and IT admins |
| `--options <file.scr>` | Opens that screen saver's options |
| `--select <file.scr>` | Opens Screen Saver Settings with that screen saver picked |
| `--designer` | Opens the designer for the Modern Screen Saver's Custom style |
| `/s`, `/p <window>`, `/c` | The standard screen saver switches, used when Windows runs `ModernScreenSaver.scr` |

## Built with

.NET 8 WPF and [WPF-UI](https://github.com/lepoco/wpfui).
