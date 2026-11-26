using System.Text.Json;

namespace WallpaperCycler.Core;

public enum Position { Center, Tile, Stretch, Fit, Fill, Span, FullHeight, FullWidth }
public enum FolderSort { Name, ReverseName, Category, ImageCount }
public enum IntervalUnit { Seconds, Minutes, Hours, Days }
public enum CycleSoundType { Asterisk, Beep, Exclamation, Hand, Question, CustomWave }

public sealed record FolderRule(string? Category = null, bool Enabled = true);
public sealed record ImageRule(Position? Position = null, bool Exif = false, int QuarterTurns = 0,
    string? BackgroundColour = null, string? IconTextColour = null)
{
    public ImageRule Rotate(int turns) => this with { QuarterTurns = ((QuarterTurns + turns) % 4 + 4) % 4 };
}

public sealed class Settings
{
    public const string DefaultCategory = "Default";
    public List<string> Roots { get; init; } = [];
    public HashSet<string> StandaloneWallpapers { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> ExcludedWallpapers { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, FolderRule> Folders { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ImageRule> Images { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, bool> Categories { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> ImageCategories { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public int CategoryModelVersion { get; set; } = 1;
    public Dictionary<string, string> Applied { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, Dictionary<string, string>> CategorySelections { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Position Position { get; set; } = Position.Fit;
    public string Background { get; set; } = "#000000";
    public string? IconTextColour { get; set; }
    public bool AutomaticBackground { get; set; }
    public bool AutomaticIconText { get; set; }
    public bool WatchFolders { get; set; }
    public bool RerenderOnDisplayChange { get; set; }
    public bool StartWithWindows { get; set; }
    public bool StartInTray { get; set; }
    public bool? StartCyclingOnLaunch { get; set; }
    public bool RerenderOnLaunch { get; set; }
    public int RerenderDelaySeconds { get; set; }
    public bool AtSignIn { get; set; }
    public bool OncePerSignInDay { get; set; }
    public DateOnly? LastSignInCycle { get; set; }
    public DateTimeOffset? LastCycleAt { get; set; }
    public Dictionary<string, DateTimeOffset> LastMonitorCycles { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public bool IntervalEnabled { get; set; }
    public double IntervalHours { get; set; } = 24;
    public double? IntervalAmount { get; set; }
    public IntervalUnit IntervalUnit { get; set; } = IntervalUnit.Hours;
    public List<TimeOnly> DailyTimes { get; set; } = [];
    public bool SwitchCategories { get; set; }
    public bool CycleNotification { get; set; }
    public bool FolderChangeNotifications { get; set; }
    public bool CycleSound { get; set; }
    public CycleSoundType SelectedCycleSound { get; set; }
    public string? CycleSoundPath { get; set; }
    public bool Random { get; set; } = true;
    public bool IndividualImages { get; set; }
    public bool IndependentTimers { get; set; }
    public string Theme { get; set; } = "Default";
    public double FontSize { get; set; } = 14;
    public bool AlwaysExpandFolderTree { get; set; }
    public FolderSort FolderSort { get; set; }
    public FolderSort CategorySort { get; set; }
    public int TableColumn { get; set; }
    public bool Descending { get; set; }

    private string? LegacyCategory(string folder)
    {
        string? current = folder;
        while (current is not null)
        {
            if (Folders.TryGetValue(current, out var rule) && !string.IsNullOrWhiteSpace(rule.Category))
                return rule.Category;
            if (Roots.Contains(current, StringComparer.OrdinalIgnoreCase))
                break;
            current = Path.GetDirectoryName(current);
        }
        return null;
    }

    public void MigrateCategories(IEnumerable<string> images)
    {
        if (CategoryModelVersion != 0)
            return;
        foreach (var path in images)
        {
            if (LegacyCategory(Path.GetDirectoryName(path)!) is { } category)
            {
                AddCategory(category);
                AssignCategory(path, category);
            }
        }
        CategoryModelVersion = 1;
    }

    public string Category(string image) => ImageCategories.TryGetValue(image, out var category) &&
        Categories.ContainsKey(category) ? category : DefaultCategory;

    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<string> CategoryNames => Categories.Keys.Append(DefaultCategory)
        .Distinct(StringComparer.OrdinalIgnoreCase);

    public bool AddCategory(string name)
    {
        name = name.Trim();
        return name.Length > 0 && !StringComparer.OrdinalIgnoreCase.Equals(name, DefaultCategory) &&
            Categories.TryAdd(name, true);
    }

    public bool RemoveCategory(string name, string destination = DefaultCategory)
    {
        if (StringComparer.OrdinalIgnoreCase.Equals(name, DefaultCategory) ||
            StringComparer.OrdinalIgnoreCase.Equals(name, destination) ||
            (!StringComparer.OrdinalIgnoreCase.Equals(destination, DefaultCategory) && !Categories.ContainsKey(destination)) ||
            !Categories.Remove(name))
            return false;
        foreach (var path in ImageCategories.Where(pair => StringComparer.OrdinalIgnoreCase.Equals(pair.Value, name))
            .Select(pair => pair.Key).ToArray())
            AssignCategory(path, destination);
        foreach (var selections in CategorySelections.Values)
            selections.Remove(name);
        return true;
    }

    public bool RenameCategory(string name, string newName)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        newName = newName.Trim();
        if (newName.Length == 0 || comparer.Equals(name, DefaultCategory) || comparer.Equals(newName, DefaultCategory) ||
            (!comparer.Equals(name, newName) && Categories.ContainsKey(newName)) || !Categories.Remove(name, out var enabled))
            return false;

        Categories.Add(newName, enabled);
        foreach (var path in ImageCategories.Where(pair => comparer.Equals(pair.Value, name)).Select(pair => pair.Key).ToArray())
            ImageCategories[path] = newName;
        foreach (var selections in CategorySelections.Values)
            if (selections.Remove(name, out var path))
                selections[newName] = path;
        return true;
    }

    public void AssignCategory(string image, string category)
    {
        if (StringComparer.OrdinalIgnoreCase.Equals(category, DefaultCategory))
            ImageCategories.Remove(image);
        else if (Categories.ContainsKey(category))
            ImageCategories[image] = category;
    }

    public void AssignFolderCategories(IEnumerable<string> importedImages, IReadOnlyDictionary<string, string> assignments)
    {
        foreach (string name in assignments.Values)
            AddCategory(name);
        var names = CategoryNames.ToDictionary(name => name, StringComparer.OrdinalIgnoreCase);
        foreach (string path in importedImages)
        {
            if (assignments.TryGetValue(Path.GetDirectoryName(path)!, out var category) &&
                names.TryGetValue(category, out var name))
                AssignCategory(path, name);
        }
    }

    public TimeSpan CycleInterval() => TimeSpan.FromSeconds((IntervalAmount ?? IntervalHours) * SecondsPerUnit(IntervalUnit));

    public bool CyclingEnabledAtLaunch() => StartCyclingOnLaunch ?? IntervalEnabled;

    public (string Name, int ImageCount)[] SortedCategories(IEnumerable<string> imagePaths, IComparer<string> nameComparer)
    {
        var counts = imagePaths.Select(Category).CountBy(category => category, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(StringComparer.OrdinalIgnoreCase);
        var categories = CategoryNames.Select(name => (Name: name, ImageCount: counts.GetValueOrDefault(name)));
        return CategorySort switch
        {
            FolderSort.ImageCount => categories.OrderByDescending(category => category.ImageCount)
                .ThenBy(category => category.Name, nameComparer).ToArray(),
            FolderSort.ReverseName => categories.OrderByDescending(category => category.Name, nameComparer).ToArray(),
            _ => categories.OrderBy(category => category.Name, nameComparer).ToArray()
        };
    }

    public bool ShouldCycleAtSignIn(DateOnly today) =>
        AtSignIn && (!OncePerSignInDay ||
            (LastCycleAt is { } lastCycle
                ? DateOnly.FromDateTime(lastCycle.LocalDateTime)
                : LastSignInCycle) != today);

    public static int SecondsPerUnit(IntervalUnit unit) => unit switch
    {
        IntervalUnit.Seconds => 1,
        IntervalUnit.Minutes => 60,
        IntervalUnit.Days => 86400,
        _ => 3600
    };

    public bool FolderEnabled(string folder) => !Folders.TryGetValue(folder, out var rule) || rule.Enabled;
    public bool CategoryEnabled(string category) => !Categories.TryGetValue(category, out var enabled) || enabled;
    public bool Eligible(string image) => !ExcludedWallpapers.Contains(image) &&
        FolderEnabled(Path.GetDirectoryName(image)!) && CategoryEnabled(Category(image));

    public bool CanRemoveFolder(string folder) => Roots.Contains(folder, StringComparer.OrdinalIgnoreCase) ||
        (!Roots.Any(root => IsUnderFolder(folder, root)) &&
            StandaloneWallpapers.Any(path => StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(path), folder)));

    public bool RemoveFolder(string folder)
    {
        int index = Roots.FindIndex(path => StringComparer.OrdinalIgnoreCase.Equals(path, folder));
        if (index < 0 && !CanRemoveFolder(folder))
            return false;
        if (index >= 0)
            Roots.RemoveAt(index);
        bool RemovedFromLibrary(string path) =>
            (index >= 0 ? IsUnderFolder(path, folder) : StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(path), folder)) &&
            !Roots.Any(root => IsUnderFolder(path, root));
        StandaloneWallpapers.RemoveWhere(RemovedFromLibrary);
        ExcludedWallpapers.RemoveWhere(RemovedFromLibrary);
        return true;
    }

    public static bool IsUnderFolder(string path, string folder)
    {
        string prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
    public ImageRule Image(string path) => Images.GetValueOrDefault(path) ?? new();
    public Position EffectivePosition(string path) => Image(path).Position ?? Position;

    public string? EffectiveBackgroundColour(string path) =>
        Image(path).BackgroundColour ?? (AutomaticBackground ? null : Background);

    public string? EffectiveIconTextColour(string path) =>
        Image(path).IconTextColour ?? (AutomaticIconText ? null : IconTextColour);

    public bool UsesAutomaticIconText(string path) => AutomaticIconText && Image(path).IconTextColour is null;

    public static Settings Load(string path)
    {
        if (!File.Exists(path))
            return new();

        string json = File.ReadAllText(path);
        var saved = JsonSerializer.Deserialize<Settings>(json) ?? new();
        using var document = JsonDocument.Parse(json);
        return new Settings
        {
            Roots = saved.Roots,
            StandaloneWallpapers = new(saved.StandaloneWallpapers, StringComparer.OrdinalIgnoreCase),
            ExcludedWallpapers = new(saved.ExcludedWallpapers, StringComparer.OrdinalIgnoreCase),
            Folders = new(saved.Folders, StringComparer.OrdinalIgnoreCase),
            Images = new(saved.Images, StringComparer.OrdinalIgnoreCase),
            Categories = new(saved.Categories, StringComparer.OrdinalIgnoreCase),
            ImageCategories = new(saved.ImageCategories, StringComparer.OrdinalIgnoreCase),
            CategoryModelVersion = document.RootElement.TryGetProperty(nameof(CategoryModelVersion), out _) ? saved.CategoryModelVersion : 0,
            Applied = new(saved.Applied, StringComparer.OrdinalIgnoreCase),
            CategorySelections = saved.CategorySelections.ToDictionary(pair => pair.Key,
                pair => new Dictionary<string, string>(pair.Value, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase),
            Position = saved.Position,
            Background = saved.Background,
            IconTextColour = saved.IconTextColour,
            AutomaticBackground = saved.AutomaticBackground,
            AutomaticIconText = saved.AutomaticIconText,
            WatchFolders = saved.WatchFolders,
            RerenderOnDisplayChange = saved.RerenderOnDisplayChange,
            StartWithWindows = saved.StartWithWindows,
            StartInTray = saved.StartInTray,
            StartCyclingOnLaunch = saved.CyclingEnabledAtLaunch(),
            RerenderOnLaunch = saved.RerenderOnLaunch,
            RerenderDelaySeconds = saved.RerenderDelaySeconds,
            AtSignIn = saved.AtSignIn,
            OncePerSignInDay = saved.OncePerSignInDay,
            LastSignInCycle = saved.LastSignInCycle,
            LastCycleAt = saved.LastCycleAt,
            LastMonitorCycles = new(saved.LastMonitorCycles, StringComparer.OrdinalIgnoreCase),
            IntervalEnabled = saved.IntervalEnabled,
            IntervalHours = saved.IntervalHours,
            IntervalAmount = saved.IntervalAmount,
            IntervalUnit = saved.IntervalUnit,
            DailyTimes = saved.DailyTimes,
            SwitchCategories = saved.SwitchCategories,
            CycleNotification = saved.CycleNotification,
            FolderChangeNotifications = saved.FolderChangeNotifications,
            CycleSound = saved.CycleSound,
            SelectedCycleSound = saved.SelectedCycleSound,
            CycleSoundPath = saved.CycleSoundPath,
            Random = saved.Random,
            IndividualImages = saved.IndividualImages,
            IndependentTimers = saved.IndependentTimers,
            Theme = saved.Theme,
            FontSize = saved.FontSize,
            AlwaysExpandFolderTree = saved.AlwaysExpandFolderTree,
            FolderSort = saved.FolderSort,
            CategorySort = saved.CategorySort,
            TableColumn = saved.TableColumn,
            Descending = saved.Descending
        };
    }

    public void Save(string path)
    {
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, path, overwrite: true);
    }
}
