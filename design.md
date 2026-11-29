# Wallpaper Cycler NG design

## Window and interaction

The main WinUI 3 window has App, Cycling, and Wallpaper menus, a left sidebar, a wallpaper table, and a status bar. A horizontal divider starts halfway down the sidebar. Its visible grab handle resizes the browser and thumbnail panes. A vertical divider adjusts the sidebar and table widths. Scrollable panes support the mouse wheel. Long-running library scans, preview loads, imports, exports, and wallpaper rendering use a busy cursor.

The browser switches between a hierarchical folder tree and a flat category list. Each view has its own sort preference and shows the filter for its current selection. Categories show counts and sort alphabetically or by image count. The folder tree also sorts by category and can start fully expanded. The folder filter shows files directly in the selected folder. Filters affect the visible table while the scheduler uses the full eligible library.

The table exposes file name, category, resolution, orientation, and effective positioning. Its header buttons set the sort order. Extended selection supports bulk changes and the three selection commands. Open, Edit, Open with, and Set wallpaper apply to one selected file. The Wallpaper menu and table context menu share commands. Windows supplies the viewer, editor, or app chooser. The active wallpaper appears in bold, independently of row selection. Highlight current wallpaper selects and scrolls to the current row and clears a conflicting view filter.

The preview shows a thumbnail and metadata, including raw EXIF orientation even when the image is displayed with a different transform. It includes per-image positioning, orientation, and colour controls. The Exclusions window has a separate extended-selection table with file name, folder, and category, a read-only preview below, and a restore command.

## Library

Recursive roots and individually selected files are separate inputs. An individual file's folder appears in the tree even if the rest of that folder was never added. Folder and category eligibility are independent. Categories belong to wallpapers and use a protected Default category when no custom category is assigned. Add-folder scanning offers to assign folder names, with merge and rename choices for collisions. Category removal and folder removal require confirmation. Removing a category offers a replacement for its wallpapers. Removing a folder offers to remove categories that it emptied.

Exclusions are stored by file path and keep image metadata overrides and category assignments available for restoration. They are omitted from browsing and cycling. Removing a folder prunes exclusions for files that leave the library, while files covered by another registered root remain. Folder watchers debounce bursts of changes and update affected image entries. Directory changes and watcher errors can trigger a rescan. Optional folder-change notifications report additions and removals after a watched update. The toast previews the names and opens a dialogue with the full list while the app holds that batch in memory.

Local settings keep preferences, library state, and last-applied positions. The versioned library JSON records roots, folder and category states, wallpaper paths, overrides, individual imports, and exclusions. It references the original image files. An import replaces the current library configuration.

## Scheduling and desktop integration

The core cycle logic tracks successful applications, sequence position, and the next deadline. Sequential cycling follows the table sort. Random cycling picks among eligible entries. Optional category switching rotates through categories and remembers their latest wallpaper per monitor. Previous uses applied history, skipping excluded files. Same-category commands stay within the current category. Start begins a new sequence, Restart resumes the previous position with a new countdown, and Stop disables scheduled changes. Applying a wallpaper manually resets an active interval. Daily schedules use local time and sign-in can be restricted to one successful cycle per local date. The date, time and UTC offset of the latest successful wallpaper selection are saved with the applied wallpaper settings. Logon checks this timestamp across app restarts, logoffs and reboots; a selection already made that local day suppresses another logon cycle. Older settings retain their saved sign-in date as a fallback until the next successful selection. Re-rendering does not count as a new selection. Interval countdowns resume from the persisted last-cycle timestamp on launch, including separate monitor timestamps for independent cycling. Time spent logged off counts towards the interval; an overdue interval cycles after loading. Daily clock schedules continue to use the next configured local time.

Minimise keeps the window on the taskbar. Closing with X hides the window in the tray while the app keeps running. The tray and app menus share cycling actions. Explicit Exit closes the utility. Startup settings independently control starting with Windows, opening in the tray, starting the schedule, sign-in cycling, and delayed re-rendering. Cycle notification and sound settings are in Interface. The folder-change notification switch is in General. The tray menu picks up the effective app theme as it opens and uses system colours in Windows high contrast. The sound preview and cycle feedback play the same WAV files.

