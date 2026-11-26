# Wallpaper Cycler NG implementation plan

This records the original implementation scope and test targets. The [README](README.md) and [design document](design.md) describe the current release, including later requirements.

## Platform and delivery

Build a C# desktop utility with WinUI 3 and the Windows App SDK. Target Windows 10 22H2 (build family 19045), Windows 11 25H2 (this machine is on build 26200.9711), and Windows 11 26H2 (build family 26300). Windows 10 22H2 is the final Windows 10 feature release. Treat these as application compatibility and test targets, with Windows 10 servicing availability governed by Microsoft's lifecycle.

- [Windows 10 release information](https://learn.microsoft.com/en-us/windows/release-health/release-information)
- [Windows 11 release information](https://learn.microsoft.com/en-us/windows/release-health/windows11-release-information)
- [WinUI 3 platform requirements](https://learn.microsoft.com/windows/apps/winui)

## Library and main window

- Build a resizable window with a left sidebar, a wallpaper table, and a status bar. The upper half of the sidebar switches between a hierarchical folder tree and a flat category list. Place **Add** and **Remove** above the folder tree. **Add** opens the standard Windows folder picker. The category filter limits the displayed wallpaper rows to the selected category. Start the preview and details halfway down the sidebar and allow dragging the divider.
- Include descendants recursively. Each folder can be enabled or disabled independently through its context menu. Assign categories to individual wallpapers. Newly imported wallpapers use Default unless the user selects matching folder names during import. Create or reuse categories for the selected names and assign them to imported wallpapers directly in those folders. Manage categories from the App menu. Removing a category offers to move its wallpapers to another category, with Default preselected. Automatic selection requires both the image's folder and category to be enabled.
- Sort folders by name A–Z by default. Offer name Z–A, category, and image count.
- Show **File name**, **Category**, **Resolution**, **Orientation**, and **Positioning** in the wallpaper table. Bold the currently applied wallpaper independently of the selected row. The selected row drives the thumbnail and its file name, size in KiB, image dimensions, bit depth, and format. Allow dragging both pane dividers, and scroll the preview controls when space is limited.
- Put per-image positioning and orientation controls below the thumbnail. Support Light, Dark, and Follow system themes and adjustable UI font size.

## Cycling, history, and tray

- Support scheduled cycling and cycling at Windows sign-in together. Use an interval in seconds, minutes, hours, or days, or one or more daily local times in 24-hour format. Allow restricting sign-in cycling to one successful change per local date. Show the time remaining until the next scheduled cycle in the status bar.
- Provide **Start cycling**, **Restart cycling**, **Stop cycling**, **Next wallpaper**, **Previous wallpaper**, **Next in same category**, **Previous in same category**, and **Re-render current wallpaper** in the main window and the tray menu. Start begins a new sequence. Restart resumes the current position with a fresh countdown. Optionally rotate through enabled categories that have eligible wallpapers. Notifications and sound can each be enabled independently.
- In random mode, **Next** selects randomly from eligible images. In sequential mode, **Next** follows the wallpaper table's current sort order and advances to the next eligible image. In both modes, **Previous** returns to the last image actually applied.
- Double-clicking an image or choosing **Set wallpaper** in the row context menu applies that image. On a successful double-click, reset the configured interval while preserving whether cycling is running or stopped. With a one-day interval and cycling active, the countdown starts again at 24 hours.
- Minimise keeps the window on the taskbar. Clicking **X** hides the window to the tray. **Exit** in either the app menu or tray menu quits. Provide settings for **Start with Windows** and for opening in the tray or with the main window visible.

## Wallpaper rendering and displays

- Store an app-wide default positioning mode and a persistent choice for each image. An image set to **Default** follows the current app setting. A specific per-image mode overrides it.
- Preserve standard Windows behaviour for Centre, Tile, Stretch, Fit, Fill, and Span. Implement Full height and Full width by scaling the named dimension to the screen size while preserving aspect ratio, cropping overflow at the screen boundaries, and filling exposed space with the configured background colour.
- New images start at **None**, which displays the image as stored and ignores EXIF Orientation. **EXIF** uses the embedded tag. Manual rotations of 90° clockwise, 90° anticlockwise, and 180° apply to the orientation currently displayed, including any EXIF correction and earlier manual rotation. Use the same orientation for the preview and wallpaper.
- Support choosing an image per monitor. By default, monitors cycle together. In **Same image** mode, a cycle applies one image to all monitors. In **Individual images** mode, synchronized cycling selects an image for each monitor at the same cycle time. Offer independent cycling for individual images. A primary-monitor image set to **Span** takes precedence and covers all displays.

## Implementation and verification

1. Create the C# solution and unit test project together. Keep category rules, selection, history, scheduling, positioning calculations, and orientation transforms separate from WinUI and Windows shell calls. Use controllable time and random selection in tests.
2. Implement library scanning, individual wallpaper categories, independent folder enablement, sorting, and persistence. Test category import, migration, eligibility, removal, and per-image positioning round trips.
3. Implement cycle triggers, countdown, selection order, and applied history. Add unit tests for random eligibility, sequential traversal in table order, Previous in both modes, sign-in and interval cycling enabled together, the 24-hour reset, and applying an image while cycling is stopped.
4. Implement image transforms and monitor selection. Add unit tests for EXIF versus None, rotation from the displayed orientation, full-height and full-width crop and background calculations, shared and individual selections, synchronized and independent timing, and primary-monitor Span precedence.
5. Connect the WinUI window, native folder picker, wallpaper integration, tray, and sign-in startup. Run the unit suite throughout implementation. Smoke-test the desktop integration on Windows 10 22H2 and Windows 11 25H2 and 26H2. Check startup, tray controls, close and exit behavior, wallpaper application and re-rendering, themes, and resizing. Validate actual per-monitor application and Span on a multi-display setup when available.

## Build and test

Use the .NET 9 SDK on Windows for the current x64 build. Restore packages from NuGet, build the solution, and run the MSTest project from the workspace.

```powershell
dotnet build WallpaperCycler.sln
dotnet test WallpaperCycler.Tests
```

The executable is under `WallpaperCycler.App\bin\Debug\net9.0-windows10.0.19041.0\win-x64` for Debug, or the corresponding `bin\Release` folder for a Release build.
