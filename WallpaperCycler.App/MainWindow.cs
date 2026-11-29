using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;
using Microsoft.Windows.AppNotifications;
using WallpaperCycler.Core;
using WinRT.Interop;
using Forms = System.Windows.Forms;
using DrawingImage = System.Drawing.Image;
using XamlImage = Microsoft.UI.Xaml.Controls.Image;

namespace WallpaperCycler.App;

internal sealed partial class MainWindow : Window
{
    private static string AppIconPath => Path.Combine(AppContext.BaseDirectory, "WallpaperCycler-MonaLisa.ico");
    private sealed record Photo(string Path, int Width, int Height, int Depth, long Bytes, string Format, int? ExifOrientation)
    {
        public string Name => System.IO.Path.GetFileName(Path);
        public string Folder => System.IO.Path.GetDirectoryName(Path)!;
    }

    private sealed record Folder(string Path, List<Folder> Children, int ImageCount);

    private readonly string settingsPath;
    private readonly Settings settings;
    private readonly DesktopWallpaper desktop;
    private readonly Forms.NotifyIcon tray;
    private readonly Icon trayIcon;
    private Windows.Media.Playback.MediaPlayer? cycleSoundPlayer;
    private int cycleSoundRequest;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer timer;
    private readonly bool signIn;
    private readonly nint hwnd;
    private readonly Dictionary<string, Cycle> cycles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Grid shell = new();
    private readonly TreeView tree = new();
    private readonly ListView list = new();
    private readonly XamlImage preview = new() { MaxHeight = 180 };
    private readonly TextBlock details = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock countdown = new();
    private readonly TextBlock message = new();
    private readonly ComboBox monitor = new();
    private readonly ComboBox position = new();
    private readonly ComboBox orientation = new();
    private readonly Button remove = new() { Content = "Remove", IsEnabled = false };
    private readonly List<Folder> roots = [];
    private readonly List<Photo> photos = [];
    private readonly Dictionary<string, Photo> byPath = new(StringComparer.OrdinalIgnoreCase);
    private List<string> ordered = [];
    private bool updating;
    private bool exiting;
    private bool scanning;
    private bool signInPending;
    private bool startupHighlightPending = true;
    private int previewRequest;
    private bool notificationsRegistered;
    private Photo? SelectedPhoto => list.SelectedItems.Count == 1 ? (list.SelectedItems[0] as ListViewItem)?.Tag as Photo : null;