## Wallpaper rendering

The app uses the Windows desktop wallpaper interface for placement where applicable. Full height and Full width maintain aspect ratio, crop overflow, and fill exposed areas with the effective background. Tile builds a display-sized bitmap from native-size repeats. Mixed positioning and backgrounds can also use display-sized bitmaps. A primary monitor's Span mode takes precedence over separate images.

The same EXIF and manual rotation transforms drive preview and wallpaper rendering. Image colour overrides take precedence over global manual or automatic defaults. Automatic background uses a sampled image colour, and automatic icon text chooses black or white for contrast. The primary wallpaper supplies the desktop-wide icon text choice. Explorer can override the text colour. Manual default colour pickers are disabled while their corresponding automatic options are enabled.

## Settings and distribution

- **General** covers startup, monitoring, rendering, monitor image selection, and default colours.
- **Scheduling** covers cycle order, intervals, daily times, sign-in, category rotation, and independent timers.
- **Interface** covers theme, font size, tree expansion, notifications, sound, and sound preview.
- **About** centres the app name above the larger Mona Lisa artwork, followed by version, copyright, licence, and library counts. Settings sizes the content to the available window height.

The executable, windows, and tray use a framed Mona Lisa icon. Taskbar and tray sizes use thicker white arrows over the brighter portrait. The setup executable embeds the app icon and the wizard displays matching artwork. Larger sizes use light-grey arrows outlined in white. The application source is GPL-3.0-only. The installer uses a framework-dependent x64 Release publish and checks shared runtime prerequisites before copying the app. The Inno Setup 7 wizard uses a modern dynamic style that follows Windows appearance. It presents the GPL, installs per user, and adds a Start menu shortcut with an optional desktop shortcut. User library settings are stored under Local AppData.

Core behaviour is covered by MSTest. Display geometry, Explorer icon text, system app associations, tray behaviour, notification delivery, and the installation wizard require Windows integration checks.

### Distribution and support details

The installer minimum is Windows build 19045 (Windows 10 22H2), while the application targets the Windows SDK API surface from build 19041. These are configuration targets, not a record of testing every Windows release. The standard distribution is x64. Its prerequisite script checks both the .NET 9 core and Desktop runtimes and a healthy Microsoft Windows App Runtime 1.8 x64 framework registration with package version at least `8000.994.2142.0`. Missing prerequisites lead to Microsoft download pages rather than bundled duplicate runtime installations.

`installer/Build-Installer.ps1` publishes to `shared-publish`, collects third-party licence notices, builds the standard installer and creates a matching source archive under the Release `installer` directory. Its optional `-SetupOutputDirectory` argument changes where Inno Setup writes the executable. It expects the compiler at `C:\Program Files\Inno Setup 7\ISCC.exe`. A separate self-contained publish goes into `publish`; it is not the input to the shared-runtime installer.

Folder-change notifications are enabled through Settings → General → Show notifications for monitored folder changes. Clicking one opens the complete batch while it remains available in the running app. Supported file extensions are `.jpg`, `.jpeg`, `.png`, `.bmp`, `.gif`, `.tif` and `.tiff`. The About tab reports wallpaper, folder, category and exclusion counts. The runtime-generated wallpaper bitmaps are stored beneath `%LOCALAPPDATA%\WallpaperCyclerNG\Rendered`; local preferences and library state use `settings.json` in the parent directory.

On startup, after the initial library scan and any logon cycle, the current wallpaper is selected and scrolled into view using the same action as Highlight current wallpaper. Later folder scans preserve the user's selection.

The tray tooltip shows the app name and the same countdown as the status bar, or Scheduled cycling stopped when no timer is running. For independent monitor timers it shows the earliest upcoming cycle. The tooltip updates on the existing scheduler tick.
