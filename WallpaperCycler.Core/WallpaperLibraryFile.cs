using System.Text.Json;

namespace WallpaperCycler.Core;

public sealed record WallpaperEntry(string Path, string Category, ImageRule Settings, bool Standalone = false, bool Excluded = false);

public sealed class WallpaperLibraryFile
{
    public required int Version { get; init; }
    public required string[] Roots { get; init; }
    public required Dictionary<string, bool> Folders { get; init; }
    public required Dictionary<string, bool> Categories { get; init; }
    public required WallpaperEntry[] Wallpapers { get; init; }

    public static WallpaperLibraryFile Capture(Settings settings, IEnumerable<string> folders, IEnumerable<string> images) => new()
    {
        Version = 1,
        Roots = settings.Roots.ToArray(),
        Folders = folders.Concat(settings.Folders.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(path => path, settings.FolderEnabled, StringComparer.OrdinalIgnoreCase),
        Categories = settings.CategoryNames.ToDictionary(name => name, settings.CategoryEnabled, StringComparer.OrdinalIgnoreCase),
        Wallpapers = images.Concat(settings.Images.Keys).Concat(settings.ImageCategories.Keys).Concat(settings.StandaloneWallpapers)
            .Concat(settings.ExcludedWallpapers)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => new WallpaperEntry(path, settings.Category(path), settings.Image(path),
                settings.StandaloneWallpapers.Contains(path), settings.ExcludedWallpapers.Contains(path))).ToArray()
    };

    public void Save(string path)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    public static WallpaperLibraryFile Load(string path)
    {
        var file = JsonSerializer.Deserialize<WallpaperLibraryFile>(File.ReadAllText(path));
        if (file is null || file.Version != 1 || file.Roots is null || file.Folders is null ||
            file.Categories is null || file.Wallpapers is null ||
            file.Roots.Concat(file.Folders.Keys).Any(value => string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value)) ||
            file.Categories.Keys.Any(string.IsNullOrWhiteSpace) ||
            file.Wallpapers.Any(entry => entry is null || string.IsNullOrWhiteSpace(entry.Path) ||
                !Path.IsPathFullyQualified(entry.Path) || string.IsNullOrWhiteSpace(entry.Category) ||
                entry.Settings is null || entry.Settings.QuarterTurns is < 0 or > 3 ||
                !ValidColour(entry.Settings.BackgroundColour) || !ValidColour(entry.Settings.IconTextColour) ||
                (entry.Settings.Position is { } position && !Enum.IsDefined(position))))
            throw new InvalidDataException("This file is not a valid Wallpaper Cycler library.");
        return file;
    }

    private static bool ValidColour(string? colour) => colour is null ||
        (colour.Length == 7 && colour[0] == '#' && colour.Skip(1).All(Uri.IsHexDigit));

    public void Apply(Settings settings)
    {
        settings.Roots.Clear();
        settings.Roots.AddRange(Roots.Select(Path.TrimEndingDirectorySeparator).Distinct(StringComparer.OrdinalIgnoreCase));
        settings.Folders.Clear();
        foreach (var (path, enabled) in Folders)
            settings.Folders[Path.TrimEndingDirectorySeparator(path)] = new(Enabled: enabled);
        settings.Categories.Clear();
        foreach (var (name, enabled) in Categories)
            settings.Categories[name] = enabled;
        settings.Images.Clear();
        settings.ImageCategories.Clear();
        settings.StandaloneWallpapers.Clear();
        settings.ExcludedWallpapers.Clear();
        foreach (var entry in Wallpapers)
        {
            if (entry.Standalone)
                settings.StandaloneWallpapers.Add(entry.Path);
            if (entry.Excluded)
                settings.ExcludedWallpapers.Add(entry.Path);
            if (entry.Settings != new ImageRule())
                settings.Images[entry.Path] = entry.Settings;
            settings.AssignCategory(entry.Path, entry.Category);
        }
        settings.CategoryModelVersion = 1;
    }
}
