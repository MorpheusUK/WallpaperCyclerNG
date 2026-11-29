using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using Windows.Media.Playback;
using WallpaperCycler.Core;

namespace WallpaperCycler.App;

internal sealed partial class MainWindow
{
    private async Task EditSettings()
    {
        var defaultPosition = Choices(Enum.GetValues<Position>().Select(PositionName).ToArray());
        defaultPosition.Header = "Default wallpaper positioning";
        defaultPosition.SelectedIndex = (int)settings.Position;
        var colorPicker = MakeColourPicker(settings.Background);
        var textColourPicker = MakeColourPicker(settings.IconTextColour ?? "#FFFFFF");
        var windowsIconColour = Toggle("Use Windows' desktop icon text colour", settings.IconTextColour is null);
        var backgroundExpander = new Expander { Header = "Wallpaper background colour", Content = colorPicker };
        var textColourExpander = new Expander { Header = "Desktop icon text colour", Content = textColourPicker };
        var start = Toggle("Start with Windows", settings.StartWithWindows);
        var trayStartup = Choices("Main window open", "Minimised to tray");
        trayStartup.Header = "On startup";
        trayStartup.SelectedIndex = settings.StartInTray ? 1 : 0;
        var startCycling = Toggle("Start cycling when the app opens", settings.CyclingEnabledAtLaunch());
        var rerender = Toggle("Re-render current wallpaper when the app opens", settings.RerenderOnLaunch);
        var displayChange = Toggle("Re-render when display settings change", settings.RerenderOnDisplayChange);
        var watchFolders = Toggle("Monitor library folders for image changes", settings.WatchFolders);
        var folderNotifications = Toggle("Show notifications for monitored folder changes", settings.FolderChangeNotifications);
        folderNotifications.IsEnabled = settings.WatchFolders;
        watchFolders.Checked += (_, _) => folderNotifications.IsEnabled = true;
        watchFolders.Unchecked += (_, _) => folderNotifications.IsEnabled = false;
        var autoBackground = Toggle("Calculate wallpaper background colour from the image", settings.AutomaticBackground);
        var autoIconText = Toggle("Choose contrasting desktop icon text from the image where Windows allows it", settings.AutomaticIconText);
        void UpdateColourControls()
        {
            backgroundExpander.IsEnabled = autoBackground.IsChecked != true;
            windowsIconColour.IsEnabled = autoIconText.IsChecked != true;
            textColourExpander.IsEnabled = autoIconText.IsChecked != true && windowsIconColour.IsChecked != true;
        }
        autoBackground.Checked += (_, _) => UpdateColourControls();
        autoBackground.Unchecked += (_, _) => UpdateColourControls();
        autoIconText.Checked += (_, _) => UpdateColourControls();
        autoIconText.Unchecked += (_, _) => UpdateColourControls();
        windowsIconColour.Checked += (_, _) => UpdateColourControls();
        windowsIconColour.Unchecked += (_, _) => UpdateColourControls();
        UpdateColourControls();
        var rerenderDelay = new NumberBox
        {
            Header = "Re-render delay in seconds", Minimum = 0, Maximum = 86400,
            Value = settings.RerenderDelaySeconds, IsEnabled = settings.RerenderOnLaunch
        };
        rerender.Checked += (_, _) => rerenderDelay.IsEnabled = true;
        rerender.Unchecked += (_, _) => rerenderDelay.IsEnabled = false;
        var atSignIn = Toggle("Cycle at Windows sign-in when the app starts with Windows", settings.AtSignIn);
        var oncePerDay = Toggle("Only once per day at Windows sign-in", settings.OncePerSignInDay);
        oncePerDay.Margin = new Thickness(20, 0, 0, 0);
        oncePerDay.IsEnabled = settings.AtSignIn;
        atSignIn.Checked += (_, _) => oncePerDay.IsEnabled = true;
        atSignIn.Unchecked += (_, _) => oncePerDay.IsEnabled = false;
        var intervalEnabled = Toggle("Enable scheduled cycling", settings.IntervalEnabled);
        var schedule = Choices("Repeat at an interval", "At specific times each day");
        schedule.Header = "Cycle schedule";
        schedule.SelectedIndex = settings.DailyTimes.Count == 0 ? 0 : 1;
        var amount = new NumberBox { Header = "Interval", Value = settings.IntervalAmount ?? settings.IntervalHours };
        var unit = Choices("Seconds", "Minutes", "Hours", "Days");
        unit.Header = "Unit";
        unit.SelectedIndex = (int)settings.IntervalUnit;
        var times = new TextBox
        {
            Header = "Times (24-hour clock, separated by commas)",
            PlaceholderText = "08:00, 18:30",
            Text = string.Join(", ", settings.DailyTimes.Select(time => time.ToString("HH:mm", CultureInfo.InvariantCulture)))
        };
        void UpdateScheduleFields()
        {
            amount.Visibility = unit.Visibility = schedule.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            times.Visibility = schedule.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        }
        schedule.SelectionChanged += (_, _) => UpdateScheduleFields();
        UpdateScheduleFields();
        var switchCategories = Toggle("Switch categories on each cycle", settings.SwitchCategories);
        var notify = Toggle("Show a notification when the wallpaper cycles", settings.CycleNotification);
        var sound = Toggle("Play a sound when the wallpaper cycles", settings.CycleSound);
        var soundChoice = Choices("Asterisk (default)", "Beep", "Exclamation", "Critical stop", "Ding", "Custom WAV file");
        soundChoice.Header = "Cycle sound";
        soundChoice.SelectedIndex = (int)settings.SelectedCycleSound;
        string? soundPath = settings.CycleSoundPath;
        var soundFile = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var browseSound = new Button { Content = "Browse for a WAV file" };
        var previewIcon = new SymbolIcon(Symbol.Play);
        var previewSound = new Button { Content = previewIcon, VerticalAlignment = VerticalAlignment.Bottom };
        var soundPreviewStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var soundRow = new Grid { ColumnSpacing = 8 };
        soundRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        soundRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        soundRow.Children.Add(soundChoice);
        Grid.SetColumn(previewSound, 1);
        soundRow.Children.Add(previewSound);
        MediaPlayer? player = null;
        int soundRequest = 0;
        bool previewing = false;
        void SetPreviewButton(bool playing)
        {
            previewing = playing;
            previewIcon.Symbol = playing ? Symbol.Stop : Symbol.Play;
            string label = playing ? "Stop sound preview" : "Play sound preview";
            ToolTipService.SetToolTip(previewSound, label);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(previewSound, label);
        }
        void StopSoundPreview()
        {
            soundRequest++;
            var previous = player;
            player = null;
            previous?.Dispose();
            SetPreviewButton(false);
        }
        void UpdateSoundFields()
        {
            bool showFile = soundChoice.SelectedIndex == (int)CycleSoundType.CustomWave;
            soundFile.Visibility = browseSound.Visibility = showFile ? Visibility.Visible : Visibility.Collapsed;
            previewSound.IsEnabled = soundChoice.SelectedIndex >= 0 && (!showFile || System.IO.File.Exists(soundPath));
            soundFile.Text = soundPath ?? "No WAV file selected.";
        }
        previewSound.Click += async (_, _) =>
        {
            if (previewing)
            {
                StopSoundPreview();
                return;
            }
            soundPreviewStatus.Text = "";
            int request = ++soundRequest;
            SetPreviewButton(true);
            try
            {
                var selection = (CycleSoundType)soundChoice.SelectedIndex;
                var soundPlayer = await CycleSoundPlayback.CreatePlayerAsync(selection, soundPath);
                if (request != soundRequest)
                {
                    soundPlayer.Dispose();
                    return;
                }
                player = soundPlayer;
                player.MediaEnded += (_, _) => DispatcherQueue.TryEnqueue(() =>
                {
                    if (request == soundRequest)
                        StopSoundPreview();
                });
                player.MediaFailed += (_, args) => DispatcherQueue.TryEnqueue(() =>
                {
                    if (request != soundRequest)
                        return;
                    soundPreviewStatus.Text = $"Could not preview the sound. {args.ErrorMessage}";
                    StopSoundPreview();
                });
                player.Play();
            }
            catch (Exception ex)
            {
                if (request == soundRequest)
                {
                    soundPreviewStatus.Text = $"Could not preview the sound. {ex.Message}";
                    StopSoundPreview();
                }
            }
        };
        browseSound.Click += async (_, _) =>
        {
            try
            {
                var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(AppWindow.Id);
                picker.FileTypeFilter.Add(".wav");
                if (await picker.PickSingleFileAsync() is { } result)
                {
                    StopSoundPreview();
                    soundPath = result.Path;
                    soundPreviewStatus.Text = "";
                    UpdateSoundFields();
                }
            }
            catch (Exception ex) { soundFile.Text = ex.Message; }
        };
        soundChoice.SelectionChanged += (_, _) =>
        {
            StopSoundPreview();
            soundPreviewStatus.Text = "";
            UpdateSoundFields();
        };
        SetPreviewButton(false);
        UpdateSoundFields();
        var sequence = Choices("Random", "Sequential (table order)");
        sequence.Header = "Cycling order";
        sequence.SelectedIndex = settings.Random ? 0 : 1;
        var images = Choices("Same image", "Individual images");
        images.Header = "Monitor images";
        images.SelectedIndex = settings.IndividualImages ? 1 : 0;
        var timers = Choices("Cycle together", "Cycle independently");
        timers.Header = "Monitor timing";
        timers.SelectedIndex = settings.IndependentTimers ? 1 : 0;
        timers.IsEnabled = settings.IndividualImages;
        images.SelectionChanged += (_, _) => timers.IsEnabled = images.SelectedIndex == 1;
        var theme = Choices("Follow system", "Light", "Dark");
        theme.Header = "Theme";
        theme.SelectedIndex = settings.Theme switch { "Light" => 1, "Dark" => 2, _ => 0 };
        var font = new NumberBox { Header = "UI font size", Minimum = 10, Maximum = 32, Value = settings.FontSize };
        var expandTree = Toggle("Always expand folder tree", settings.AlwaysExpandFolderTree);
        var tabs = new TabView
        {
            IsAddTabButtonVisible = false,
            CanDragTabs = false,
            CanReorderTabs = false,
            Height = Math.Clamp(shell.XamlRoot.Size.Height - 110, 180, 580)
        };
        void AddTab(string header, params UIElement[] controls)
        {
            var panel = new StackPanel { Spacing = 8, Padding = new Thickness(0, 8, 12, 0) };
            foreach (var control in controls)
                panel.Children.Add(control);
            var scroll = new ScrollViewer
            {
                Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent)
            };
            EnableMouseWheel(scroll);
            tabs.TabItems.Add(new TabViewItem { Header = header, IsClosable = false, Content = scroll });
        }
        AddTab("General", start, trayStartup, watchFolders, folderNotifications, rerender, rerenderDelay, displayChange, defaultPosition,
            images, autoBackground, backgroundExpander, autoIconText, windowsIconColour, textColourExpander);
        AddTab("Scheduling", startCycling, atSignIn, oncePerDay, intervalEnabled, schedule, amount, unit, times, sequence,
            switchCategories, timers);
        AddTab("Interface", theme, font, expandTree, notify, sound, soundRow, browseSound, soundFile, soundPreviewStatus);
        var website = new TextBlock { TextWrapping = TextWrapping.Wrap };
        website.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "Website: " });
        var websiteLink = new Microsoft.UI.Xaml.Documents.Hyperlink
        {
            NavigateUri = new Uri("https://github.com/MorpheusUK/WallpaperCyclerNG")
        };
        websiteLink.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
        {
            Text = "https://github.com/MorpheusUK/WallpaperCyclerNG"
        });
        website.Inlines.Add(websiteLink);
        var statistics = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var version = typeof(App).Assembly.GetName().Version?.ToString(3);
        AddTab("About",
            new TextBlock { Text = Title, FontSize = 22, TextAlignment = TextAlignment.Center },
            new Microsoft.UI.Xaml.Controls.Image
            {
                Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(
                    new Uri(System.IO.Path.Combine(AppContext.BaseDirectory, "AboutArtwork.png")))
                    { DecodePixelHeight = 480 },
                Height = Math.Clamp(tabs.Height - 228, 64, 240),
                HorizontalAlignment = HorizontalAlignment.Center,
                Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform
            },
            new TextBlock { Text = $"Version {version}" },
            new TextBlock { Text = "© 2026 MorpheusUK. All Rights Reserved.", TextWrapping = TextWrapping.Wrap },
            website,
            new TextBlock { Text = "Licensed under GNU GPL version 3. See LICENSE.txt.", TextWrapping = TextWrapping.Wrap },
            statistics);
        tabs.SelectionChanged += (_, _) =>
        {
            if (tabs.SelectedIndex != 2 && previewing)
                StopSoundPreview();
            if (tabs.SelectedIndex == 3)
                statistics.Text = $"Wallpapers: {byPath.Count:N0}\nFolders: {roots.SelectMany(FolderPaths).Distinct(StringComparer.OrdinalIgnoreCase).Count():N0}" +
                    $"\nCategories: {settings.CategoryNames.Count():N0}\nExclusions: {settings.ExcludedWallpapers.Count:N0}";
        };
        tabs.SelectedIndex = 0;
        ContentDialogResult dialogResult;
        try { dialogResult = await Dialog("Settings", tabs); }
        finally { StopSoundPreview(); }
        if (dialogResult != ContentDialogResult.Primary)
            return;
        if (sound.IsChecked == true && soundChoice.SelectedIndex == (int)CycleSoundType.CustomWave &&
            !System.IO.File.Exists(soundPath))
        {
            message.Text = "Choose an existing WAV file for the cycle sound.";
            return;
        }
        if (rerender.IsChecked == true && (!double.IsFinite(rerenderDelay.Value) ||
            rerenderDelay.Value != Math.Truncate(rerenderDelay.Value) || rerenderDelay.Value is < 0 or > 86400))
        {
            message.Text = "Enter a whole re-render delay between 0 and 86,400 seconds.";
            return;
        }
        var dailyTimes = new System.Collections.Generic.List<TimeOnly>();
        if (schedule.SelectedIndex == 1)
        {
            foreach (var entry in times.Text.Split(',', StringSplitOptions.TrimEntries))
            {
                if (!TimeOnly.TryParseExact(entry, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                {
                    message.Text = "Enter one or more 24-hour times as HH:mm, separated by commas.";
                    return;
                }
                dailyTimes.Add(time);
            }
            dailyTimes = dailyTimes.Distinct().Order().ToList();
        }
        var intervalUnit = (IntervalUnit)unit.SelectedIndex;
        double seconds = amount.Value * Settings.SecondsPerUnit(intervalUnit);
        if (!double.IsFinite(font.Value) || (schedule.SelectedIndex == 0 &&
            (!double.IsFinite(seconds) || seconds < 1 || seconds > TimeSpan.FromDays(365).TotalSeconds)))
        {
            message.Text = "Enter an interval between one second and 365 days and a valid font size.";
            return;
        }
        bool startWithWindows = start.IsChecked == true;
        if (settings.StartWithWindows != startWithWindows)
            RegisterStartup(startWithWindows);
        bool intervalChanged = settings.IntervalEnabled != (intervalEnabled.IsChecked == true) ||
            (schedule.SelectedIndex == 0 && settings.CycleInterval().TotalSeconds != seconds) ||
            !settings.DailyTimes.SequenceEqual(dailyTimes) || settings.IndividualImages != (images.SelectedIndex == 1) ||
            settings.IndependentTimers != (timers.SelectedIndex == 1);
        settings.StartWithWindows = startWithWindows;
        settings.StartInTray = trayStartup.SelectedIndex == 1;
        settings.StartCyclingOnLaunch = startCycling.IsChecked == true;
        settings.RerenderOnLaunch = rerender.IsChecked == true;
        bool watchChanged = settings.WatchFolders != (watchFolders.IsChecked == true);
        bool displayMonitoringChanged = settings.RerenderOnDisplayChange != (displayChange.IsChecked == true);
        string background = HexColour(colorPicker);
        string? iconTextColour = windowsIconColour.IsChecked == true ? null : HexColour(textColourPicker);
        bool coloursChanged = settings.AutomaticBackground != (autoBackground.IsChecked == true) ||
            settings.AutomaticIconText != (autoIconText.IsChecked == true) ||
            settings.Background != background || settings.IconTextColour != iconTextColour;
        settings.WatchFolders = watchFolders.IsChecked == true;
        settings.FolderChangeNotifications = folderNotifications.IsChecked == true;
        settings.RerenderOnDisplayChange = displayChange.IsChecked == true;
        settings.AutomaticBackground = autoBackground.IsChecked == true;
        settings.AutomaticIconText = autoIconText.IsChecked == true;
        if (settings.RerenderOnLaunch)
            settings.RerenderDelaySeconds = (int)rerenderDelay.Value;
        settings.AtSignIn = atSignIn.IsChecked == true;
        settings.OncePerSignInDay = oncePerDay.IsChecked == true;
        settings.IntervalEnabled = intervalEnabled.IsChecked == true;
        if (schedule.SelectedIndex == 0)
        {
            settings.IntervalAmount = amount.Value;
            settings.IntervalUnit = intervalUnit;
        }
        settings.DailyTimes = dailyTimes;
        settings.SwitchCategories = switchCategories.IsChecked == true;
        settings.CycleNotification = notify.IsChecked == true;
        settings.CycleSound = sound.IsChecked == true;
        settings.SelectedCycleSound = (CycleSoundType)soundChoice.SelectedIndex;
        settings.CycleSoundPath = soundPath;
        settings.Random = sequence.SelectedIndex == 0;
        settings.IndividualImages = images.SelectedIndex == 1;
        settings.IndependentTimers = timers.SelectedIndex == 1;
        settings.Position = (Position)defaultPosition.SelectedIndex;
        settings.Background = background;
        settings.IconTextColour = iconTextColour;
        settings.Theme = theme.SelectedIndex switch { 1 => "Light", 2 => "Dark", _ => "Default" };
        settings.FontSize = font.Value;
        settings.AlwaysExpandFolderTree = expandTree.IsChecked == true;
        Save();
        ApplyAppearance();
        RefreshTree();
        RefreshHeaders();
        RefreshTable();
        if (intervalChanged)
            ConfigureCycles();
        if (displayMonitoringChanged)
            Run(UpdateDisplayMonitoring);
        if (coloursChanged && cycles.Values.Any(cycle => cycle.Current is not null))
            await RunWallpaperOperation(RenderCurrent);
        if (watchChanged)
        {
            Run(SyncFolderWatchers);
            if (settings.WatchFolders)
                await ScanAsync();
        }
    }

    private static CheckBox Toggle(string label, bool value) => new() { Content = label, IsChecked = value };

    private static ColorPicker MakeColourPicker(string hex)
    {
        var colour = ColorTranslator.FromHtml(hex);
        return new ColorPicker { Color = Windows.UI.Color.FromArgb(255, colour.R, colour.G, colour.B), IsAlphaEnabled = false };
    }

    private static string HexColour(ColorPicker picker) => $"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}";

}
