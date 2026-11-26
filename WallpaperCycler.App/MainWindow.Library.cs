using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;
using Microsoft.Windows.Storage.Pickers;
using WallpaperCycler.Core;

namespace WallpaperCycler.App;

internal sealed partial class MainWindow
{
    private readonly Dictionary<string, FileSystemWatcher[]> folderWatchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FileSystemWatcher> rootParentWatchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly object watchLock = new();
    private readonly HashSet<string> changedImages = new(StringComparer.OrdinalIgnoreCase);
    private Timer? watchDebounce;
    private bool folderRescanNeeded;
    private bool updatingWatchedFiles;
    private DispatcherQueueTimer? displayDebounce;
    private readonly Dictionary<string, FolderChanges> recentFolderChanges = new();

    private void NotifyFolderChanges(FolderChanges changes)
    {
        if (!settings.WatchFolders || !settings.FolderChangeNotifications ||
            changes.Added.Length + changes.Removed.Length == 0)
            return;
        string id = Guid.NewGuid().ToString("N");
        if (recentFolderChanges.Count >= 32)
            recentFolderChanges.Remove(recentFolderChanges.Keys.First());
        recentFolderChanges.Add(id, changes);
        static string Summary(string label, string[] paths) => paths.Length == 0 ? "" :
            label + " " + string.Join(", ", paths.Take(2).Select(Path.GetFileName)) +
            (paths.Length > 2 ? $" (+{paths.Length - 2:N0} more)" : "");
        string body = string.Join("\n", new[] { Summary("Added", changes.Added), Summary("Removed", changes.Removed) }
            .Where(line => line.Length > 0));
        ShowNotification($"{changes.Added.Length:N0} added, {changes.Removed.Length:N0} removed", body, id);
    }

    private async Task ShowFolderChangeDetails(string id)
    {
        if (!recentFolderChanges.TryGetValue(id, out var changes))
            return;
        var content = new TextBlock
        {
            Text = $"Added ({changes.Added.Length:N0})\n" + string.Join("\n", changes.Added) +
                $"\n\nRemoved ({changes.Removed.Length:N0})\n" + string.Join("\n", changes.Removed),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        };
        try
        {
            await Dialog("Monitored folder changes", new ScrollViewer { Content = content, MaxHeight = 440 },
                primaryButtonText: "Done");
        }
        catch (Exception ex) { message.Text = ex.Message; }
    }

    private static IEnumerable<string> FolderPaths(Folder folder) =>
        folder.Children.SelectMany(FolderPaths).Prepend(folder.Path);

