using Microsoft.Extensions.Time.Testing;
using WallpaperCycler.Core;

namespace WallpaperCycler.Tests;

[TestClass]
public class BehaviorTests
{
    [TestMethod]
    public void RestartResumesRemainingIntervalAndAnOverdueIntervalIsDue()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 22, 12, 0, 0, TimeSpan.Zero));
        var cycle = new Cycle(clock, _ => 0);
        cycle.Configure(true, TimeSpan.FromDays(1));
        cycle.ResumeIntervalFrom(clock.GetUtcNow().AddHours(-7));
        Assert.AreEqual(TimeSpan.FromHours(17), cycle.Remaining);
        clock.Advance(TimeSpan.FromHours(18));
        Assert.IsTrue(cycle.Due);
        cycle.Configure(true, TimeSpan.FromDays(1));
        cycle.ResumeIntervalFrom(clock.GetUtcNow().AddDays(-2));
        Assert.IsTrue(cycle.Due);
    }

    [TestMethod]
    public void ResumingAnIntervalDoesNotOverrideDailyClockTimesOrStartStoppedCycling()
    {
        var clock = new FakeTimeProvider();
        var cycle = new Cycle(clock, _ => 0);
        cycle.Configure(true, TimeSpan.FromDays(1), [new TimeOnly(17, 0)]);
        var remaining = cycle.Remaining;
        cycle.ResumeIntervalFrom(clock.GetUtcNow().AddDays(-2));
        Assert.AreEqual(remaining, cycle.Remaining);
        cycle.Stop();
        cycle.ResumeIntervalFrom(clock.GetUtcNow());
        Assert.IsFalse(cycle.Running);
    }

    [TestMethod]
    public void WatchedFolderDiffReportsAdditionsAndRemovalsWithoutCaseOnlyChanges()
    {
        var changes = FolderChanges.Compare(["same.jpg", "old.jpg"], ["SAME.JPG", "new.jpg", "NEW.JPG"]);
        CollectionAssert.AreEqual(new[] { "new.jpg" }, changes.Added);
        CollectionAssert.AreEqual(new[] { "old.jpg" }, changes.Removed);
    }

    [TestMethod]
    public void FolderTreeExpansionDefaultsOffAndPersistsWhenEnabled()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{}");
            var settings = Settings.Load(path);
            Assert.IsFalse(settings.AlwaysExpandFolderTree);
            settings.AlwaysExpandFolderTree = true;
            settings.Save(path);
            Assert.IsTrue(Settings.Load(path).AlwaysExpandFolderTree);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void WallpaperColourOverridesTakePrecedenceOverManualAndAutomaticDefaults()
    {
        var settings = new Settings { Background = "#123456", IconTextColour = "#EEEEEE" };
        const string wallpaper = "photo.jpg";
        Assert.AreEqual("#123456", settings.EffectiveBackgroundColour(wallpaper));
        Assert.AreEqual("#EEEEEE", settings.EffectiveIconTextColour(wallpaper));
        settings.AutomaticBackground = settings.AutomaticIconText = true;
        Assert.IsNull(settings.EffectiveBackgroundColour(wallpaper));
        Assert.IsNull(settings.EffectiveIconTextColour(wallpaper));
        Assert.IsTrue(settings.UsesAutomaticIconText(wallpaper));
        settings.Images[wallpaper] = new(BackgroundColour: "#ABCDEF", IconTextColour: "#112233");
        Assert.AreEqual("#ABCDEF", settings.EffectiveBackgroundColour(wallpaper));
        Assert.AreEqual("#112233", settings.EffectiveIconTextColour(wallpaper));
        Assert.IsFalse(settings.UsesAutomaticIconText(wallpaper));
    }

    [TestMethod]
    public void ExclusionDisablesCyclingUntilRestored()
    {
        var settings = new Settings();
        string image = Path.GetFullPath(Path.Combine("Folder", "wallpaper.jpg"));
        Assert.IsTrue(settings.Eligible(image));
        settings.ExcludedWallpapers.Add(image);
        Assert.IsFalse(settings.Eligible(image.ToUpperInvariant()));
        settings.ExcludedWallpapers.Remove(image);
        Assert.IsTrue(settings.Eligible(image));
    }

    [TestMethod]
    public void RemovingFolderPrunesExclusionsButKeepsFilesInAnOverlappingRoot()
    {
        var settings = new Settings();
        string root = Path.GetFullPath("Root");
        string keptRoot = Path.Combine(root, "Kept");
        string removed = Path.Combine(root, "removed.jpg");
        string kept = Path.Combine(keptRoot, "kept.jpg");
        string standalone = Path.GetFullPath(Path.Combine("Standalone", "single.jpg"));
        settings.Roots.AddRange([root, keptRoot]);
        settings.StandaloneWallpapers.Add(standalone);
        settings.ExcludedWallpapers.UnionWith([removed, kept, standalone]);
        Assert.IsTrue(settings.RemoveFolder(root));
        Assert.IsFalse(settings.ExcludedWallpapers.Contains(removed));
        Assert.IsTrue(settings.ExcludedWallpapers.Contains(kept));
        Assert.IsTrue(settings.RemoveFolder(Path.GetDirectoryName(standalone)!));
        Assert.IsFalse(settings.ExcludedWallpapers.Contains(standalone));
        Assert.IsFalse(settings.StandaloneWallpapers.Contains(standalone));
    }

    [TestMethod]
    public void RenamingCategoryPreservesAssignmentsEnabledStateAndCyclePosition()
    {
        var settings = new Settings();
        settings.Categories.Add("Coast", false);
        settings.AddCategory("Other");
        settings.AssignCategory("beach.jpg", "Coast");
        settings.CategorySelections["display"] = new(StringComparer.OrdinalIgnoreCase) { ["Coast"] = "beach.jpg" };
        Assert.IsFalse(settings.RenameCategory("Coast", "Other"));
        Assert.IsTrue(settings.RenameCategory("Coast", "coast"));
        Assert.IsTrue(settings.RenameCategory("coast", "Seaside"));
        Assert.AreEqual("Seaside", settings.Category("beach.jpg"));
        Assert.IsFalse(settings.CategoryEnabled("Seaside"));
        Assert.IsFalse(settings.Categories.ContainsKey("Coast"));
        Assert.AreEqual("beach.jpg", settings.CategorySelections["display"]["Seaside"]);
    }

    [TestMethod]
    public void RemovingCategoryReassignsEveryWallpaperToChosenCategory()
    {
        var settings = new Settings();
        settings.AddCategory("Old");
        settings.AddCategory("Keep");
        settings.AssignCategory("first.jpg", "Old");
        settings.AssignCategory("second.jpg", "Old");
        settings.Images["first.jpg"] = new(Position.FullHeight);

        Assert.IsFalse(settings.RemoveCategory("Old", "Missing"));
        Assert.AreEqual("Old", settings.Category("first.jpg"));
        Assert.IsTrue(settings.RemoveCategory("Old", "Keep"));
        Assert.AreEqual("Keep", settings.Category("first.jpg"));
        Assert.AreEqual("Keep", settings.Category("second.jpg"));
        Assert.AreEqual(Position.FullHeight, settings.EffectivePosition("first.jpg"));
        Assert.IsTrue(settings.RemoveCategory("Keep"));
        Assert.AreEqual(Settings.DefaultCategory, settings.Category("first.jpg"));
    }

    [TestMethod]
    public void WallpaperLibraryJsonRestoresFoldersCategoriesAndImageSettings()
    {
        var path = Path.GetTempFileName();
        try
        {
            var folder = Path.GetFullPath("Wallpapers");
            var child = Path.Combine(folder, "Subfolder");
            var first = Path.Combine(child, "first.jpg");
            var second = Path.Combine(folder, "second.jpg");
            var standalone = Path.GetFullPath(Path.Combine("Individual", "third.jpg"));
            var excluded = Path.Combine(folder, "removed.jpg");
            var original = new Settings { WatchFolders = true };
            original.Roots.Add(folder);
            original.Folders[child] = new(Enabled: false);
            original.Categories["Coast"] = false;
            original.AssignCategory(first, "Coast");
            original.Images[first] = new(Position.FullHeight, true, 1, "#123456", "#FEDCBA");
            original.StandaloneWallpapers.Add(standalone);
            original.AssignCategory(standalone, "Coast");
            original.ExcludedWallpapers.Add(excluded);
            WallpaperLibraryFile.Capture(original, [folder, child], [first, second]).Save(path);

            var file = WallpaperLibraryFile.Load(path);
            var restored = new Settings();
            file.Apply(restored);
            CollectionAssert.AreEqual(new[] { folder }, restored.Roots.ToArray());
            Assert.IsFalse(restored.FolderEnabled(child));
            Assert.IsFalse(restored.CategoryEnabled("coast"));
            Assert.AreEqual("Coast", restored.Category(first));
            Assert.AreEqual(original.Image(first), restored.Image(first));
            Assert.IsTrue(file.Wallpapers.Any(entry => entry.Path == second && entry.Category == Settings.DefaultCategory));
            Assert.IsTrue(restored.StandaloneWallpapers.Contains(standalone.ToUpperInvariant()));
            Assert.AreEqual("Coast", restored.Category(standalone));
            Assert.IsTrue(restored.ExcludedWallpapers.Contains(excluded.ToUpperInvariant()));
            Assert.IsFalse(restored.WatchFolders);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void CategorySequenceCanResumeFromSavedSelection()
    {
        var cycle = new Cycle(new FakeTimeProvider(), _ => 0);
        cycle.Record("B1");
        string[] rows = ["A1", "A2", "B1"];
        Assert.AreEqual("A2", cycle.Next(rows, _ => true, false,
            category: path => path.StartsWith('A'), savedCategoryAnchor: "A1"));
        Assert.AreEqual("A1", cycle.Next(rows, _ => true, false, fromBeginning: true,
            category: path => path.StartsWith('A'), savedCategoryAnchor: "A1"));
    }

    [TestMethod]
    public void DesktopTextUsesGreaterContrast()
    {
        Assert.IsFalse(Rendering.UseDarkText(0, 0, 0));
        Assert.IsTrue(Rendering.UseDarkText(255, 255, 255));
        Assert.IsFalse(Rendering.UseDarkText(40, 40, 40));
        Assert.IsTrue(Rendering.UseDarkText(140, 140, 140));
    }

    [TestMethod]
    public void CycleSoundDefaultsToAsteriskAndCustomSelectionPersists()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{\"CycleSound\":true}");
            var settings = Settings.Load(path);
            Assert.AreEqual(CycleSoundType.Asterisk, settings.SelectedCycleSound);
            settings.SelectedCycleSound = CycleSoundType.CustomWave;
            settings.CycleSoundPath = "chime.wav";
            settings.Save(path);
            var loaded = Settings.Load(path);
            Assert.IsTrue(loaded.CycleSound);
            Assert.AreEqual(CycleSoundType.CustomWave, loaded.SelectedCycleSound);
            Assert.AreEqual("chime.wav", loaded.CycleSoundPath);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void CategorySortSupportsNamesAndLibraryImageCounts()
    {
        var settings = new Settings();
        settings.AddCategory("Coast");
        settings.AddCategory("Hills");
        settings.AssignCategory("one.jpg", "Hills");
        settings.AssignCategory("two.jpg", "Hills");
        string[] images = ["one.jpg", "two.jpg", "three.jpg"];
        var comparer = StringComparer.OrdinalIgnoreCase;
        CollectionAssert.AreEqual(new[] { ("Coast", 0), ("Default", 1), ("Hills", 2) }, settings.SortedCategories(images, comparer));
        settings.CategorySort = FolderSort.ReverseName;
        CollectionAssert.AreEqual(new[] { ("Hills", 2), ("Default", 1), ("Coast", 0) }, settings.SortedCategories(images, comparer));
        settings.CategorySort = FolderSort.ImageCount;
        CollectionAssert.AreEqual(new[] { ("Hills", 2), ("Default", 1), ("Coast", 0) }, settings.SortedCategories(images, comparer));
        settings.CategorySort = FolderSort.Category;
        CollectionAssert.AreEqual(new[] { ("Coast", 0), ("Default", 1), ("Hills", 2) }, settings.SortedCategories(images, comparer));
    }

    [TestMethod]
    public void StartupSettingsPersistIndependentlyOfCurrentCyclingState()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{\"IntervalEnabled\":true}");
            var settings = Settings.Load(path);
            Assert.IsTrue(settings.CyclingEnabledAtLaunch());
            settings.IntervalEnabled = false;
            Assert.IsTrue(settings.CyclingEnabledAtLaunch());
            settings.StartCyclingOnLaunch = false;
            settings.IntervalEnabled = true;
            settings.RerenderOnLaunch = true;
            settings.RerenderDelaySeconds = 15;
            settings.CategorySort = FolderSort.ImageCount;
            settings.Save(path);
            var loaded = Settings.Load(path);
            Assert.IsFalse(loaded.CyclingEnabledAtLaunch());
            Assert.IsTrue(loaded.RerenderOnLaunch);
            Assert.AreEqual(15, loaded.RerenderDelaySeconds);
            Assert.AreEqual(FolderSort.ImageCount, loaded.CategorySort);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void CategoriesAreAssignedPerImageAndRemovingOneReturnsImagesToDefault()
    {
        var settings = new Settings();
        var root = Path.GetFullPath("Wallpapers");
        var child = Path.Combine(root, "Child");
        var parentImage = Path.Combine(root, "parent.jpg");
        var first = Path.Combine(child, "first.jpg");
        var second = Path.Combine(child, "second.jpg");
        settings.Roots.Add(root);
        settings.Folders[root] = new("Nature", false);
        Assert.IsFalse(settings.Eligible(parentImage));
        Assert.IsTrue(settings.Eligible(first));
        Assert.AreEqual(Settings.DefaultCategory, settings.Category(first));
        Assert.IsTrue(settings.AddCategory("City"));
        settings.AssignCategory(first, "City");
        settings.Categories["City"] = false;
        Assert.IsFalse(settings.Eligible(first));
        Assert.IsTrue(settings.Eligible(second));
        Assert.IsTrue(settings.RemoveCategory("CITY"));
        Assert.AreEqual(Settings.DefaultCategory, settings.Category(first));
        Assert.IsFalse(settings.RemoveCategory(Settings.DefaultCategory));
    }

    [TestMethod]
    public void MigrationKeepsExplicitLegacyAssignmentsAndDefaultsOtherImages()
    {
        var root = Path.GetFullPath("Wallpapers");
        var child = Path.Combine(root, "Child");
        var parentImage = Path.Combine(root, "parent.jpg");
        var childImage = Path.Combine(child, "child.jpg");
        var settings = new Settings { CategoryModelVersion = 0 };
        settings.Roots.Add(root);
        settings.Folders[child] = new("City");
        settings.MigrateCategories([parentImage, childImage]);
        Assert.AreEqual(Settings.DefaultCategory, settings.Category(parentImage));
        Assert.AreEqual("City", settings.Category(childImage));
        settings.RemoveCategory("City");
        settings.MigrateCategories([childImage]);
        Assert.AreEqual(Settings.DefaultCategory, settings.Category(childImage));
    }

    [TestMethod]
    public void SelectedFolderNamesCreateCategoriesAndAssignOnlyTheirImportedImages()
    {
        var root = Path.GetFullPath("Landscapes");
        var coast = Path.Combine(root, "Coast");
        var other = Path.Combine(coast, "Misc");
        var rootImage = Path.Combine(root, "hill.jpg");
        var coastImage = Path.Combine(coast, "beach.jpg");
        var otherImage = Path.Combine(other, "tree.jpg");
        var alreadyInLibrary = Path.Combine(coast, "existing.jpg");
        var settings = new Settings();
        settings.AddCategory("Coast");
        settings.Categories["Coast"] = false;
        settings.AssignFolderCategories([rootImage, coastImage, otherImage], new Dictionary<string, string>
        {
            [root] = "Landscapes",
            [coast] = "Coast"
        });
        Assert.AreEqual("Landscapes", settings.Category(rootImage));
        Assert.AreEqual("Coast", settings.Category(coastImage));
        Assert.AreEqual(Settings.DefaultCategory, settings.Category(otherImage));
        Assert.AreEqual(Settings.DefaultCategory, settings.Category(alreadyInLibrary));
        Assert.IsFalse(settings.CategoryEnabled("Coast"));
    }

    [TestMethod]
    public void MatchingFolderNamesCanMergeOrUseSeparateCategories()
    {
        var first = Path.GetFullPath(Path.Combine("First", "jpeg"));
        var second = Path.GetFullPath(Path.Combine("Second", "jpeg"));
        var original = Path.Combine(first, "existing.jpg");
        var merged = Path.Combine(first, "new.jpg");
        var renamed = Path.Combine(second, "new.jpg");
        var settings = new Settings();
        settings.Categories.Add("JPEG", false);
        settings.AssignCategory(original, "JPEG");
        settings.AssignFolderCategories([merged, renamed], new Dictionary<string, string>
        {
            [first] = "jpeg",
            [second] = "Second JPEG"
        });
        Assert.AreEqual("JPEG", settings.Category(original));
        Assert.AreEqual("JPEG", settings.Category(merged));
        Assert.AreEqual("Second JPEG", settings.Category(renamed));
        Assert.IsFalse(settings.CategoryEnabled("JPEG"));
        Assert.IsTrue(settings.CategoryEnabled("Second JPEG"));
    }

    [TestMethod]
    public void PositionOverridesSurviveReloadAndDefaultRemainsDynamic()
    {
        var path = Path.GetTempFileName();
        try
        {
            var settings = new Settings { Position = Position.Center };
            settings.Images["photo.jpg"] = new(Position.FullWidth);
            settings.Save(path);
            var loaded = Settings.Load(path);
            Assert.AreEqual(Position.FullWidth, loaded.EffectivePosition("PHOTO.JPG"));
            loaded.Position = Position.Tile;
            Assert.AreEqual(Position.Tile, loaded.EffectivePosition("other.jpg"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void ApplyingImageResetsFullIntervalWithoutRestartingStoppedCycling()
    {
        var clock = new FakeTimeProvider();
        var cycle = new Cycle(clock, _ => 0);
        cycle.Configure(true, TimeSpan.FromDays(1));
        clock.Advance(TimeSpan.FromHours(10));
        cycle.Record("first");
        Assert.AreEqual(TimeSpan.FromDays(1), cycle.Remaining);
        clock.Advance(TimeSpan.FromDays(1));
        Assert.IsTrue(cycle.Due);
        cycle.Stop();
        cycle.Record("second");
        Assert.IsFalse(cycle.Running);
        Assert.IsNull(cycle.Remaining);
    }

    [TestMethod]
    public void SequentialUsesTableOrderAndPreviousUsesAppliedHistory()
    {
        var cycle = new Cycle(new FakeTimeProvider(), _ => 0);
        string[] rows = ["third", "first", "skipped", "second"];
        cycle.Record("first");
        Assert.AreEqual("second", cycle.Next(rows, name => name != "skipped", false));
        cycle.Record("third");
        Assert.AreEqual("first", cycle.Previous);
        cycle.RecordPrevious();
        Assert.AreEqual("first", cycle.Current);
        Assert.AreEqual("second", cycle.Next(rows, name => name == "second", true));
        Assert.IsNull(cycle.Next(rows, _ => false, true));
    }

    [TestMethod]
    public void RotationComposesWithDisplayedOrientation()
    {
        var image = new ImageRule(Exif: true);
        var rotated = image.Rotate(1).Rotate(-1).Rotate(2);
        Assert.IsTrue(rotated.Exif);
        Assert.AreEqual(2, rotated.QuarterTurns);
        Assert.IsFalse(new ImageRule().Exif);
    }

    [TestMethod]
    public void FullHeightCropsOverflowAndFullWidthLeavesBackground()
    {
        Assert.AreEqual(new Placement(-100, 0, 400, 200), Rendering.Place(Position.FullHeight, 200, 100, 200, 200));
        Assert.AreEqual(new Placement(0, 50, 200, 100), Rendering.Place(Position.FullWidth, 200, 100, 200, 200));
    }

    [TestMethod]
    public void SpanTakesPrecedenceOverIndependentDisplayCycling()
    {
        string[] displays = ["primary", "secondary"];
        CollectionAssert.AreEqual(displays, Rendering.Targets(displays, "secondary", true, false, false).ToArray());
        CollectionAssert.AreEqual(new[] { "secondary" }, Rendering.Targets(displays, "secondary", true, true, false).ToArray());
        CollectionAssert.AreEqual(new[] { "primary" }, Rendering.Targets(displays, "secondary", true, true, true).ToArray());
        CollectionAssert.AreEqual(displays, Rendering.Targets(displays, "secondary", false, false, true).ToArray());
    }

    [TestMethod]
    public void ResettingAnIndependentDisplayLeavesOtherCountdownRunning()
    {
        var clock = new FakeTimeProvider();
        var primary = new Cycle(clock, _ => 0);
        var secondary = new Cycle(clock, _ => 0);
        primary.Configure(true, TimeSpan.FromHours(1));
        secondary.Configure(true, TimeSpan.FromHours(1));
        clock.Advance(TimeSpan.FromMinutes(20));
        secondary.Record("manually selected");
        clock.Advance(TimeSpan.FromMinutes(40));
        Assert.IsTrue(primary.Due);
        Assert.AreEqual(TimeSpan.FromMinutes(20), secondary.Remaining);
    }

    [TestMethod]
    public void SignInApplyCanStartTheConfiguredIntervalWithoutChangingItsEnabledState()
    {
        var clock = new FakeTimeProvider();
        var cycle = new Cycle(clock, _ => 0);
        cycle.Configure(true, TimeSpan.FromHours(2));
        clock.Advance(TimeSpan.FromMinutes(5));
        cycle.Record("sign-in wallpaper");
        Assert.IsTrue(cycle.Running);
        Assert.AreEqual(TimeSpan.FromHours(2), cycle.Remaining);
    }

    [TestMethod]
    public void LastSuccessfulCycleTimestampSurvivesRepeatedRestartsAndSuppressesSameDaySignIn()
    {
        var path = Path.GetTempFileName();
        try
        {
            var lastCycle = new DateTimeOffset(2026, 11, 22, 9, 35, 17, TimeSpan.Zero);
            var today = DateOnly.FromDateTime(lastCycle.LocalDateTime);
            var settings = new Settings
            {
                AtSignIn = true,
                OncePerSignInDay = true,
                LastSignInCycle = today.AddDays(-1),
                LastCycleAt = lastCycle
            };
            settings.Save(path);
            for (var restart = 0; restart < 3; restart++)
            {
                settings = Settings.Load(path);
                Assert.AreEqual(lastCycle, settings.LastCycleAt);
                Assert.IsFalse(settings.ShouldCycleAtSignIn(today));
                Assert.IsTrue(settings.ShouldCycleAtSignIn(today.AddDays(1)));
                settings.Save(path);
            }
            settings.OncePerSignInDay = false;
            Assert.IsTrue(settings.ShouldCycleAtSignIn(today));
            settings.AtSignIn = false;
            Assert.IsFalse(settings.ShouldCycleAtSignIn(today.AddDays(1)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void SignInCanCycleOnlyOncePerLocalDateAcrossRestarts()
    {
        var path = Path.GetTempFileName();
        try
        {
            var today = new DateOnly(2026, 11, 11);
            var settings = new Settings { AtSignIn = true, OncePerSignInDay = true };
            Assert.IsTrue(settings.ShouldCycleAtSignIn(today));
            settings.LastSignInCycle = today;
            settings.Save(path);
            var loaded = Settings.Load(path);
            Assert.IsFalse(loaded.ShouldCycleAtSignIn(today));
            Assert.IsTrue(loaded.ShouldCycleAtSignIn(today.AddDays(1)));
            loaded.OncePerSignInDay = false;
            Assert.IsTrue(loaded.ShouldCycleAtSignIn(today));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void StartReturnsToFirstRowAndRestartKeepsTheSequencePosition()
    {
        var cycle = new Cycle(new FakeTimeProvider(), _ => 0);
        string[] rows = ["first", "second", "third"];
        cycle.Configure(true, TimeSpan.FromHours(1));
        cycle.Record("second");
        cycle.Stop();
        cycle.Configure(true, TimeSpan.FromHours(1));
        Assert.AreEqual("third", cycle.Next(rows, _ => true, false));
        Assert.AreEqual("first", cycle.Next(rows, _ => true, false, fromBeginning: true));
        Assert.AreEqual("second", cycle.Current);
    }

    [TestMethod]
    public void CategoryNavigationUsesMatchingHistoryAndResumesWithinEachCategory()
    {
        var cycle = new Cycle(new FakeTimeProvider(), _ => 0);
        string[] rows = ["A1", "A2", "A3", "B1", "B2"];
        cycle.Record("A1");
        cycle.Record("B1");
        cycle.Record("A2");
        Assert.AreEqual("A3", cycle.Next(rows, _ => true, false, category: path => path.StartsWith('A')));
        Assert.AreEqual("B2", cycle.Next(rows, _ => true, false, category: path => path.StartsWith('B')));
        Assert.AreEqual("A1", cycle.FindPrevious(path => path.StartsWith('A')));
        cycle.RecordPrevious("A1");
        Assert.AreEqual("A1", cycle.Current);
        Assert.AreEqual("B", Cycle.NextCategory(["B", "A", "b"], "A"));
        Assert.AreEqual("A", Cycle.NextCategory(["B", "A"], "B"));
    }

    [TestMethod]
    public void DailyScheduleUsesLocalTimeAndRollsOverAfterLastTime()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 11, 6, 30, 0, TimeSpan.Zero));
        clock.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(1), "Test", "Test"));
        var cycle = new Cycle(clock, _ => 0);
        cycle.Configure(true, TimeSpan.FromHours(1), [new(8, 0), new(18, 30)]);
        Assert.AreEqual(TimeSpan.FromMinutes(30), cycle.Remaining);
        clock.Advance(TimeSpan.FromMinutes(30));
        Assert.IsTrue(cycle.Due);
        cycle.Record("morning");
        Assert.AreEqual(TimeSpan.FromHours(10.5), cycle.Remaining);
        clock.Advance(TimeSpan.FromHours(10.5));
        cycle.ResetDeadline();
        Assert.AreEqual(TimeSpan.FromHours(13.5), cycle.Remaining);
    }

    [DataTestMethod]
    [DataRow(IntervalUnit.Seconds, 2)]
    [DataRow(IntervalUnit.Minutes, 120)]
    [DataRow(IntervalUnit.Hours, 7200)]
    [DataRow(IntervalUnit.Days, 172800)]
    public void IntervalAmountUsesItsConfiguredUnit(IntervalUnit unit, int seconds)
    {
        var settings = new Settings { IntervalAmount = 2, IntervalUnit = unit };
        Assert.AreEqual(TimeSpan.FromSeconds(seconds), settings.CycleInterval());
    }
}
