using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using WallpaperCycler.Core;

namespace WallpaperCycler.App;

internal sealed partial class MainWindow
{
    private Photo[] SelectedWallpapers() => list.SelectedItems.OfType<ListViewItem>()
        .Select(row => row.Tag).OfType<Photo>().ToArray();

    private void WallpaperSelectionChanged()
    {
        UpdateWallpaperCommands(wallpaperCommands);
        _ = UpdatePreview();
    }

    private MenuFlyoutItem[] CreateWallpaperCommands() =>
    [
        Command("Set wallpaper", () => RunWallpaperOperation(() =>
        {
            if (SelectedPhoto is { } photo)
                SetPhoto(photo);
        })),
        Command("Change category…", () => EditSelectedWallpapers(ChangeCategory)),
        Command("Change orientation…", () => EditSelectedWallpapers(ChangeSelectedOrientation)),
        Command("Change positioning…", () => EditSelectedWallpapers(ChangeSelectedPositioning)),
        Command("Exclude wallpaper", () => EditSelectedWallpapers(ExcludeWallpapers)),
        Command("Select all", list.SelectAll),
        Command("Deselect all", () => list.SelectedItems.Clear()),
        Command("Invert selection", InvertWallpaperSelection),
        Command("Open", () => OpenWallpaperFile("open")),
        Command("Edit", () => OpenWallpaperFile("edit")),
        Command("Open with…", OpenWallpaperWith)
    ];

    private void UpdateWallpaperCommands(MenuFlyoutItem[] commands)
    {
        int count = list.SelectedItems.Count;
        commands[0].IsEnabled = count == 1;
        for (int index = 1; index <= 4; index++)
            commands[index].IsEnabled = count > 0;
        commands[5].IsEnabled = count < list.Items.Count;
        commands[6].IsEnabled = count > 0;
        commands[7].IsEnabled = list.Items.Count > 0;
        for (int index = 8; index <= 10; index++)
            commands[index].IsEnabled = count == 1;
    }

    private void InvertWallpaperSelection()
    {
        var selected = list.SelectedItems.ToHashSet();
        var inverted = list.Items.Where(item => !selected.Contains(item)).ToArray();
        refreshingWallpaperTable = true;
        try
        {
            list.SelectedItems.Clear();
            foreach (var item in inverted)
                list.SelectedItems.Add(item);
        }
        finally
        {
            refreshingWallpaperTable = false;
        }
        WallpaperSelectionChanged();
    }

    private async Task OpenWallpaperFile(string verb)
    {
        if (SelectedPhoto is not { } photo)
            return;
        if (!File.Exists(photo.Path))
            throw new FileNotFoundException("The selected wallpaper file could not be found.", photo.Path);
        try
        {
            using var process = Process.Start(new ProcessStartInfo(photo.Path) { UseShellExecute = true, Verb = verb });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode is 2 or 3 or 31 or 1155)
        {
            await ShowOpenWithDialog(photo.Path);
        }
    }

    private Task OpenWallpaperWith()
    {
        return SelectedPhoto is { } photo ? ShowOpenWithDialog(photo.Path) : Task.CompletedTask;
    }

    private async Task ShowOpenWithDialog(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("The selected wallpaper file could not be found.", path);
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
        var options = new Windows.System.LauncherOptions { DisplayApplicationPicker = true };
        WinRT.Interop.InitializeWithWindow.Initialize(options, hwnd);
        await Windows.System.Launcher.LaunchFileAsync(file, options);
    }

    private MenuFlyout CreateWallpaperFlyout()
    {
        var menu = new MenuFlyout();
        var commands = CreateWallpaperCommands();
        foreach (var command in commands)
            menu.Items.Add(command);
        menu.Opening += (_, _) => UpdateWallpaperCommands(commands);
        return menu;
    }

    private async Task EditSelectedWallpapers(Func<Photo[], Task> edit)
    {
        var selection = SelectedWallpapers();
        if (selection.Length > 0)
            await edit(selection);
    }