    public MainWindow(bool signIn)
    {
        this.signIn = signIn;
        Title = "Wallpaper Cycler NG";
        var iconPath = AppIconPath;
        AppWindow.SetIcon(iconPath);
        trayIcon = new Icon(iconPath, Forms.SystemInformation.SmallIconSize);
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WallpaperCyclerNG");
        var cache = Path.Combine(data, "Rendered");
        Directory.CreateDirectory(cache);
        settingsPath = Path.Combine(data, "settings.json");
        try { settings = Settings.Load(settingsPath); }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            settings = new();
            message.Text = $"Could not load settings. {ex.Message}";
        }
        desktop = new(cache);
        BuildWindow();
        tray = CreateTray();
        timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1);
        timer.Tick += (_, _) => Tick();
        AppWindow.Resize(new(1050, 720));
        hwnd = WindowNative.GetWindowHandle(this);
        AppWindow.Closing += (_, args) =>
        {
            if (!exiting)
            {
                args.Cancel = true;
                AppWindow.Hide();
            }
        };
        Closed += (_, _) =>
        {
            timer.Stop();
            tray.Visible = false;
            tray.ContextMenuStrip?.Dispose();
            tray.Dispose();
            trayIcon.Dispose();
            cycleSoundPlayer?.Dispose();
            StopMonitoring();
            exclusionsWindow?.Close();
            desktop.RestoreIconColour();
            if (notificationsRegistered)
                AppNotificationManager.Default.Unregister();
            Application.Current.Exit();
        };
    }

    public void Start()
    {
        if (!settings.StartInTray)
            Activate();
        else
            AppWindow.Hide();
        signInPending = signIn && settings.ShouldCycleAtSignIn(DateOnly.FromDateTime(DateTime.Today));
        settings.IntervalEnabled = settings.CyclingEnabledAtLaunch();
        ConfigureCycles(resumeSavedInterval: true);
        Run(UpdateDisplayMonitoring);
        timer.Start();
        _ = ScanAsync();
        if (settings.RerenderOnLaunch)
            _ = RerenderAfterStartup();
    }

    private async Task RerenderAfterStartup()
    {
        await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, settings.RerenderDelaySeconds)));
        if (!exiting)
            await RunWallpaperOperation(RenderCurrent);
    }

    private void ShowWindow()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter presenter)
            presenter.Restore();
        Activate();
    }

    private void ExitApp()
    {
        exiting = true;
        Close();
    }

    private Forms.NotifyIcon CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        var darkRenderer = new Forms.ToolStripProfessionalRenderer(new DarkTrayColours()) { RoundedEdges = false };
        var systemRenderer = new Forms.ToolStripSystemRenderer();
        menu.Opening += (_, _) =>
        {
            bool dark = !Forms.SystemInformation.HighContrast && shell.ActualTheme == ElementTheme.Dark;
            menu.Renderer = dark ? darkRenderer : systemRenderer;
            menu.BackColor = dark ? DarkTrayColours.Surface : SystemColors.Menu;
            menu.ForeColor = dark ? Color.WhiteSmoke : SystemColors.MenuText;
        };
        menu.Items.Add("Open", null, (_, _) => ShowWindow());
        menu.Items.Add("Start cycling", null, (_, _) => StartCycling());
        menu.Items.Add("Restart cycling", null, (_, _) => RestartCycling());
        menu.Items.Add("Stop cycling", null, (_, _) => StopCycling());
        menu.Items.Add("Next wallpaper", null, (_, _) => _ = RunWallpaperOperation(() => Advance()));
        menu.Items.Add("Previous wallpaper", null, (_, _) => _ = RunWallpaperOperation(Previous));
        menu.Items.Add("Next in same category", null, (_, _) => _ = RunWallpaperOperation(() => Advance(sameCategory: true)));
        menu.Items.Add("Previous in same category", null, (_, _) => _ = RunWallpaperOperation(PreviousInCategory));
        menu.Items.Add("Re-render current wallpaper", null, (_, _) => _ = RunWallpaperOperation(RenderCurrent));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());
        var icon = new Forms.NotifyIcon { Icon = trayIcon, Text = Title, ContextMenuStrip = menu, Visible = true };
        icon.DoubleClick += (_, _) => ShowWindow();
        return icon;
    }

    private sealed class DarkTrayColours : Forms.ProfessionalColorTable
    {
        public static readonly Color Surface = Color.FromArgb(32, 32, 32);
        private static readonly Color Highlight = Color.FromArgb(59, 59, 59);
        private static readonly Color Outline = Color.FromArgb(80, 80, 80);

        public override Color ToolStripDropDownBackground => Surface;
        public override Color ImageMarginGradientBegin => Surface;
        public override Color ImageMarginGradientMiddle => Surface;
        public override Color ImageMarginGradientEnd => Surface;
        public override Color MenuBorder => Outline;
        public override Color MenuItemBorder => Highlight;
        public override Color MenuItemSelected => Highlight;
        public override Color MenuItemSelectedGradientBegin => Highlight;
        public override Color MenuItemSelectedGradientEnd => Highlight;
        public override Color SeparatorDark => Outline;
        public override Color SeparatorLight => Surface;
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) { message.Text = ex.Message; }
    }

    private bool renderingWallpaper;

    private async Task RunWallpaperOperation(Action action)
    {
        if (exiting || renderingWallpaper)
            return;
        renderingWallpaper = true;
        using var busy = ShowBusyCursor();
        try
        {
            // Give WinUI a frame to show the cursor before desktop rendering starts.
            await Task.Delay(40);
            if (!exiting)
                Run(action);
        }
        finally
        {
            renderingWallpaper = false;
        }
    }

    private void Save() => settings.Save(settingsPath);

    private void ConfigureCycles(bool resumeSavedInterval = false)
    {
        UpdateCyclingButtons();
        Run(() =>
        {
            var displays = desktop.Displays();
            RefreshMonitors(displays);
            foreach (var display in displays)
            {
                if (!cycles.TryGetValue(display.Id, out var cycle))
                {
                    cycles.Add(display.Id, cycle = new(TimeProvider.System, Random.Shared.Next));
                    if (settings.Applied.TryGetValue(display.Id, out var path))
                        cycle.Record(path);
                }
                cycle.Configure(settings.IntervalEnabled, settings.CycleInterval(), settings.DailyTimes);
                if (resumeSavedInterval && (settings.LastMonitorCycles.TryGetValue(display.Id, out var last)
                        ? last : settings.LastCycleAt) is { } lastCycle)
                    cycle.ResumeIntervalFrom(lastCycle);
            }
        });
    }

    private void StartCycling() => _ = RunWallpaperOperation(() => EnableCycling(fromBeginning: true));
    private void RestartCycling() => EnableCycling(fromBeginning: false);

    private void EnableCycling(bool fromBeginning) => Run(() =>
    {
        settings.IntervalEnabled = true;
        ConfigureCycles();
        Save();
        if (fromBeginning)
            Advance(allDisplays: true, fromBeginning: true);
    });

    private void StopCycling() => Run(() =>
    {
        settings.IntervalEnabled = false;
        UpdateCyclingButtons();
        foreach (var cycle in cycles.Values)
            cycle.Stop();
        Save();
    });

    private bool Independent => settings.IndividualImages && settings.IndependentTimers;
    private string? SelectedMonitor => (monitor.SelectedItem as ComboBoxItem)?.Tag as string;

    private void RefreshMonitors(Display[] displays)
    {
        var selected = SelectedMonitor;
        if (monitor.Items.Cast<ComboBoxItem>().Select(item => (string)item.Tag).SequenceEqual(displays.Select(d => d.Id)))
            return;
        monitor.Items.Clear();
        for (int i = 0; i < displays.Length; i++)
        {
            var item = new ComboBoxItem { Content = displays[i].Primary ? "Primary display" : $"Display {i + 1}", Tag = displays[i].Id };
            monitor.Items.Add(item);
            if (displays[i].Id == selected)
                monitor.SelectedItem = item;
        }
        if (monitor.SelectedIndex < 0 && displays.Length > 0)
            monitor.SelectedIndex = 0;
    }

    private Display[] GetDisplays()
    {
        var displays = desktop.Displays();
        RefreshMonitors(displays);
        foreach (var display in displays)
        {
            if (cycles.ContainsKey(display.Id))
                continue;
            var cycle = new Cycle(TimeProvider.System, Random.Shared.Next);
            if (settings.Applied.TryGetValue(display.Id, out var path))
                cycle.Record(path);
            cycle.Configure(settings.IntervalEnabled, settings.CycleInterval(), settings.DailyTimes);
            cycles.Add(display.Id, cycle);
        }
        return displays;
    }

    private bool Spanning(Display[] displays) => displays.Length > 0 &&
        cycles[displays[0].Id].Current is { } path && settings.EffectivePosition(path) == Position.Span;

    private void Tick()
    {
        Run(() =>
        {
            var displays = GetDisplays();
            var active = Spanning(displays) ? displays.Take(1).ToArray() : displays;
            var remaining = active.Select(display => cycles[display.Id].Remaining)
                .Where(value => value.HasValue).Select(value => value!.Value).ToArray();
            UpdateCountdown(remaining);
            if (scanning || !active.Any(display => cycles[display.Id].Due))
                return;
            _ = RunWallpaperOperation(() =>
            {
                if (Independent)
                {
                    foreach (var display in active.Where(display => cycles[display.Id].Due))
                    {
                        if (Spanning(displays) && !display.Primary)
                            continue;
                        Advance(display.Id, automatic: true);
                    }
                }
                else if (active.Any(display => cycles[display.Id].Due))
                    Advance(automatic: true);
            });
        });
    }

    private void UpdateCountdown(TimeSpan[] remaining)
    {
        if (remaining.Length == 0)
            countdown.Text = "Scheduled cycling stopped";
        else
        {
            var rounded = TimeSpan.FromSeconds(Math.Ceiling(remaining.Min().TotalSeconds));
            countdown.Text = $"Next cycle in {(long)rounded.TotalHours:00}:{rounded.Minutes:00}:{rounded.Seconds:00}";
        }
        tray.Text = $"{Title}\n{countdown.Text}";
    }

    private bool Eligible(string path) => byPath.ContainsKey(path) && settings.Eligible(path) && File.Exists(path);

    private bool Advance(string? displayId = null, bool allDisplays = false, bool automatic = false,
        bool sameCategory = false, bool fromBeginning = false)
    {
        var displays = GetDisplays();
        var targetIds = Rendering.Targets(displays.Select(d => d.Id).ToArray(),
            allDisplays ? null : displayId ?? SelectedMonitor, settings.IndividualImages, Independent, Spanning(displays));
        var proposed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var available = ordered.Where(Eligible).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var availableCategories = available.Select(settings.Category).ToArray();
        string? shared = null;
        foreach (var id in targetIds)
        {
            var cycle = cycles[id];
            var currentCategory = cycle.Current is { } current ? settings.Category(current) : null;
            if (sameCategory && currentCategory is null)
                continue;
            string? category = sameCategory ? currentCategory : settings.SwitchCategories && !fromBeginning
                ? Cycle.NextCategory(availableCategories, currentCategory)
                : null;
            bool MatchesCategory(string path) => StringComparer.OrdinalIgnoreCase.Equals(settings.Category(path), category);
            string? savedAnchor = category is null ? null : settings.CategorySelections.GetValueOrDefault(id)?.GetValueOrDefault(category);
            var next = settings.IndividualImages || shared is null
                ? cycle.Next(ordered, available.Contains, settings.Random, fromBeginning, category is null ? null : MatchesCategory,
                    savedAnchor is not null && MatchesCategory(savedAnchor) ? savedAnchor : null)
                : shared;
            if (!settings.IndividualImages)
                shared = next;
            if (next is not null)
                proposed[id] = next;
        }
        try
        {
            if (!Apply(displays, proposed, fromBeginning: fromBeginning))
                return false;
            CycleFeedback(proposed.Values);
            return true;
        }
        finally
        {
            if (automatic)
                foreach (var id in targetIds.Where(id => cycles[id].Due))
                    cycles[id].ResetDeadline();
        }
    }

    private void CycleFeedback(IEnumerable<string> applied)
    {
        if (settings.CycleSound)
            _ = PlayCycleSound();
        if (!settings.CycleNotification)
            return;
        ShowNotification("Wallpaper changed", string.Join(", ", applied.Select(Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase)));
    }

    private void ShowNotification(string title, string body, string? folderChangeId = null)
    {
        try
        {
            if (!notificationsRegistered)
            {
                AppNotificationManager.Default.NotificationInvoked += (sender, args) =>
                {
                    args.Arguments.TryGetValue("folderChange", out string? id);
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        ShowWindow();
                        if (id is not null)
                            _ = ShowFolderChangeDetails(id);
                    });
                };
                AppNotificationManager.Default.Register();
                notificationsRegistered = true;
            }
            var builder = new Microsoft.Windows.AppNotifications.Builder.AppNotificationBuilder()
                .AddText(title).AddText(body);
            if (folderChangeId is not null)
                builder.AddArgument("folderChange", folderChangeId);
            AppNotificationManager.Default.Show(builder.MuteAudio().BuildNotification());
        }
        catch (Exception ex)
        {
            message.Text = $"Could not show notification. {ex.Message}";
        }
    }

    private async Task PlayCycleSound()
    {
        int request = ++cycleSoundRequest;
        try
        {
            var player = await CycleSoundPlayback.CreatePlayerAsync(settings.SelectedCycleSound, settings.CycleSoundPath);
            if (request != cycleSoundRequest || exiting || !settings.CycleSound)
            {
                player.Dispose();
                return;
            }
            cycleSoundPlayer?.Dispose();
            cycleSoundPlayer = player;
            player.MediaFailed += (_, args) => DispatcherQueue.TryEnqueue(() =>
            {
                if (!exiting && request == cycleSoundRequest)
                    message.Text = $"Could not play cycle sound. {args.ErrorMessage}";
            });
            player.Play();
        }
        catch (Exception ex)
        {
            if (!exiting && request == cycleSoundRequest)
                message.Text = $"Could not play cycle sound. {ex.Message}";
        }
    }

    private void Previous() => GoPrevious(sameCategory: false);
    private void PreviousInCategory() => GoPrevious(sameCategory: true);

    private void GoPrevious(bool sameCategory)
    {
        var displays = GetDisplays();
        var targets = Rendering.Targets(displays.Select(d => d.Id).ToArray(), SelectedMonitor,
            settings.IndividualImages, Independent, Spanning(displays));
        var proposed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in targets)
        {
            var cycle = cycles[id];
            if (cycle.Current is not { } current)
                continue;
            string category = settings.Category(current);
            var path = cycle.FindPrevious(path => !settings.ExcludedWallpapers.Contains(path) && File.Exists(path) &&
                (!sameCategory || StringComparer.OrdinalIgnoreCase.Equals(settings.Category(path), category)));
            if (path is not null && File.Exists(path))
                proposed[id] = path;
        }
        if (Apply(displays, proposed, previous: true))
            CycleFeedback(proposed.Values);
    }

    private void SetPhoto(Photo photo)
    {
        if (settings.ExcludedWallpapers.Contains(photo.Path))
            return;
        var displays = GetDisplays();
        if (Spanning(displays) && settings.IndividualImages && SelectedMonitor != displays[0].Id)
        {
            message.Text = "The primary wallpaper spans all displays. Select the primary display to change it.";
            return;
        }
        var targets = settings.IndividualImages && SelectedMonitor is { } id
            ? displays.Where(display => display.Id == id)
            : displays.AsEnumerable();
        Apply(displays, targets.ToDictionary(display => display.Id, _ => photo.Path));
    }

    private Dictionary<string, string> CurrentPaths(Display[] displays) => displays
        .Where(display => cycles[display.Id].Current is { } path && File.Exists(path))
        .ToDictionary(display => display.Id, display => cycles[display.Id].Current!);

    private bool Apply(Display[] displays, Dictionary<string, string> proposed, bool previous = false, bool fromBeginning = false)
    {
        if (proposed.Count == 0)
        {
            message.Text = previous ? "No previous wallpaper is available." : "No eligible wallpapers are available.";
            return false;
        }
        var paths = CurrentPaths(displays);
        var primaryId = displays[0].Id;
        if (settings.IndividualImages && proposed.TryGetValue(primaryId, out var primaryPath) &&
            settings.EffectivePosition(primaryPath) == Position.Span)
        {
            proposed.Clear();
            proposed.Add(primaryId, primaryPath);
        }
        foreach (var (id, path) in proposed)
            paths[id] = path;
        desktop.Apply(displays, paths, settings);
        foreach (var (id, path) in proposed)
        {
            if (previous)
                cycles[id].RecordPrevious(path);
            else
                cycles[id].Record(path);
            if (fromBeginning)
                cycles[id].MarkSequenceStart();
            settings.Applied[id] = path;
            if (!settings.CategorySelections.TryGetValue(id, out var selections))
                settings.CategorySelections[id] = selections = new(StringComparer.OrdinalIgnoreCase);
            if (fromBeginning)
                selections.Clear();
            selections[settings.Category(path)] = path;
        }
        if (!Independent)
            foreach (var display in displays)
                cycles[display.Id].ResetDeadline();
        settings.LastCycleAt = DateTimeOffset.Now;
        foreach (var display in displays.Where(display => !Independent || proposed.ContainsKey(display.Id)))
            settings.LastMonitorCycles[display.Id] = settings.LastCycleAt.Value;
        Save();
        message.Text = "";
        RefreshBold(displays);
        return true;
    }

    private void RenderCurrent()
    {
        var displays = GetDisplays();
        var paths = CurrentPaths(displays);
        if (paths.Count == 0)
        {
            message.Text = "No current wallpaper from the library.";
            return;
        }
        desktop.Apply(displays, paths, settings);
        RefreshBold(displays);
        message.Text = "";
    }

    private static void RegisterStartup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (enabled)
            key.SetValue("WallpaperCyclerNG", $"\"{Environment.ProcessPath}\" --sign-in");
        else
            key.DeleteValue("WallpaperCyclerNG", throwOnMissingValue: false);
    }

    private Task? activeScan;

    private Task ScanAsync(bool fromWatcher = false) => activeScan is { IsCompleted: false } pending
        ? pending
        : activeScan = ScanFoldersAsync(fromWatcher);

    private async Task ScanFoldersAsync(bool fromWatcher)
    {
        using var busy = ShowBusyCursor();
        scanning = true;
        var paths = settings.Roots.ToArray();
        var standalone = settings.StandaloneWallpapers.ToArray();
        var excluded = settings.ExcludedWallpapers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        message.Text = "Scanning folders…";
        try
        {
            Run(SyncFolderWatchers);
            var result = await Task.Run(() =>
            {
                var images = new Dictionary<string, Photo>(StringComparer.OrdinalIgnoreCase);
                var folders = paths.Select(path => ReadFolder(path, images, excluded)).ToList();
                var scannedFolders = folders.SelectMany(FolderPaths).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var group in standalone.GroupBy(path => Path.GetDirectoryName(path)!, StringComparer.OrdinalIgnoreCase))
                {
                    int count = 0;
                    foreach (var path in group)
                    {
                        if (excluded.Contains(path) || images.ContainsKey(path))
                            continue;
                        if (ReadPhoto(new FileInfo(path)) is { } photo)
                        {
                            images[path] = photo;
                            count++;
                        }
                    }
                    if (!scannedFolders.Contains(group.Key))
                        folders.Add(new(group.Key, [], count));
                }
                return (folders, images);
            });
            if (exiting || !paths.SequenceEqual(settings.Roots) || !settings.StandaloneWallpapers.SetEquals(standalone) ||
                !settings.ExcludedWallpapers.SetEquals(excluded))
                return;
            var changes = fromWatcher && settings.FolderChangeNotifications
                ? FolderChanges.Compare(byPath.Keys, result.images.Keys) : null;
            roots.Clear();
            roots.AddRange(result.folders);
            photos.Clear();
            photos.AddRange(result.images.Values);
            byPath.Clear();
            foreach (var (path, photo) in result.images)
                byPath[path] = photo;
            if (settings.CategoryModelVersion == 0)
            {
                settings.MigrateCategories(byPath.Keys);
                Save();
            }
            RefreshTable();
            RefreshTree();
            message.Text = "";
            if (changes is not null)
                NotifyFolderChanges(changes);
            if (signInPending)
            {
                signInPending = false;
                Run(() =>
                {
                    Advance(allDisplays: true);
                });
            }
            if (startupHighlightPending)
            {
                startupHighlightPending = false;
                if (CurrentWallpaperForSelection() is { } current && byPath.ContainsKey(current))
                    HighlightCurrentWallpaper();
            }
        }
        catch (Exception ex) { message.Text = ex.Message; }
        finally
        {
            scanning = false;
            if (!paths.SequenceEqual(settings.Roots) || !settings.StandaloneWallpapers.SetEquals(standalone) ||
                !settings.ExcludedWallpapers.SetEquals(excluded))
                DispatcherQueue.TryEnqueue(() => _ = ScanAsync());
        }
    }

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff" };

    private static Folder ReadFolder(string path, Dictionary<string, Photo> images, IReadOnlySet<string> excluded)
    {
        var children = new List<Folder>();
        int count = 0;
        try
        {
            foreach (var file in new DirectoryInfo(path).EnumerateFiles())
            {
                if (!ImageExtensions.Contains(file.Extension) || excluded.Contains(file.FullName))
                    continue;
                if (ReadPhoto(file) is { } photo)
                {
                    images[file.FullName] = photo;
                    count++;
                }
            }
            foreach (var child in new DirectoryInfo(path).EnumerateDirectories())
            {
                if ((child.Attributes & FileAttributes.ReparsePoint) != 0)
                    continue;
                var folder = ReadFolder(child.FullName, images, excluded);
                children.Add(folder);
                count += folder.ImageCount;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return new(path, children, count);
    }

    private static Photo? ReadPhoto(FileInfo file)
    {
        try
        {
            if (!file.Exists)
                return null;
            using var bitmap = DrawingImage.FromFile(file.FullName);
            return new(file.FullName, bitmap.Width, bitmap.Height,
                DrawingImage.GetPixelFormatSize(bitmap.PixelFormat), file.Length, bitmap.RawFormat.ToString(),
                DesktopWallpaper.ExifOrientation(bitmap));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or OutOfMemoryException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
