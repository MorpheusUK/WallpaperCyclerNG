using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using WallpaperCycler.Core;

namespace WallpaperCycler.App;

internal sealed partial class MainWindow
{
    private static readonly string[] Columns = ["File name", "Category", "Resolution", "Orientation", "Positioning"];
    private readonly Grid headers = new();
    private readonly List<TextBlock> adjustableText = [];
    private readonly List<Control> adjustableControls = [];
    private Dictionary<string, string> folderCategories = new(StringComparer.OrdinalIgnoreCase);
    private readonly ListView categoryList = new() { SelectionMode = ListViewSelectionMode.Single };
    private readonly BusyOverlay busyOverlay = new() { Visibility = Visibility.Collapsed };
    private int busyOperations;
    private readonly CheckBox categoryFilter = new() { Content = "Show only selected category", IsEnabled = false, Visibility = Visibility.Collapsed };
    private readonly CheckBox folderFilter = new() { Content = "Show only selected folder", IsEnabled = false };
    private readonly Button addCategoryFiles = new() { Content = "Add wallpapers", IsEnabled = false };
    private readonly Button removeCategoryFiles = new() { Content = "Remove wallpapers", IsEnabled = false };
    private readonly Button wallpaperColours = new() { Content = "Wallpaper colours…", IsEnabled = false };
    private bool refreshingCategories;
    private bool refreshingWallpaperTable;
    private MenuFlyoutItem[] wallpaperCommands = [];
    private readonly Button startButton = new() { Content = "Start" };
    private readonly Button restartButton = new() { Content = "Restart" };
    private readonly Button stopButton = new() { Content = "Stop", IsEnabled = false };
    private string? SelectedCategory => (categoryList.SelectedItem as ListViewItem)?.Tag as string;
    private Folder? SelectedFolder => (tree.SelectedNode?.Content as FrameworkElement)?.Tag as Folder;

