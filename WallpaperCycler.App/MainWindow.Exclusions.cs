using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace WallpaperCycler.App;

internal sealed partial class MainWindow
{
    private Window? exclusionsWindow;
    private Action? refreshExclusions;

    private async Task ExcludeWallpapers(Photo[] selected)
    {
        if (activeScan is { IsCompleted: false } pending)
            await pending;
        if (exiting)
            return;
        settings.ExcludedWallpapers.UnionWith(selected.Where(photo => byPath.ContainsKey(photo.Path)).Select(photo => photo.Path));
        Save();
        await ScanAsync();
    }

    private void ShowExclusions()
    {
        if (exclusionsWindow is { } open)
        {
            open.Activate();
            return;
        }
        var window = new Window { Title = "Wallpaper Exclusions" };
        exclusionsWindow = window;
        window.AppWindow.Resize(new(920, 690));
        window.AppWindow.SetIcon(AppIconPath);
        var content = new Grid { Padding = new(14), RowSpacing = 8, RequestedTheme = shell.RequestedTheme };
        content.Style = (Style)Application.Current.Resources["WindowSurface"];
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        content.RowDefinitions.Add(new() { Height = new(3, GridUnitType.Star) });
        content.RowDefinitions.Add(new() { Height = new(2, GridUnitType.Star) });
        var restore = new Button { Content = "Restore selected wallpapers", IsEnabled = false, FontSize = settings.FontSize };
        content.Children.Add(restore);
        Grid MakeRow(string name, string folder, string category, bool header = false)
        {
            var row = new Grid { ColumnSpacing = 10 };
            foreach (int width in new[] { 3, 5, 2 })
                row.ColumnDefinitions.Add(new() { Width = new(width, GridUnitType.Star) });
            string[] values = [name, folder, category];
            for (int index = 0; index < values.Length; index++)
            {
                var cell = new TextBlock
                {
                    Text = values[index], FontSize = settings.FontSize, TextTrimming = TextTrimming.CharacterEllipsis,
                    FontWeight = header ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal
                };
                ToolTipService.SetToolTip(cell, values[index]);
                Grid.SetColumn(cell, index);
                row.Children.Add(cell);
            }
            return row;
        }
        var header = MakeRow("File name", "Folder", "Category", header: true);
        header.Margin = new Thickness(12, 0, 12, 0);
        Grid.SetRow(header, 1);
        content.Children.Add(header);
        var excludedList = new ListView { SelectionMode = ListViewSelectionMode.Extended, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        Grid.SetRow(excludedList, 2);
        content.Children.Add(excludedList);
        var imagePreview = new Image { MaxHeight = 140, HorizontalAlignment = HorizontalAlignment.Left };
        var imageDetails = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = settings.FontSize };
        var previewPanel = new StackPanel { Spacing = 6 };
        previewPanel.Children.Add(imagePreview);
        previewPanel.Children.Add(imageDetails);
        var previewScroll = new ScrollViewer { Content = previewPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        EnableMouseWheel(previewScroll);
        Grid.SetRow(previewScroll, 3);
        content.Children.Add(previewScroll);

        bool restoring = false;
        bool refreshing = false;
        int request = 0;
        async Task UpdateExcludedPreview()
        {
            int current = ++request;
            restore.IsEnabled = excludedList.SelectedItems.Count > 0 && !restoring;
            imagePreview.Source = null;
            imageDetails.Text = "";
            if (excludedList.SelectedItems.Count != 1 || excludedList.SelectedItems[0] is not ListViewItem { Tag: string path })
                return;
            var rule = settings.Image(path);
            try
            {
                var result = await Task.Run(() =>
                {
                    var photo = ReadPhoto(new FileInfo(path));
                    return (Photo: photo, Bytes: photo is null ? null : RenderThumbnail(path, rule));
                });
                if (current != request || exclusionsWindow != window)
                    return;
                if (result.Photo is null || result.Bytes is null)
                {
                    imageDetails.Text = $"{Path.GetFileName(path)}\nPreview unavailable";
                    return;
                }
                imageDetails.Text = PreviewDetails(result.Photo);
                using var stream = new MemoryStream(result.Bytes);
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
                if (current == request && exclusionsWindow == window)
                    imagePreview.Source = bitmap;
            }
            catch (Exception ex)
            {
                if (current == request && exclusionsWindow == window)
                    imageDetails.Text = $"Could not load preview. {ex.Message}";
            }
        }
        excludedList.SelectionChanged += (_, _) =>
        {
            if (!refreshing)
                _ = UpdateExcludedPreview();
        };
        string[] SelectedPaths() => excludedList.SelectedItems.OfType<ListViewItem>().Select(row => (string)row.Tag).ToArray();
        refreshExclusions = () =>
        {
            var selection = SelectedPaths().ToHashSet(StringComparer.OrdinalIgnoreCase);
            refreshing = true;
            excludedList.Items.Clear();
            foreach (string path in settings.ExcludedWallpapers.OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase)
                         .ThenBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                var row = new ListViewItem
                {
                    Content = MakeRow(Path.GetFileName(path), Path.GetDirectoryName(path) ?? "", settings.Category(path)),
                    Tag = path, HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                excludedList.Items.Add(row);
                if (selection.Contains(path))
                    excludedList.SelectedItems.Add(row);
            }
            refreshing = false;
            _ = UpdateExcludedPreview();
        };
        restore.Click += async (_, _) =>
        {
            var selection = SelectedPaths();
            restoring = true;
            restore.IsEnabled = false;
            try
            {
                if (activeScan is { IsCompleted: false } pending)
                    await pending;
                if (exiting || exclusionsWindow != window)
                    return;
                settings.ExcludedWallpapers.ExceptWith(selection);
                Save();
                await ScanAsync();
            }
            catch (Exception ex) { imageDetails.Text = ex.Message; }
            finally
            {
                restoring = false;
                if (exclusionsWindow == window)
                    restore.IsEnabled = excludedList.SelectedItems.Count > 0;
            }
        };
        window.Closed += (_, _) =>
        {
            refreshExclusions = null;
            exclusionsWindow = null;
        };
        window.Content = content;
        refreshExclusions();
        window.Activate();
    }
}