    private async Task<string[]> PickWallpaperFiles()
    {
        var picker = new FileOpenPicker(AppWindow.Id);
        foreach (var extension in ImageExtensions.Order(StringComparer.OrdinalIgnoreCase))
            picker.FileTypeFilter.Add(extension);
        var files = await picker.PickMultipleFilesAsync();
        return files?.Select(file => Path.GetFullPath(file.Path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? [];
    }

    private async Task AddCategoryWallpapers()
    {
        if (SelectedCategory is not { } category)
            return;
        var files = await PickWallpaperFiles();
        if (files.Length == 0)
            return;
        if (activeScan is { IsCompleted: false } pending)
            await pending;
        using var busy = ShowBusyCursor();
        foreach (var path in files)
        {
            settings.ExcludedWallpapers.Remove(path);
            if (!settings.Roots.Any(root => IsUnderFolder(path, root)))
                settings.StandaloneWallpapers.Add(path);
            settings.AssignCategory(path, category);
        }
        Save();
        await ScanAsync();
    }

    private async Task RemoveCategoryWallpapers()
    {
        if (SelectedCategory is not { } category)
            return;
        bool InCategory(string path) => byPath.ContainsKey(path) &&
            StringComparer.OrdinalIgnoreCase.Equals(settings.Category(path), category);
        var files = SelectedWallpapers().Select(photo => photo.Path).Where(InCategory).ToArray();
        if (files.Length == 0)
            files = (await PickWallpaperFiles()).Where(InCategory).ToArray();
        if (files.Length == 0)
            return;

        bool fromDefault = StringComparer.OrdinalIgnoreCase.Equals(category, Settings.DefaultCategory);
        var prompt = new TextBlock
        {
            Text = fromDefault
                ? $"Remove {files.Length:N0} wallpapers from the library? Their files will stay on disk."
                : $"Remove {files.Length:N0} wallpapers from “{category}”? Individually added files leave the library. Wallpapers from imported folders move to Default.",
            TextWrapping = TextWrapping.Wrap
        };
        if (await Dialog("Remove wallpapers?", prompt, primaryButtonText: "Remove wallpapers") != ContentDialogResult.Primary)
            return;
        if (activeScan is { IsCompleted: false } pending)
            await pending;
        using var busy = ShowBusyCursor();
        foreach (var path in files.Where(InCategory))
        {
            settings.StandaloneWallpapers.Remove(path);
            settings.AssignCategory(path, Settings.DefaultCategory);
            if (fromDefault && settings.Roots.Any(root => IsUnderFolder(path, root)))
                settings.ExcludedWallpapers.Add(path);
        }
        Save();
        await ScanAsync();
    }

    private async Task SaveWallpaperSettings()
    {
        var picker = new FileSavePicker(AppWindow.Id) { SuggestedFileName = "Wallpaper Cycler Library" };
        picker.FileTypeChoices.Add("Wallpaper settings", [".json"]);
        if (await picker.PickSaveFileAsync() is not { } result)
            return;
        if (StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(result.Path), settingsPath))
            throw new InvalidOperationException("Choose a different file for the wallpaper library export.");
        using var busy = ShowBusyCursor();
        var library = WallpaperLibraryFile.Capture(settings, roots.SelectMany(FolderPaths), byPath.Keys);
        await Task.Run(() => library.Save(result.Path));
        message.Text = "Wallpaper settings saved.";
    }

    private async Task LoadWallpaperSettings()
    {
        var picker = new FileOpenPicker(AppWindow.Id);
        picker.FileTypeFilter.Add(".json");
        if (await picker.PickSingleFileAsync() is not { } result)
            return;
        using var busy = ShowBusyCursor();
        var library = await Task.Run(() => WallpaperLibraryFile.Load(result.Path));
        if (exiting)
            return;
        library.Apply(settings);
        Save();
        await ScanAsync();
    }

    private void SyncFolderWatchers()
    {
        Run(SyncRootParentWatchers);
        var configured = settings.WatchFolders ? settings.Roots.Where(Directory.Exists).ToArray() : [];
        var rootsToWatch = configured.Where(path => !configured.Any(parent =>
            !StringComparer.OrdinalIgnoreCase.Equals(parent, path) && IsUnderFolder(path, parent)))
            .ToDictionary(path => path, _ => true, StringComparer.OrdinalIgnoreCase);
        if (settings.WatchFolders)
        {
            foreach (string folder in settings.StandaloneWallpapers.Select(path => Path.GetDirectoryName(path)!)
                         .Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists))
                if (!rootsToWatch.Keys.Any(root => IsUnderFolder(folder, root)))
                    rootsToWatch.TryAdd(folder, false);
        }
        foreach (var path in folderWatchers.Keys.Where(path => !rootsToWatch.TryGetValue(path, out bool recursive) ||
                     recursive != folderWatchers[path][0].IncludeSubdirectories).ToArray())
        {
            foreach (var watcher in folderWatchers[path])
                watcher.Dispose();
            folderWatchers.Remove(path);
        }
        foreach (var (path, recursive) in rootsToWatch.Where(pair => !folderWatchers.ContainsKey(pair.Key)))
        {
            var files = new FileSystemWatcher(path)
            {
                IncludeSubdirectories = recursive, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            foreach (string extension in ImageExtensions)
                files.Filters.Add("*" + extension);
            files.Created += (_, args) => QueueLibraryChange(args.FullPath);
            files.Changed += (_, args) => QueueLibraryChange(args.FullPath);
            files.Deleted += (_, args) => QueueLibraryChange(args.FullPath);
            files.Renamed += (_, args) =>
            {
                QueueLibraryChange(args.OldFullPath);
                QueueLibraryChange(args.FullPath);
            };
            files.Error += (_, _) => QueueLibraryChange(null);
            if (!recursive)
            {
                try
                {
                    files.EnableRaisingEvents = true;
                    folderWatchers.Add(path, [files]);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    files.Dispose();
                    message.Text = $"Could not monitor {path}. {ex.Message}";
                }
                continue;
            }
            var directories = new FileSystemWatcher(path)
            {
                IncludeSubdirectories = true, NotifyFilter = NotifyFilters.DirectoryName
            };
            directories.Created += (_, _) => QueueLibraryChange(null);
            directories.Deleted += (_, _) => QueueLibraryChange(null);
            directories.Renamed += (_, _) => QueueLibraryChange(null);
            directories.Error += (_, _) => QueueLibraryChange(null);
            try
            {
                files.EnableRaisingEvents = directories.EnableRaisingEvents = true;
                folderWatchers.Add(path, [files, directories]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                files.Dispose();
                directories.Dispose();
                message.Text = $"Could not monitor {path}. {ex.Message}";
            }
        }
    }

    private void SyncRootParentWatchers()
    {
        var roots = settings.WatchFolders
            ? settings.Roots.Concat(settings.StandaloneWallpapers.Select(path => Path.GetDirectoryName(path)!))
                .Distinct(StringComparer.OrdinalIgnoreCase).Where(path => !string.IsNullOrEmpty(Path.GetFileName(path))).ToArray()
            : [];
        var parents = roots.GroupBy(path => Path.GetDirectoryName(path)!, StringComparer.OrdinalIgnoreCase)
            .Where(group => Directory.Exists(group.Key)).ToDictionary(group => group.Key,
                group => group.Select(path => Path.GetFileName(path)).ToArray(), StringComparer.OrdinalIgnoreCase);
        foreach (var path in rootParentWatchers.Keys.Except(parents.Keys, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            rootParentWatchers[path].Dispose();
            rootParentWatchers.Remove(path);
        }
        foreach (var (path, names) in parents)
        {
            if (!rootParentWatchers.TryGetValue(path, out var watcher))
            {
                watcher = new FileSystemWatcher(path) { NotifyFilter = NotifyFilters.DirectoryName };
                watcher.Created += (_, _) => QueueLibraryChange(null);
                watcher.Deleted += (_, _) => QueueLibraryChange(null);
                watcher.Renamed += (_, _) => QueueLibraryChange(null);
                watcher.Error += (_, _) => QueueLibraryChange(null);
                rootParentWatchers.Add(path, watcher);
            }
            if (watcher.Filters.SequenceEqual(names, StringComparer.OrdinalIgnoreCase))
                continue;
            watcher.Filters.Clear();
            foreach (var name in names)
                watcher.Filters.Add(name);
            watcher.EnableRaisingEvents = true;
        }
    }

    private static bool IsUnderFolder(string path, string folder) => Settings.IsUnderFolder(path, folder);

    private void QueueLibraryChange(string? path)
    {
        lock (watchLock)
        {
            if (exiting)
                return;
            if (path is null)
                folderRescanNeeded = true;
            else
                changedImages.Add(path);
            watchDebounce ??= new Timer(state => DispatcherQueue.TryEnqueue(() => { _ = ApplyWatchedChanges(); }));
            watchDebounce.Change(400, Timeout.Infinite);
        }
    }

    private async Task ApplyWatchedChanges()
    {
        if (exiting || !settings.WatchFolders)
            return;
        string[] paths;
        bool rescan;
        lock (watchLock)
        {
            if (scanning || updatingWatchedFiles)
            {
                watchDebounce?.Change(400, Timeout.Infinite);
                return;
            }
            rescan = folderRescanNeeded;
            paths = changedImages.ToArray();
            changedImages.Clear();
            folderRescanNeeded = false;
        }
        if (rescan)
        {
            await ScanAsync(fromWatcher: true);
            return;
        }
        if (paths.Length == 0)
            return;

        updatingWatchedFiles = true;
        using var busy = ShowBusyCursor();
        try
        {
            var knownFolders = roots.SelectMany(FolderPaths).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var eligiblePaths = paths.Where(path => ImageExtensions.Contains(Path.GetExtension(path)) &&
                !settings.ExcludedWallpapers.Contains(path) &&
                (settings.StandaloneWallpapers.Contains(path) ||
                    (settings.Roots.Any(root => IsUnderFolder(path, root)) &&
                        knownFolders.Contains(Path.GetDirectoryName(path)!)))).ToArray();
            var updates = await Task.Run(() => eligiblePaths
                .Select(path => (Path: path, Photo: ReadPhoto(new FileInfo(path)))).ToArray());
            if (exiting || !settings.WatchFolders)
                return;
            if (scanning)
            {
                foreach (var path in paths)
                    QueueLibraryChange(path);
                return;
            }
            bool changed = false;
            var added = new List<string>();
            var removed = new List<string>();
            foreach (var (path, photo) in updates)
            {
                if (settings.ExcludedWallpapers.Contains(path) || (!settings.StandaloneWallpapers.Contains(path) &&
                    !settings.Roots.Any(root => IsUnderFolder(path, root))))
                    continue;
                if (photo is null)
                {
                    if (!File.Exists(path) && byPath.Remove(path))
                    {
                        removed.Add(path);
                        changed = true;
                    }
                }
                else
                {
                    if (!byPath.ContainsKey(path))
                        added.Add(path);
                    byPath[path] = photo;
                    changed = true;
                }
            }
            if (!changed)
                return;
            photos.Clear();
            photos.AddRange(byPath.Values);
            var counts = photos.CountBy(photo => photo.Folder, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(StringComparer.OrdinalIgnoreCase);
            Folder Recount(Folder folder)
            {
                var children = folder.Children.Select(Recount).ToList();
                return new(folder.Path, children, counts.GetValueOrDefault(folder.Path) + children.Sum(child => child.ImageCount));
            }
            for (int index = 0; index < roots.Count; index++)
                roots[index] = Recount(roots[index]);
            RefreshTable();
            RefreshTree();
            NotifyFolderChanges(new(added.ToArray(), removed.ToArray()));
        }
        catch (Exception ex) { message.Text = $"Could not update watched folders. {ex.Message}"; }
        finally { updatingWatchedFiles = false; }
    }

    private void UpdateDisplayMonitoring()
    {
        SystemEvents.DisplaySettingsChanged -= DisplaySettingsChanged;
        displayDebounce?.Stop();
        if (settings.RerenderOnDisplayChange)
            SystemEvents.DisplaySettingsChanged += DisplaySettingsChanged;
    }

    private void DisplaySettingsChanged(object? sender, EventArgs args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (exiting || !settings.RerenderOnDisplayChange)
            return;
        if (displayDebounce is null)
        {
            displayDebounce = DispatcherQueue.CreateTimer();
            displayDebounce.IsRepeating = false;
            displayDebounce.Interval = TimeSpan.FromMilliseconds(750);
            displayDebounce.Tick += (_, _) => _ = RunWallpaperOperation(RenderCurrent);
        }
        displayDebounce.Stop();
        displayDebounce.Start();
    });

    private void StopMonitoring()
    {
        SystemEvents.DisplaySettingsChanged -= DisplaySettingsChanged;
        displayDebounce?.Stop();
        foreach (var watcher in folderWatchers.Values.SelectMany(watchers => watchers))
            watcher.Dispose();
        foreach (var watcher in rootParentWatchers.Values)
            watcher.Dispose();
        lock (watchLock)
        {
            watchDebounce?.Dispose();
            watchDebounce = null;
        }
    }
}
