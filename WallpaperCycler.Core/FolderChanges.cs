namespace WallpaperCycler.Core;

public sealed record FolderChanges(string[] Added, string[] Removed)
{
    public static FolderChanges Compare(IEnumerable<string> before, IEnumerable<string> after)
    {
        var previous = before.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var current = after.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new(current.Except(previous, StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            previous.Except(current, StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray());
    }
}
