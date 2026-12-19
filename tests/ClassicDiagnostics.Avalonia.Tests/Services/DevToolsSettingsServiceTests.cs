using Avalonia.Controls;
using Avalonia.Styling;
using ClassicDiagnostics.Avalonia.Inspection.Properties;
using ClassicDiagnostics.Avalonia.Inspection.Trees;
using ClassicDiagnostics.Avalonia.Services;

namespace ClassicDiagnostics.Avalonia.Tests.Services;

[TestFixture]
public class DevToolsSettingsServiceTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cd-settings-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Test]
    public void ResolveSettingsFilePath_SupportsGlobalAndSanitizedProfilesWithoutCollisions()
    {
        var globalPath = DevToolsSettingsService.ResolveSettingsFilePath(_tempDir, null, out var globalWarning);
        Assert.That(globalWarning, Is.Null);
        Assert.That(Path.GetFileName(globalPath), Is.EqualTo("settings.json"));

        var whitespaceGlobalPath = DevToolsSettingsService.ResolveSettingsFilePath(_tempDir, "   ", out _);
        Assert.That(whitespaceGlobalPath, Is.EqualTo(globalPath));

        var simpleProfilePath = DevToolsSettingsService.ResolveSettingsFilePath(_tempDir, "DemoApp", out _);
        Assert.That(Path.GetFileName(simpleProfilePath), Is.EqualTo("settings.DemoApp.json"));

        var slashProfileA = DevToolsSettingsService.ResolveSettingsFilePath(_tempDir, "App/One", out _);
        var slashProfileB = DevToolsSettingsService.ResolveSettingsFilePath(_tempDir, "App:One", out _);
        Assert.That(slashProfileA, Is.Not.EqualTo(slashProfileB));
        Assert.That(Path.GetFileName(slashProfileA), Does.StartWith("settings.App_One-"));
        Assert.That(Path.GetFileName(slashProfileB), Does.StartWith("settings.App_One-"));
    }

    [Test]
    public void PersistSettingsFalse_PerformsZeroDiskIO()
    {
        var isolatedDir = Path.Combine(_tempDir, "should-not-exist");
        using var service = new DevToolsSettingsService(new DevToolsOptions
        {
            SettingsDirectory = isolatedDir,
            PersistSettings = false,
        });

        service.Density = DevToolsDensity.Comfortable;
        service.AlternatingPropertyRows = false;
        service.SaveNow();

        Assert.That(service.IsPersistenceEnabled, Is.False);
        Assert.That(service.SettingsFilePath, Is.Empty);
        Assert.That(Directory.Exists(isolatedDir), Is.False);
    }

    [Test]
    public void OptionsProvideInitialDefaults_AndPersistedValuesOverrideOnReload()
    {
        var options = new DevToolsOptions
        {
            SettingsDirectory = _tempDir,
            SettingsProfile = "MyProject",
            ThemeVariant = ThemeVariant.Light,
            ShowImplementedInterfaces = false,
        };

        using (var first = new DevToolsSettingsService(options))
        {
            Assert.That(first.Theme, Is.EqualTo(DevToolsThemePreference.Light));
            Assert.That(first.ShowImplementedInterfaces, Is.False);
            Assert.That(first.Density, Is.EqualTo(DevToolsDensity.Comfortable));
            Assert.That(first.AlternatingPropertyRows, Is.True);

            first.Theme = DevToolsThemePreference.Dark;
            first.Density = DevToolsDensity.Large;
            first.AlternatingPropertyRows = false;
            first.PreferredTreeMode = ElementsTreeMode.Visual;
            first.PreferredPropertiesMode = PropertiesExplorerMode.Columns;
            first.PropertyNameColumnWidth = 220;
            first.SaveNow();
        }

        // Reloading with different Options defaults must honor persisted user choices.
        using (var second = new DevToolsSettingsService(new DevToolsOptions
               {
                   SettingsDirectory = _tempDir,
                   SettingsProfile = "MyProject",
                   ThemeVariant = ThemeVariant.Light,
                   ShowImplementedInterfaces = true,
               }))
        {
            Assert.That(second.HasStorageWarning, Is.False);
            Assert.That(second.Theme, Is.EqualTo(DevToolsThemePreference.Dark));
            Assert.That(second.Density, Is.EqualTo(DevToolsDensity.Large));
            Assert.That(second.AlternatingPropertyRows, Is.False);
            Assert.That(second.ShowImplementedInterfaces, Is.False);
            Assert.That(second.PreferredTreeMode, Is.EqualTo(ElementsTreeMode.Visual));
            Assert.That(second.PreferredPropertiesMode, Is.EqualTo(PropertiesExplorerMode.Columns));
            Assert.That(second.PropertyNameColumnWidth, Is.EqualTo(220).Within(0.01));

            second.ResetToDefaults();
            Assert.That(second.Theme, Is.EqualTo(DevToolsThemePreference.Light));
            Assert.That(second.Density, Is.EqualTo(DevToolsDensity.Comfortable));
            Assert.That(second.AlternatingPropertyRows, Is.True);
            Assert.That(second.ShowImplementedInterfaces, Is.True);
            Assert.That(second.PreferredTreeMode, Is.EqualTo(ElementsTreeMode.Hybrid));
            Assert.That(second.PreferredPropertiesMode, Is.EqualTo(PropertiesExplorerMode.DrillIn));
            Assert.That(second.PropertyNameColumnWidth, Is.EqualTo(PropertiesExplorerViewModel.DefaultNameColumnWidth));
        }
    }

    [Test]
    public void CorruptedJsonAndInvalidDirectory_WarnGracefullyWithoutThrowing()
    {
        var corruptedFile = Path.Combine(_tempDir, "settings.json");
        File.WriteAllText(corruptedFile, "{ not valid json");

        using (var corrupted = new DevToolsSettingsService(new DevToolsOptions { SettingsDirectory = _tempDir }))
        {
            Assert.That(corrupted.HasStorageWarning, Is.True);
            Assert.That(corrupted.StorageWarning, Does.Contain(corruptedFile));
            Assert.That(corrupted.Density, Is.EqualTo(DevToolsDensity.Comfortable));
        }

        var blockerFile = Path.Combine(_tempDir, "blocker-file");
        File.WriteAllText(blockerFile, "I am a file, not a directory.");

        using (var blocked = new DevToolsSettingsService(new DevToolsOptions { SettingsDirectory = blockerFile }))
        {
            Assert.That(blocked.HasStorageWarning, Is.True);
            blocked.Density = DevToolsDensity.Large;
            blocked.SaveNow();
            Assert.That(blocked.HasStorageWarning, Is.True);
            Assert.That(blocked.Density, Is.EqualTo(DevToolsDensity.Large));
        }
    }

    [Test]
    public void PropertyPaneViewModel_ResetsAlternateRowFlagPerGroup()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var button = new Button();
            using var explorer = new PropertiesExplorerViewModel(
                button,
                "Button",
                PropertyEditorRegistry.CreateDefault(),
                NullPropertyMutationRecorder.Instance,
                [],
                () => true);

            var pane = explorer.NavigationFrames[0];
            var groups = pane.GetVisibleGroups();
            Assert.That(groups.Count, Is.GreaterThan(1));

            foreach (var group in groups)
            {
                var startIndex = pane.VisibleEntries.IndexOf(group.FirstEntry);
                Assert.That(startIndex, Is.GreaterThanOrEqualTo(0));
                for (var i = 0; i < group.Count; i++)
                {
                    var entry = pane.VisibleEntries[startIndex + i];
                    Assert.That(entry.IsAlternateRow, Is.EqualTo((i & 1) == 1), $"Group '{group.Title}' item {i}");
                }
            }
        });
    }
}