    private sealed class BusyOverlay : Grid
    {
        public BusyOverlay()
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            ProtectedCursor = Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Wait);
        }
    }

    private IDisposable ShowBusyCursor()
    {
        busyOperations++;
        busyOverlay.Visibility = Visibility.Visible;
        return new BusyScope(this);
    }

    private sealed class BusyScope(MainWindow window) : IDisposable
    {
        public void Dispose()
        {
            if (--window.busyOperations == 0)
                window.busyOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void BuildWindow()
    {
        shell.Style = (Style)Application.Current.Resources["WindowSurface"];
        shell.Language = System.Globalization.CultureInfo.CurrentUICulture.Name;
        shell.RowDefinitions.Add(new() { Height = GridLength.Auto });
        shell.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        shell.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var menu = new MenuBar();
        var appMenu = new MenuBarItem { Title = "App" };
        appMenu.Items.Add(Command("Settings", async () => await EditSettings()));
        appMenu.Items.Add(Command("Categories", async () => await EditCategories()));
        appMenu.Items.Add(Command("Rescan folders", async () => await ScanAsync()));
        appMenu.Items.Add(Command("Load wallpaper settings…", LoadWallpaperSettings));
        appMenu.Items.Add(Command("Save wallpaper settings…", SaveWallpaperSettings));
        appMenu.Items.Add(new MenuFlyoutSeparator());
        appMenu.Items.Add(Command("Exit", ExitApp));
        menu.Items.Add(appMenu);
        var cycling = new MenuBarItem { Title = "Cycling" };
        cycling.Items.Add(Command("Start cycling", StartCycling));
        cycling.Items.Add(Command("Restart cycling", RestartCycling));
        cycling.Items.Add(Command("Stop cycling", StopCycling));
        cycling.Items.Add(Command("Next wallpaper", () => RunWallpaperOperation(() => Advance())));
        cycling.Items.Add(Command("Previous wallpaper", () => RunWallpaperOperation(Previous)));
        cycling.Items.Add(Command("Next in same category", () => RunWallpaperOperation(() => Advance(sameCategory: true))));
        cycling.Items.Add(Command("Previous in same category", () => RunWallpaperOperation(PreviousInCategory)));
        cycling.Items.Add(Command("Re-render current wallpaper", () => RunWallpaperOperation(RenderCurrent)));
        cycling.Items.Add(Command("Highlight current wallpaper", HighlightCurrentWallpaper));
        menu.Items.Add(cycling);
        var wallpaper = new MenuBarItem { Title = "Wallpaper" };
        wallpaperCommands = CreateWallpaperCommands();
        foreach (var command in wallpaperCommands)
            wallpaper.Items.Add(command);
        wallpaper.Items.Add(new MenuFlyoutSeparator());
        wallpaper.Items.Add(Command("Exclusions…", ShowExclusions));
        menu.Items.Add(wallpaper);
        shell.Children.Add(menu);

        var body = new Grid { Padding = new(12, 6, 12, 6) };
        body.ColumnDefinitions.Add(new() { Width = new(3, GridUnitType.Star), MinWidth = 210 });
        body.ColumnDefinitions.Add(new() { Width = new(10) });
        body.ColumnDefinitions.Add(new() { Width = new(7, GridUnitType.Star), MinWidth = 320 });
        Grid.SetRow(body, 1);
        shell.Children.Add(body);

        var sidebar = new Grid { RowSpacing = 8 };
        sidebar.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        sidebar.RowDefinitions.Add(new() { Height = new(16) });
        sidebar.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        body.Children.Add(sidebar);
        var columnDivider = ColumnDivider(change =>
        {
            var left = body.ColumnDefinitions[0];
            var right = body.ColumnDefinitions[2];
            double total = left.ActualWidth + right.ActualWidth;
            if (total <= left.MinWidth + right.MinWidth)
                return;
            double width = Math.Clamp(left.ActualWidth + change, left.MinWidth, total - right.MinWidth);
            left.Width = new(width, GridUnitType.Star);
            right.Width = new(total - width, GridUnitType.Star);
        });
        Grid.SetColumn(columnDivider, 1);
        body.Children.Add(columnDivider);
        var rowDivider = (Grid)((DataTemplate)Application.Current.Resources["PreviewDivider"]).LoadContent();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(rowDivider, "Resize browser and preview panes");
        ToolTipService.SetToolTip(rowDivider, "Drag to resize the browser and preview panes");
        double? dragStart = null;
        double startHeight = 0;
        rowDivider.PointerPressed += (_, args) =>
        {
            var point = args.GetCurrentPoint(sidebar);
            if (!point.Properties.IsLeftButtonPressed || !rowDivider.CapturePointer(args.Pointer))
                return;
            dragStart = point.Position.Y;
            startHeight = sidebar.RowDefinitions[0].ActualHeight;
            args.Handled = true;
        };
        rowDivider.PointerMoved += (_, args) =>
        {
            if (dragStart is not { } start)
                return;
            var top = sidebar.RowDefinitions[0];
            var bottom = sidebar.RowDefinitions[2];
            double total = top.ActualHeight + bottom.ActualHeight;
            if (total <= 170)
                return;
            double height = Math.Clamp(startHeight + args.GetCurrentPoint(sidebar).Position.Y - start, 100, total - 70);
            top.Height = new(height, GridUnitType.Star);
            bottom.Height = new(total - height, GridUnitType.Star);
            args.Handled = true;
        };
        rowDivider.PointerReleased += (_, args) => rowDivider.ReleasePointerCapture(args.Pointer);
        rowDivider.PointerCaptureLost += (_, _) => dragStart = null;
        Grid.SetRow(rowDivider, 1);
        sidebar.Children.Add(rowDivider);
        var browser = new Grid { RowSpacing = 4 };
        browser.RowDefinitions.Add(new() { Height = GridLength.Auto });
        browser.RowDefinitions.Add(new() { Height = GridLength.Auto });
        browser.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        sidebar.Children.Add(browser);

        var viewOptions = new StackPanel { Spacing = 4 };
        var view = Choices("Folders", "Categories");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(view, "Sidebar view");
        view.SelectedIndex = 0;
        var viewBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        viewBar.Children.Add(view);
        viewOptions.Children.Add(viewBar);
        viewOptions.Children.Add(categoryFilter);
        viewOptions.Children.Add(folderFilter);
        browser.Children.Add(viewOptions);

        var foldersBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var add = new Button { Content = "Add" };
        add.Click += async (_, _) =>
        {
            try { await AddFolder(); }
            catch (Exception ex) { message.Text = ex.Message; }
        };
        remove.Click += async (_, _) => await RemoveFolder();
        string[] folderSortLabels = ["Name A–Z", "Name Z–A", "Category", "Number of images"];
        string[] categorySortLabels = ["Name A–Z", "Name Z–A", "Number of images"];
        FolderSort[] categoryOrders = [FolderSort.Name, FolderSort.ReverseName, FolderSort.ImageCount];
        var sort = new ComboBox { ItemsSource = folderSortLabels };
        bool changingSortView = false;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(sort, "Sort sidebar");
        sort.SelectedIndex = (int)settings.FolderSort;
        sort.SelectionChanged += (_, _) =>
        {
            if (changingSortView || sort.SelectedIndex < 0)
                return;
            Run(() =>
            {
                if (view.SelectedIndex == 1)
                {
                    settings.CategorySort = categoryOrders[sort.SelectedIndex];
                    RefreshCategories();
                }
                else
                {
                    settings.FolderSort = (FolderSort)sort.SelectedIndex;
                    RefreshTree();
                }
                Save();
            });
        };
        foldersBar.Children.Add(add);
        foldersBar.Children.Add(remove);
        viewBar.Children.Add(sort);
        Grid.SetRow(foldersBar, 1);
        browser.Children.Add(foldersBar);
        var categoryBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Visibility = Visibility.Collapsed };
        addCategoryFiles.Click += async (_, _) =>
        {
            try { await AddCategoryWallpapers(); }
            catch (Exception ex) { message.Text = ex.Message; }
        };
        removeCategoryFiles.Click += async (_, _) =>
        {
            try { await RemoveCategoryWallpapers(); }
            catch (Exception ex) { message.Text = ex.Message; }
        };
        categoryBar.Children.Add(addCategoryFiles);
        categoryBar.Children.Add(removeCategoryFiles);
        Grid.SetRow(categoryBar, 1);
        browser.Children.Add(categoryBar);
        tree.ItemTemplate = (DataTemplate)Application.Current.Resources["FolderNodeTemplate"];
        tree.SelectionChanged += (_, _) =>
        {
            remove.IsEnabled = SelectedFolder is { } folder && settings.CanRemoveFolder(folder.Path);
            folderFilter.IsEnabled = SelectedFolder is not null;
            if (folderFilter.Visibility == Visibility.Visible && folderFilter.IsChecked == true)
                RefreshTable();
        };
        Grid.SetRow(tree, 2);
        browser.Children.Add(tree);
        Grid.SetRow(categoryList, 2);
        categoryList.Visibility = Visibility.Collapsed;
        browser.Children.Add(categoryList);
        view.SelectionChanged += (_, _) =>
        {
            bool showCategories = view.SelectedIndex == 1;
            changingSortView = true;
            sort.ItemsSource = showCategories ? categorySortLabels : folderSortLabels;
            sort.SelectedIndex = showCategories ? Math.Max(0, Array.IndexOf(categoryOrders, settings.CategorySort)) : (int)settings.FolderSort;
            changingSortView = false;
            tree.Visibility = foldersBar.Visibility = showCategories ? Visibility.Collapsed : Visibility.Visible;
            categoryList.Visibility = showCategories ? Visibility.Visible : Visibility.Collapsed;
            categoryBar.Visibility = categoryList.Visibility;
            categoryFilter.Visibility = categoryList.Visibility;
            folderFilter.Visibility = tree.Visibility;
            if (showCategories && categoryList.SelectedIndex < 0 && categoryList.Items.Count > 0)
                categoryList.SelectedIndex = 0;
            RefreshTable();
        };
        categoryList.SelectionChanged += (_, _) =>
        {
            if (refreshingCategories)
                return;
            UpdateCategoryFilter();
            if (categoryFilter.IsChecked == true)
                RefreshTable();
        };
        categoryFilter.Checked += (_, _) => RefreshTable();
        categoryFilter.Unchecked += (_, _) => RefreshTable();
        folderFilter.Checked += (_, _) => RefreshTable();
        folderFilter.Unchecked += (_, _) => RefreshTable();

        var editor = new StackPanel { Spacing = 6, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        editor.Children.Add(preview);
        editor.Children.Add(details);
        position.Header = "Wallpaper positioning";
        position.Items.Add("Default");
        foreach (var item in Enum.GetValues<Position>())
            position.Items.Add(PositionName(item));
        position.SelectionChanged += (_, _) =>
        {
            if (updating || SelectedPhoto is not { } photo || position.SelectedIndex < 0)
                return;
            var rule = settings.Image(photo.Path) with { Position = position.SelectedIndex == 0 ? null : (Position)(position.SelectedIndex - 1) };
            Run(() =>
            {
                var previous = settings.EffectivePosition(photo.Path);
                settings.Images[photo.Path] = rule;
                Save();
                RefreshTable();
                if (previous != settings.EffectivePosition(photo.Path) &&
                    cycles.Values.Any(cycle => StringComparer.OrdinalIgnoreCase.Equals(cycle.Current, photo.Path)))
                    _ = RunWallpaperOperation(RenderCurrent);
            });
        };
        orientation.Header = "Orientation";
        foreach (string item in new[] { "None", "EXIF", "Rotate 90° clockwise", "Rotate 90° anticlockwise", "Rotate 180°" })
            orientation.Items.Add(item);
        orientation.SelectionChanged += (_, _) =>
        {
            if (updating || SelectedPhoto is not { } photo || orientation.SelectedIndex < 0)
                return;
            var rule = ChangeOrientation(settings.Image(photo.Path), orientation.SelectedIndex);
            Run(() =>
            {
                settings.Images[photo.Path] = rule;
                Save();
                RefreshTable();
            });
        };
        editor.Children.Add(position);
        editor.Children.Add(orientation);
        wallpaperColours.Click += async (_, _) =>
        {
            try
            {
                if (SelectedPhoto is { } photo)
                    await ChangeWallpaperColours(photo);
            }
            catch (Exception ex) { message.Text = ex.Message; }
        };
        editor.Children.Add(wallpaperColours);
        var editorScroll = new ScrollViewer
        {
            Content = editor, VerticalScrollMode = ScrollMode.Enabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent)
        };
        EnableMouseWheel(editorScroll);
        tree.Loaded += (_, _) => EnableNestedMouseWheel(tree);
        categoryList.Loaded += (_, _) => EnableNestedMouseWheel(categoryList);
        Grid.SetRow(editorScroll, 2);
        sidebar.Children.Add(editorScroll);

        var main = new Grid { RowSpacing = 4 };
        main.RowDefinitions.Add(new() { Height = GridLength.Auto });
        main.RowDefinitions.Add(new() { Height = GridLength.Auto });
        main.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        Grid.SetColumn(main, 2);
        body.Children.Add(main);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        startButton.Click += (_, _) => StartCycling();
        restartButton.Click += (_, _) => RestartCycling();
        stopButton.Click += (_, _) => StopCycling();
        actions.Children.Add(startButton);
        actions.Children.Add(restartButton);
        actions.Children.Add(stopButton);
        actions.Children.Add(ActionButton("Previous", () => _ = RunWallpaperOperation(Previous)));
        actions.Children.Add(ActionButton("Next", () => _ = RunWallpaperOperation(() => Advance())));
        actions.Children.Add(ActionButton("Re-render", () => _ = RunWallpaperOperation(RenderCurrent)));
        actions.Children.Add(monitor);
        monitor.SelectionChanged += (_, _) => RefreshBold();
        main.Children.Add(new ScrollViewer
        {
            Content = actions, HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        });
        DefineTableColumns(headers);
        Grid.SetRow(headers, 1);
        main.Children.Add(headers);
        list.SelectionMode = ListViewSelectionMode.Extended;
        list.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        list.SelectionChanged += (_, _) =>
        {
            if (!refreshingWallpaperTable)
                WallpaperSelectionChanged();
        };
        list.ContextFlyout = CreateWallpaperFlyout();
        UpdateWallpaperCommands(wallpaperCommands);
        Grid.SetRow(list, 2);
        main.Children.Add(list);

        var status = new Grid { Padding = new(12, 8, 12, 8), ColumnSpacing = 14 };
        status.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        status.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        message.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(message, 1);
        status.Children.Add(countdown);
        status.Children.Add(message);
        Grid.SetRow(status, 2);
        shell.Children.Add(status);
        Grid.SetRowSpan(busyOverlay, shell.RowDefinitions.Count);
        shell.Children.Add(busyOverlay);
        adjustableText.AddRange([countdown, message, details]);
        adjustableControls.AddRange([menu, add, remove, sort, tree, view, categoryList, categoryFilter, folderFilter,
            addCategoryFiles, removeCategoryFiles, list, monitor, position, orientation, wallpaperColours]);
        adjustableControls.AddRange(actions.Children.OfType<Button>());
        Content = shell;
        ApplyAppearance();
        RefreshHeaders();
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer, object> wheelEnabled = new();

    private void EnableNestedMouseWheel(DependencyObject root)
    {
        if (root is ScrollViewer scroll)
            EnableMouseWheel(scroll);
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            EnableNestedMouseWheel(VisualTreeHelper.GetChild(root, i));
    }

    private void EnableMouseWheel(ScrollViewer scroll)
    {
        if (wheelEnabled.TryGetValue(scroll, out _))
            return;
        wheelEnabled.Add(scroll, new object());
        scroll.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, args) =>
        {
            var properties = args.GetCurrentPoint(scroll).Properties;
            if (properties.IsHorizontalMouseWheel || scroll.ScrollableHeight <= 0)
                return;
            double offset = Math.Clamp(scroll.VerticalOffset - properties.MouseWheelDelta * 0.4, 0, scroll.ScrollableHeight);
            scroll.ChangeView(null, offset, null, disableAnimation: true);
            args.Handled = true;
        }), true);
    }

    private void UpdateCyclingButtons()
    {
        startButton.IsEnabled = restartButton.IsEnabled = !settings.IntervalEnabled;
        stopButton.IsEnabled = settings.IntervalEnabled;
    }

    private Thumb ColumnDivider(Action<double> resize)
    {
        var divider = new Thumb
        {
            Template = (ControlTemplate)Application.Current.Resources["VerticalDivider"]
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(divider, "Resize folder and wallpaper panes");
        divider.DragDelta += (_, args) => resize(args.HorizontalChange);
        return divider;
    }

    private void ApplyAppearance()
    {
        shell.RequestedTheme = Enum.TryParse<ElementTheme>(settings.Theme, out var theme) ? theme : ElementTheme.Default;
        foreach (var text in adjustableText)
            text.FontSize = settings.FontSize;
        foreach (var control in adjustableControls)
            control.FontSize = settings.FontSize;
    }

    private MenuFlyoutItem Command(string label, Action action)
    {
        var item = new MenuFlyoutItem { Text = label };
        item.Click += (_, _) => Run(action);
        return item;
    }

    private MenuFlyoutItem Command(string label, Func<Task> action)
    {
        var item = new MenuFlyoutItem { Text = label };
        item.Click += async (_, _) =>
        {
            try { await action(); }
            catch (Exception ex) { message.Text = ex.Message; }
        };
        return item;
    }

    private Button ActionButton(string label, Action action)
    {
        var button = new Button { Content = label };
        button.Click += (_, _) => Run(action);
        return button;
    }

    private static ComboBox Choices(params string[] labels)
    {
        var combo = new ComboBox();
        foreach (string label in labels)
            combo.Items.Add(label);
        return combo;
    }

    private static string PositionName(Position item) => item switch
    {
            Position.Center => "Centre",
            Position.FullHeight => "Full height",
        Position.FullWidth => "Full width",
        _ => item.ToString()
    };

    private async Task AddFolder()
    {
        if (scanning)
        {
            message.Text = "Wait for the current folder scan to finish.";
            return;
        }
        var picker = new Microsoft.Windows.Storage.Pickers.FolderPicker(AppWindow.Id);
        var result = await picker.PickSingleFolderAsync();
        if (result is null)
            return;
        var path = Path.TrimEndingDirectorySeparator(result.Path);
        Folder? added;
        string[] importedImages;
        using (ShowBusyCursor())
        {
            if (activeScan is { IsCompleted: false } pending)
                await pending;
            if (exiting || settings.Roots.Contains(path, StringComparer.OrdinalIgnoreCase))
                return;
            var existingImages = byPath.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            settings.Roots.Add(path);
            Save();
            await ScanAsync();
            added = roots.FirstOrDefault(folder => StringComparer.OrdinalIgnoreCase.Equals(folder.Path, path));
            importedImages = byPath.Keys.Where(image => !existingImages.Contains(image) && IsUnderFolder(image, path)).ToArray();
        }
        if (added is not null && !exiting)
            await OfferFolderCategories(added, importedImages);
    }

    private async Task RemoveFolder()
    {
        if (tree.SelectedNode?.Content is not FrameworkElement { Tag: Folder folder })
            return;
        var prompt = new TextBlock
        {
            Text = $"Remove {folder.Path} and its subfolders from the library? The image files will stay on disk.",
            TextWrapping = TextWrapping.Wrap
        };
        if (await Dialog("Remove folder?", prompt, primaryButtonText: "Remove folder") != ContentDialogResult.Primary)
            return;
        IEnumerable<string> LibraryCategories() => byPath.Keys.Concat(settings.ExcludedWallpapers).Select(settings.Category);
        var before = LibraryCategories().ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (settings.RemoveFolder(folder.Path))
        {
            Run(Save);
            await ScanAsync();
            before.ExceptWith(LibraryCategories());
            before.Remove(Settings.DefaultCategory);
            if (before.Count == 0 || exiting)
                return;
            var panel = new StackPanel { Spacing = 4 };
            panel.Children.Add(new TextBlock { Text = "These categories are now empty. Tick the ones you want to remove.", TextWrapping = TextWrapping.Wrap });
            foreach (string category in before.Order(StringComparer.CurrentCultureIgnoreCase))
                panel.Children.Add(new CheckBox { Content = category });
            if (await Dialog("Remove empty categories?", new ScrollViewer { Content = panel, MaxHeight = 380 },
                    primaryButtonText: "Remove selected") != ContentDialogResult.Primary)
                return;
            foreach (var item in panel.Children.OfType<CheckBox>().Where(item => item.IsChecked == true))
            {
                var category = (string)item.Content;
                if (!LibraryCategories().Contains(category, StringComparer.OrdinalIgnoreCase))
                    settings.RemoveCategory(category);
            }
            Save();
            RefreshTable();
            RefreshTree();
        }
    }

    private IEnumerable<Folder> SortFolders(IEnumerable<Folder> folders)
    {
        static string Name(Folder folder) => new DirectoryInfo(folder.Path).Name;
        return settings.FolderSort switch
        {
            FolderSort.ReverseName => folders.OrderByDescending(Name, StringComparer.CurrentCultureIgnoreCase),
            FolderSort.Category => folders.OrderBy(folder => folderCategories.GetValueOrDefault(folder.Path, Settings.DefaultCategory), StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(Name, StringComparer.CurrentCultureIgnoreCase),
            FolderSort.ImageCount => folders.OrderByDescending(folder => folder.ImageCount)
                .ThenBy(Name, StringComparer.CurrentCultureIgnoreCase),
            _ => folders.OrderBy(Name, StringComparer.CurrentCultureIgnoreCase)
        };
    }

    private void RefreshTree()
    {
        var expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var selected = (tree.SelectedNode?.Content as FrameworkElement)?.Tag as Folder;
        void Remember(TreeViewNode node)
        {
            if (node.IsExpanded && node.Content is FrameworkElement { Tag: Folder folder })
                expanded.Add(folder.Path);
            foreach (var child in node.Children)
                Remember(child);
        }
        foreach (var node in tree.RootNodes)
            Remember(node);
        tree.RootNodes.Clear();
        TreeViewNode? selectedNode = null;
        TreeViewNode CreateNode(Folder folder)
        {
            bool enabled = settings.FolderEnabled(folder.Path);
            var label = new TextBlock
            {
                Text = $"{new DirectoryInfo(folder.Path).Name} ({folder.ImageCount}){(enabled ? "" : " · Disabled")}",
                Tag = folder,
                FontSize = settings.FontSize
            };
            ToolTipService.SetToolTip(label, folder.Path);
            var menu = new MenuFlyout();
            menu.Items.Add(Command(enabled ? "Disable folder" : "Enable folder", () =>
            {
                var rule = settings.Folders.GetValueOrDefault(folder.Path) ?? new();
                settings.Folders[folder.Path] = rule with { Enabled = !enabled };
                Save();
                RefreshTree();
            }));
            label.ContextFlyout = menu;
            var node = new TreeViewNode
            {
                Content = label,
                IsExpanded = settings.AlwaysExpandFolderTree || expanded.Contains(folder.Path)
            };
            foreach (var child in SortFolders(folder.Children))
                node.Children.Add(CreateNode(child));
            if (selected?.Path == folder.Path)
                selectedNode = node;
            return node;
        }
        foreach (var folder in SortFolders(roots))
            tree.RootNodes.Add(CreateNode(folder));
        if (selectedNode is not null)
            tree.SelectedNode = selectedNode;
        remove.IsEnabled = selectedNode?.Content is FrameworkElement { Tag: Folder active } && settings.CanRemoveFolder(active.Path);
    }

    private static void DefineTableColumns(Grid grid)
    {
        foreach (double weight in new[] { 3.0, 2.0, 1.4, 1.3, 1.5 })
            grid.ColumnDefinitions.Add(new() { Width = new(weight, GridUnitType.Star) });
    }

    private void RefreshHeaders()
    {
        headers.Children.Clear();
        for (int index = 0; index < Columns.Length; index++)
        {
            int column = index;
            var label = Columns[index];
            if (settings.TableColumn == index)
                label += settings.Descending ? " ↓" : " ↑";
            var button = ActionButton(label, () =>
            {
                settings.Descending = settings.TableColumn == column && !settings.Descending;
                settings.TableColumn = column;
                Save();
                RefreshHeaders();
                RefreshTable();
            });
            button.FontSize = settings.FontSize;
            Grid.SetColumn(button, index);
            headers.Children.Add(button);
        }
    }

    private (int Width, int Height) Dimensions(Photo photo)
    {
        var rule = settings.Image(photo.Path);
        bool swap = rule.QuarterTurns % 2 != 0;
        if (rule.Exif && photo.ExifOrientation is >= 5 and <= 8)
            swap = !swap;
        return swap ? (photo.Height, photo.Width) : (photo.Width, photo.Height);
    }

    private string OrientationName(Photo photo)
    {
        var (width, height) = Dimensions(photo);
        return width == height ? "Square" : width > height ? "Landscape" : "Portrait";
    }

    private void RefreshTable()
    {
        RefreshCategories();
        folderCategories = photos.GroupBy(photo => photo.Folder, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Select(photo => settings.Category(photo.Path))
                .Order(StringComparer.CurrentCultureIgnoreCase).First(), StringComparer.OrdinalIgnoreCase);
        var selection = SelectedWallpapers().Select(photo => photo.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        IOrderedEnumerable<Photo> Sort<TKey>(Func<Photo, TKey> key, IComparer<TKey>? comparer = null) =>
            settings.Descending ? photos.OrderByDescending(key, comparer) : photos.OrderBy(key, comparer);
        var rows = settings.TableColumn switch
        {
            1 => Sort(photo => settings.Category(photo.Path), StringComparer.CurrentCultureIgnoreCase),
            2 => Sort(photo =>
            {
                var (width, height) = Dimensions(photo);
                return ((long)width * height, width, height);
            }),
            3 => Sort(OrientationName, StringComparer.CurrentCultureIgnoreCase),
            4 => Sort(PositioningName, StringComparer.CurrentCultureIgnoreCase),
            _ => Sort(photo => photo.Name, StringComparer.CurrentCultureIgnoreCase)
        };
        var sorted = rows.ThenBy(photo => photo.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        ordered = sorted.Select(photo => photo.Path).ToList();
        string? category = categoryFilter.Visibility == Visibility.Visible && categoryFilter.IsChecked == true ? SelectedCategory : null;
        string? folder = folderFilter.Visibility == Visibility.Visible && folderFilter.IsChecked == true ? SelectedFolder?.Path : null;
        refreshingWallpaperTable = true;
        list.Items.Clear();
        foreach (var photo in sorted)
        {
            if (settings.ExcludedWallpapers.Contains(photo.Path))
                continue;
            if (category is not null && !StringComparer.OrdinalIgnoreCase.Equals(settings.Category(photo.Path), category))
                continue;
            if (folder is not null && !StringComparer.OrdinalIgnoreCase.Equals(photo.Folder, folder))
                continue;
            var (width, height) = Dimensions(photo);
            var line = new Grid { ColumnSpacing = 4 };
            DefineTableColumns(line);
            string[] values = [photo.Name, settings.Category(photo.Path), $"{width} × {height}", OrientationName(photo), PositioningName(photo)];
            for (int i = 0; i < values.Length; i++)
            {
                var cell = new TextBlock { Text = values[i], TextTrimming = TextTrimming.CharacterEllipsis, FontSize = settings.FontSize };
                Grid.SetColumn(cell, i);
                line.Children.Add(cell);
            }
            var row = new ListViewItem { Content = line, Tag = photo, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            row.RightTapped += (_, _) =>
            {
                if (!list.SelectedItems.Contains(row) && list.SelectedItems.Count <= 1)
                {
                    list.SelectedItems.Clear();
                    list.SelectedItems.Add(row);
                }
            };
            row.DoubleTapped += (_, _) =>
            {
                if (list.SelectedItems.Count == 1)
                    _ = RunWallpaperOperation(() => SetPhoto(photo));
            };
            ToolTipService.SetToolTip(row, photo.Path);
            list.Items.Add(row);
            if (selection.Contains(photo.Path))
                list.SelectedItems.Add(row);
        }
        refreshingWallpaperTable = false;
        WallpaperSelectionChanged();
        refreshExclusions?.Invoke();
        RefreshBold();
    }

    private string PositioningName(Photo photo)
    {
        string effective = PositionName(settings.EffectivePosition(photo.Path));
        return settings.Image(photo.Path).Position is null ? $"Default ({effective})" : effective;
    }

    private void RefreshCategories()
    {
        var rows = settings.SortedCategories(photos.Select(photo => photo.Path), StringComparer.CurrentCultureIgnoreCase)
            .Select(category => (category.Name, Label: $"{category.Name} ({category.ImageCount:N0})")).ToArray();
        if (categoryList.Items.Cast<ListViewItem>().Select(item => ((string)item.Tag, (string)item.Content)).SequenceEqual(rows))
            return;

        var selected = SelectedCategory;
        refreshingCategories = true;
        categoryList.Items.Clear();
        foreach (var (name, label) in rows)
        {
            var item = new ListViewItem { Tag = name, Content = label };
            categoryList.Items.Add(item);
            if (StringComparer.OrdinalIgnoreCase.Equals(name, selected))
                categoryList.SelectedItem = item;
        }
        if (categoryList.SelectedItem is null && categoryList.Visibility == Visibility.Visible)
            categoryList.SelectedIndex = 0;
        refreshingCategories = false;
        UpdateCategoryFilter();
    }

    private void UpdateCategoryFilter()
    {
        var category = SelectedCategory;
        categoryFilter.IsEnabled = category is not null;
        addCategoryFiles.IsEnabled = category is not null;
        removeCategoryFiles.IsEnabled = category is not null &&
            photos.Any(photo => StringComparer.OrdinalIgnoreCase.Equals(settings.Category(photo.Path), category));
        ToolTipService.SetToolTip(categoryFilter, category);
    }

    private void RefreshBold(Display[]? displays = null)
    {
        string? current = CurrentWallpaperForSelection(displays);
        foreach (var row in list.Items.Cast<ListViewItem>())
        {
            bool active = row.Tag is Photo photo && StringComparer.OrdinalIgnoreCase.Equals(photo.Path, current);
            var weight = active ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal;
            if (row.Content is Grid grid)
                foreach (var cell in grid.Children.OfType<TextBlock>())
                    cell.FontWeight = weight;
        }
    }

    private string? CurrentWallpaperForSelection(Display[]? displays = null)
    {
        string? current = SelectedMonitor is { } id && cycles.TryGetValue(id, out var cycle) ? cycle.Current : null;
        if (displays is not null && Spanning(displays))
            current = cycles[displays[0].Id].Current;
        else if (monitor.Items.FirstOrDefault() is ComboBoxItem { Tag: string primaryId } &&
            cycles.TryGetValue(primaryId, out var primary) && primary.Current is { } path &&
            settings.EffectivePosition(path) == Position.Span)
            current = path;
        return current;
    }

    private void HighlightCurrentWallpaper()
    {
        string? path = CurrentWallpaperForSelection();
        if (path is null || !byPath.ContainsKey(path))
        {
            message.Text = "The current wallpaper is not in the library.";
            return;
        }
        if (categoryFilter.Visibility == Visibility.Visible && categoryFilter.IsChecked == true &&
            !StringComparer.OrdinalIgnoreCase.Equals(SelectedCategory, settings.Category(path)))
            categoryFilter.IsChecked = false;
        if (folderFilter.Visibility == Visibility.Visible && folderFilter.IsChecked == true &&
            !StringComparer.OrdinalIgnoreCase.Equals(SelectedFolder?.Path, Path.GetDirectoryName(path)))
            folderFilter.IsChecked = false;
        var row = list.Items.Cast<ListViewItem>().FirstOrDefault(item =>
            item.Tag is Photo photo && StringComparer.OrdinalIgnoreCase.Equals(photo.Path, path));
        if (row is null)
            return;
        list.SelectedItems.Clear();
        list.SelectedItems.Add(row);
        list.ScrollIntoView(row);
        list.Focus(FocusState.Programmatic);
    }

    private async Task UpdatePreview()
    {
        int request = ++previewRequest;
        var photo = SelectedPhoto;
        preview.Source = null;
        position.IsEnabled = orientation.IsEnabled = wallpaperColours.IsEnabled = photo is not null;
        details.Text = "";
        if (photo is null)
            return;
        var rule = settings.Image(photo.Path);
        details.Text = PreviewDetails(photo);
        updating = true;
        position.SelectedIndex = rule.Position is { } value ? (int)value + 1 : 0;
        orientation.SelectedIndex = rule.QuarterTurns == 0 ? rule.Exif ? 1 : 0 : -1;
        orientation.PlaceholderText = rule.QuarterTurns == 0 ? "Orientation" :
            $"{(rule.Exif ? "EXIF" : "As stored")} + {rule.QuarterTurns * 90}°";
        updating = false;
        try
        {
            var loading = Task.Run(() => RenderThumbnail(photo.Path, rule));
            await Task.WhenAny(loading, Task.Delay(150));
            using var busy = !loading.IsCompleted && request == previewRequest && !exiting ? ShowBusyCursor() : null;
            var bytes = await loading;
            if (request != previewRequest || exiting)
                return;
            using var stream = new MemoryStream(bytes);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
            if (request == previewRequest)
                preview.Source = bitmap;
        }
        catch (Exception ex)
        {
            if (request == previewRequest)
                message.Text = $"Could not load preview. {ex.Message}";
        }
    }

    private string PreviewDetails(Photo photo)
    {
        var (width, height) = Dimensions(photo);
        return $"{photo.Name}\n{photo.Bytes / 1024.0:N2} KiB · {width} × {height}\n{photo.Depth}-bit · {photo.Format}" +
            $"\nEXIF orientation: {ExifOrientationName(photo.ExifOrientation)}";
    }

    private static byte[] RenderThumbnail(string path, ImageRule rule)
    {
        using var output = new MemoryStream();
        using var image = DesktopWallpaper.LoadOriented(path, rule);
        double ratio = Math.Min(1, 480.0 / Math.Max(image.Width, image.Height));
        using var thumbnail = new System.Drawing.Bitmap(Math.Max(1, (int)(image.Width * ratio)),
            Math.Max(1, (int)(image.Height * ratio)));
        using (var graphics = System.Drawing.Graphics.FromImage(thumbnail))
        {
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(image, 0, 0, thumbnail.Width, thumbnail.Height);
        }
        thumbnail.Save(output, System.Drawing.Imaging.ImageFormat.Png);
        return output.ToArray();
    }

    private static string ExifOrientationName(int? orientation) => orientation switch
    {
        null => "None",
        1 => "Normal",
        2 => "Mirrored horizontally",
        3 => "Rotated 180°",
        4 => "Mirrored vertically",
        5 => "Transposed",
        6 => "Rotated 90° clockwise",
        7 => "Transverse",
        8 => "Rotated 90° anticlockwise",
        _ => $"Unrecognised value ({orientation})"
    };

    private async Task ChangeCategory(Photo[] selected)
    {
        var names = settings.CategoryNames.Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        var input = Choices(names);
        input.Header = selected.Length == 1 ? selected[0].Name : $"{selected.Length:N0} selected wallpapers";
        string firstCategory = settings.Category(selected[0].Path);
        if (selected.All(photo => StringComparer.OrdinalIgnoreCase.Equals(settings.Category(photo.Path), firstCategory)))
            input.SelectedIndex = Array.FindIndex(names, name => StringComparer.OrdinalIgnoreCase.Equals(name, firstCategory));
        if (await Dialog("Wallpaper category", input) != ContentDialogResult.Primary || input.SelectedItem is not string category)
            return;
        foreach (var photo in selected)
            settings.AssignCategory(photo.Path, category);
        Save();
        RefreshTable();
        RefreshTree();
    }

    private async Task OfferFolderCategories(Folder root, IReadOnlyList<string> importedImages)
    {
        var folders = FolderPaths(root).Select(path => (Path: path, Name: new DirectoryInfo(path).Name)).ToArray();
        var existing = settings.CategoryNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var counts = folders.CountBy(folder => folder.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(StringComparer.OrdinalIgnoreCase);
        var panel = new StackPanel { Spacing = 8 };
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var rows = new List<(string Path, string Name, CheckBox Include, ComboBox? Choice, TextBox? Rename)>();
        panel.Children.Add(new TextBlock
        {
            Text = "Tick the folders whose wallpapers you want to categorise. Matching names can share a category or use a new name.",
            TextWrapping = TextWrapping.Wrap
        });
        foreach (var (path, name) in folders)
        {
            string label = path == root.Path ? name : Path.Combine(folders[0].Name, Path.GetRelativePath(root.Path, path));
            var include = new CheckBox { Content = label };
            panel.Children.Add(include);
            if (!existing.Contains(name) && counts[name] == 1)
            {
                rows.Add((path, name, include, null, null));
                continue;
            }
            var choice = Choices($"Merge into {name}", "Rename new category");
            choice.SelectedIndex = 0;
            choice.Visibility = Visibility.Collapsed;
            var rename = new TextBox { Header = "New category name", Visibility = Visibility.Collapsed };
            void UpdateFields()
            {
                choice.Visibility = include.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                rename.Visibility = include.IsChecked == true && choice.SelectedIndex == 1
                    ? Visibility.Visible : Visibility.Collapsed;
            }
            include.Checked += (_, _) => UpdateFields();
            include.Unchecked += (_, _) => UpdateFields();
            choice.SelectionChanged += (_, _) => UpdateFields();
            panel.Children.Add(choice);
            panel.Children.Add(rename);
            rows.Add((path, name, include, choice, rename));
        }
        panel.Children.Insert(1, feedback);
        var assignments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Validate(ContentDialogButtonClickEventArgs args)
        {
            assignments.Clear();
            var selected = rows.Where(row => row.Include.IsChecked == true).ToArray();
            var reserved = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
            reserved.UnionWith(selected.Where(row => row.Choice?.SelectedIndex != 1).Select(row => row.Name));
            foreach (var row in selected)
            {
                string category = row.Name;
                if (row.Rename is { } rename && row.Choice?.SelectedIndex == 1)
                {
                    category = rename.Text.Trim();
                    if (category.Length == 0 || !reserved.Add(category))
                    {
                        args.Cancel = true;
                        feedback.Text = $"Enter a unique category name for {row.Include.Content}.";
                        rename.Focus(FocusState.Programmatic);
                        return;
                    }
                }
                assignments.Add(row.Path, category);
            }
        }
        if (await Dialog("Assign categories from folder names?", new ScrollViewer { Content = panel, MaxHeight = 380 }, Validate) != ContentDialogResult.Primary)
            return;
        settings.AssignFolderCategories(importedImages, assignments);
        Save();
        RefreshTable();
        RefreshTree();
    }

    private async Task EditCategories()
    {
        var draft = settings.CategoryNames.ToDictionary(name => name, settings.CategoryEnabled, StringComparer.OrdinalIgnoreCase);
        var counts = settings.ImageCategories.Values.CountBy(category => category, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(StringComparer.OrdinalIgnoreCase);
        var changes = new List<Action>();
        string? pendingRemoval = null;
        string? pendingRename = null;
        var panel = new StackPanel { Spacing = 8 };
        var name = new TextBox { Header = "New category name" };
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var rows = new StackPanel { Spacing = 4 };
        void RefreshRows()
        {
            rows.Children.Clear();
            foreach (var category in draft.Keys.Order(StringComparer.CurrentCultureIgnoreCase))
            {
                if (StringComparer.OrdinalIgnoreCase.Equals(category, pendingRename))
                {
                    var editor = new StackPanel { Spacing = 6 };
                    var newName = new TextBox { Header = $"Rename {category}", Text = category };
                    var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    buttons.Children.Add(ActionButton("Apply name", () =>
                    {
                        string target = newName.Text.Trim();
                        if (target.Length == 0 || (!StringComparer.OrdinalIgnoreCase.Equals(target, category) && draft.ContainsKey(target)))
                        {
                            feedback.Text = "Enter a unique category name.";
                            return;
                        }
                        bool enabled = draft[category];
                        draft.Remove(category);
                        draft.Add(target, enabled);
                        if (counts.Remove(category, out int count))
                            counts[target] = count;
                        changes.Add(() => settings.RenameCategory(category, target));
                        pendingRename = null;
                        feedback.Text = "";
                        RefreshRows();
                    }));
                    buttons.Children.Add(ActionButton("Cancel rename", () =>
                    {
                        pendingRename = null;
                        RefreshRows();
                    }));
                    editor.Children.Add(newName);
                    editor.Children.Add(buttons);
                    rows.Children.Add(editor);
                    continue;
                }
                if (StringComparer.OrdinalIgnoreCase.Equals(category, pendingRemoval))
                {
                    var confirmation = new StackPanel { Spacing = 6 };
                    int count = counts.GetValueOrDefault(category);
                    confirmation.Children.Add(new TextBlock { Text = $"Remove the category “{category}”?", TextWrapping = TextWrapping.Wrap });
                    ComboBox? destination = null;
                    if (count > 0)
                    {
                        var alternatives = draft.Keys.Where(other => !StringComparer.OrdinalIgnoreCase.Equals(other, category) &&
                            !StringComparer.OrdinalIgnoreCase.Equals(other, Settings.DefaultCategory))
                            .Order(StringComparer.CurrentCultureIgnoreCase).Prepend(Settings.DefaultCategory).ToArray();
                        destination = Choices(alternatives);
                        destination.Header = $"Move wallpapers to ({count:N0})";
                        destination.SelectedIndex = 0;
                        confirmation.Children.Add(destination);
                    }
                    var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    buttons.Children.Add(ActionButton("Confirm removal", () =>
                    {
                        var target = destination?.SelectedItem as string ?? Settings.DefaultCategory;
                        changes.Add(() => settings.RemoveCategory(category, target));
                        counts[target] = counts.GetValueOrDefault(target) + count;
                        counts.Remove(category);
                        draft.Remove(category);
                        pendingRemoval = null;
                        RefreshRows();
                    }));
                    buttons.Children.Add(ActionButton("Keep category", () =>
                    {
                        pendingRemoval = null;
                        RefreshRows();
                    }));
                    confirmation.Children.Add(buttons);
                    rows.Children.Add(confirmation);
                    continue;
                }
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                var enabled = Toggle(category, draft[category]);
                enabled.Checked += (_, _) => draft[category] = true;
                enabled.Unchecked += (_, _) => draft[category] = false;
                row.Children.Add(enabled);
                if (!StringComparer.OrdinalIgnoreCase.Equals(category, Settings.DefaultCategory))
                {
                    row.Children.Add(ActionButton("Rename", () => { pendingRename = category; pendingRemoval = null; RefreshRows(); }));
                    row.Children.Add(ActionButton("Remove", () => { pendingRemoval = category; pendingRename = null; RefreshRows(); }));
                }
                rows.Children.Add(row);
            }
        }
        panel.Children.Add(name);
        panel.Children.Add(ActionButton("Create category", () =>
        {
            var category = name.Text.Trim();
            if (category.Length == 0 || !draft.TryAdd(category, true))
            {
                feedback.Text = "Enter a unique category name.";
                return;
            }
            name.Text = feedback.Text = "";
            changes.Add(() => settings.AddCategory(category));
            RefreshRows();
        }));
        panel.Children.Add(feedback);
        panel.Children.Add(new TextBlock { Text = "Tick categories to include them in cycling. Select Save to apply your changes.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(rows);
        RefreshRows();
        if (await Dialog("Manage categories", new ScrollViewer { Content = panel, MaxHeight = 480 }) != ContentDialogResult.Primary)
            return;
        foreach (var change in changes)
            change();
        foreach (var (category, enabled) in draft)
            settings.Categories[category] = enabled;
        Save();
        RefreshTable();
        RefreshTree();
    }

    private async Task<ContentDialogResult> Dialog(string title, UIElement content,
        Action<ContentDialogButtonClickEventArgs>? validate = null, string primaryButtonText = "Save")
    {
        var dialog = new ContentDialog
        {
            XamlRoot = shell.XamlRoot,
            RequestedTheme = shell.RequestedTheme,
            Title = title,
            Content = content,
            PrimaryButtonText = primaryButtonText,
            CloseButtonText = "Cancel"
        };
        if (validate is not null)
            dialog.PrimaryButtonClick += (_, args) => validate(args);
        dialog.Opened += (_, _) => EnableNestedMouseWheel(content);
        return await dialog.ShowAsync();
    }
}