    private async Task ChangeSelectedOrientation(Photo[] selected)
    {
        var choice = Choices("None", "EXIF", "Rotate 90° clockwise", "Rotate 90° anticlockwise", "Rotate 180°");
        choice.Header = $"{selected.Length:N0} selected wallpapers";
        if (await Dialog("Wallpaper orientation", choice) != ContentDialogResult.Primary || choice.SelectedIndex < 0)
            return;
        await UpdateSelectedRules(selected, rule => ChangeOrientation(rule, choice.SelectedIndex));
    }

    private async Task ChangeSelectedPositioning(Photo[] selected)
    {
        var choices = Enum.GetValues<Position>().Select(PositionName).Prepend("Default").ToArray();
        var choice = Choices(choices);
        choice.Header = $"{selected.Length:N0} selected wallpapers";
        var first = settings.Image(selected[0].Path).Position;
        if (selected.All(photo => settings.Image(photo.Path).Position == first))
            choice.SelectedIndex = first is { } value ? (int)value + 1 : 0;
        if (await Dialog("Wallpaper positioning", choice) != ContentDialogResult.Primary || choice.SelectedIndex < 0)
            return;
        Position? position = choice.SelectedIndex == 0 ? null : (Position)(choice.SelectedIndex - 1);
        await UpdateSelectedRules(selected, rule => rule with { Position = position });
    }

    private async Task UpdateSelectedRules(Photo[] selected, Func<ImageRule, ImageRule> update)
    {
        bool currentChanged = false;
        foreach (var photo in selected)
        {
            var before = settings.Image(photo.Path);
            var after = update(before);
            settings.Images[photo.Path] = after;
            currentChanged |= before != after &&
                cycles.Values.Any(cycle => StringComparer.OrdinalIgnoreCase.Equals(cycle.Current, photo.Path));
        }
        Save();
        RefreshTable();
        if (currentChanged)
            await RunWallpaperOperation(RenderCurrent);
    }

    private async Task ChangeWallpaperColours(Photo photo)
    {
        var rule = settings.Image(photo.Path);
        var useBackground = Toggle("Override wallpaper background colour", rule.BackgroundColour is not null);
        var useText = Toggle("Override desktop icon text colour", rule.IconTextColour is not null);
        var background = MakeColourPicker(rule.BackgroundColour ?? settings.Background);
        var text = MakeColourPicker(rule.IconTextColour ?? settings.IconTextColour ?? "#FFFFFF");
        var backgroundExpander = new Expander
        {
            Header = "Background colour", Content = background, IsEnabled = useBackground.IsChecked == true
        };
        var textExpander = new Expander
        {
            Header = "Icon text colour", Content = text, IsEnabled = useText.IsChecked == true
        };
        useBackground.Checked += (_, _) => backgroundExpander.IsEnabled = true;
        useBackground.Unchecked += (_, _) => backgroundExpander.IsEnabled = false;
        useText.Checked += (_, _) => textExpander.IsEnabled = true;
        useText.Unchecked += (_, _) => textExpander.IsEnabled = false;
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(useBackground);
        panel.Children.Add(backgroundExpander);
        panel.Children.Add(useText);
        panel.Children.Add(textExpander);
        if (await Dialog("Wallpaper colours", new ScrollViewer { Content = panel, MaxHeight = 440 }) != ContentDialogResult.Primary)
            return;
        await UpdateSelectedRules([photo], current => current with
        {
            BackgroundColour = useBackground.IsChecked == true ? HexColour(background) : null,
            IconTextColour = useText.IsChecked == true ? HexColour(text) : null
        });
    }

    private static ImageRule ChangeOrientation(ImageRule rule, int index) => index switch
    {
        0 => rule with { Exif = false, QuarterTurns = 0 },
        1 => rule with { Exif = true, QuarterTurns = 0 },
        2 => rule.Rotate(1),
        3 => rule.Rotate(-1),
        _ => rule.Rotate(2)
    };
}
