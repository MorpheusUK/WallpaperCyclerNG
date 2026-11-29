# Wallpaper Cycler NG

A Windows desktop wallpaper manager for your own image collection. Organise wallpapers into categories, choose how they appear on your displays, and change them manually or on a schedule. Wallpaper Cycler NG runs in the system tray so you can control it without keeping the main window open.

Written in C# with WinUI 3. Licensed under **GNU GPL v3.0 only**.

## Features

### Organise your collection

- Add folders and their subfolders, or select individual image files.
- Browse a folder tree or a category list, with sorting, image counts and filters.
- Create, rename and enable or disable categories independently of folders. Subfolders can stay enabled when their parent is disabled.
- Optionally create categories from folder names during import, renaming or merging duplicate names.
- Monitor folders for additions and removals automatically, with optional notifications listing the changes.
- Exclude images from browsing and cycling without deleting the originals, and restore them later.

Supported image formats: **JPEG, PNG, BMP, GIF and TIFF**.

### Choose how wallpapers look

- Use Centre, Tile, Stretch, Fit, Fill, Span, Full height or Full width positioning.
- Keep aspect ratio with Full height and Full width; overflow is cropped and empty space uses the chosen background colour.
- Set positioning and colours globally or override them for individual wallpapers.
- Use EXIF orientation or manual rotation, with matching previews.
- Calculate a background colour from the image and optionally choose contrasting desktop icon text. Windows Explorer may override the icon text colour.
- Show the same wallpaper on every monitor or choose separate images, with synchronised or independent cycling.
- Re-render on demand, after a configurable startup delay, or when display settings change.

### Cycle your way

- Choose random images or follow the wallpaper table's sort order.
- Cycle at intervals in seconds, minutes, hours or days, or at specific daily times using a 24-hour clock.
- Cycle at Windows logon, optionally only once per local calendar day.
- Resume interval countdowns from the saved last-cycle time after restarting, including time spent logged off.
- Optionally switch categories each cycle, remembering the latest selection in each category.
- Use Next, Previous, and Next/Previous in the same category from the window or tray menu.
- Enable optional notifications and a built-in or custom WAV sound, with sound preview.

### Browse and manage images

- View a sortable table of file names, categories, resolutions, orientations and positioning modes.
- Preview images with file size in KiB, dimensions, bit depth, format and EXIF orientation.
- Select multiple wallpapers and change their category, orientation or positioning together.
- Use Select all, Deselect all and Invert selection.
- Open or edit images with Windows applications, or choose an application with Open with.
- Find the current wallpaper with Highlight current wallpaper. Startup also selects and scrolls to it when it is in the library.
- Save and load library configurations as JSON.

### Make it comfortable

- Light, Dark and Follow system themes, including the tray menu, plus Windows high contrast support in the tray menu.
- Adjustable text size, a resizable window and draggable pane dividers.
- Optional startup with Windows and startup hidden in the tray.
- Minimise to the taskbar; use the close button to hide in the tray. Choose Exit to quit.

## Requirements and installation

The installer targets **Windows 10 22H2 or Windows 11, x64**. Builds for other operating systems are not provided.

The standard installer uses shared prerequisites:

- .NET 9 Desktop Runtime, x64.
- Windows App Runtime 1.8, x64, meeting the version checked by setup.

Run `WallpaperCyclerNG-1.0.1-x64-SharedRuntime-Setup.exe` from the distribution you downloaded. Setup installs for the current user and reuses installed prerequisites. If one is missing, setup offers the relevant Microsoft download page; install it and run setup again.

You do not need the .NET SDK or Inno Setup to use the app. They are needed only to build it.

## Getting started

1. Launch Wallpaper Cycler NG and use **Add** above the folder browser to select an image folder. Choose whether to create categories from its folder names.
2. Select a wallpaper to preview it. Double-click a single row to apply it immediately.
3. Open Settings to choose default positioning, a cycling schedule and startup preferences.
4. Use the cycling controls in the window or tray menu. **Start** begins a new sequence from the beginning, **Restart** resumes the sequence from its previous position with a fresh countdown, and **Stop** stops scheduled cycling.

Applying a wallpaper manually resets an active interval without changing whether cycling is running. The status bar and tray icon tooltip show the remaining time. An interval that expires while the app is closed is due when the library finishes loading on the next launch. The once-per-day logon option controls logon changes; interval and daily-time schedules can also operate independently.

## Settings and backups

Local preferences and library state are stored in:

```text
%LOCALAPPDATA%\WallpaperCyclerNG\settings.json
```

Use the App menu's save and load options to transfer a library configuration as JSON. It includes folders, categories, enabled states, wallpapers, exclusions and image overrides. **The JSON references your image files; it does not contain or back up the images.** Loading a configuration replaces the current library configuration, so save it first if you want to keep it.

## Build from source

Build on Windows with the **.NET 9 SDK**. The application targets x64 and uses WinUI 3 through the Windows App SDK. NuGet dependencies are restored during the build.

From the repository root in PowerShell:

```powershell
dotnet build WallpaperCycler.sln -c Release
dotnet test WallpaperCycler.Tests/WallpaperCycler.Tests.csproj -c Release
```

To publish an app with its runtimes included:

```powershell
dotnet publish WallpaperCycler.App/WallpaperCycler.App.csproj -c Release -r win-x64 --self-contained true
```

The resulting application is in:

```text
WallpaperCycler.App\bin\Release\net9.0-windows10.0.19041.0\win-x64\publish\
```

Keep the published files together when running or distributing that build.

### Build the installer

Install **Inno Setup 7** at `C:\Program Files\Inno Setup 7`, then run:

```powershell
& './installer/Build-Installer.ps1'
```

The script creates a separate publish that uses shared runtimes, builds the installer with the app icon, collects dependency licence notices and packages the source. Outputs are under:

```text
WallpaperCycler.App\bin\Release\net9.0-windows10.0.19041.0\win-x64\shared-publish\
WallpaperCycler.App\bin\Release\net9.0-windows10.0.19041.0\win-x64\installer\
```

Distribute the matching source archive alongside the installer and retain the licence notices. See [design.md](design.md) for implementation details, UI decisions and Windows integration checks. Core behaviour is covered by MSTest; desktop integration also needs testing on Windows.

## Licence and disclaimer

Copyright © 2026 MorpheusUK.

Wallpaper Cycler NG is free software licensed under the **GNU General Public License, version 3 only** (`GPL-3.0-only`). You may use, modify and redistribute it under the terms of that licence. See [LICENSE](LICENSE) for the complete terms. Microsoft and other third-party dependencies have their own licence terms.

The program is provided **without any warranty**, including the implied warranties of merchantability or fitness for a particular purpose, to the extent permitted by applicable law. The limitation of liability is set out in sections 15–17 of the GPL v3; those licence terms govern. Keep backups of your images and configurations.
