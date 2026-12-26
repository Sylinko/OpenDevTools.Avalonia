using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Styling;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Trees;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Views;
using OpenDevTools.Avalonia.Views.Events;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

namespace OpenDevTools.Avalonia.Tests.Services;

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
        using var service = new DevToolsSettingsService(
            new DevToolsOptions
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
            Assert.That(first.IsAccelerateBannerDismissed, Is.False);

            first.Theme = DevToolsThemePreference.Dark;
            first.Density = DevToolsDensity.Large;
            first.AlternatingPropertyRows = false;
            first.PreferredTreeMode = ElementsTreeMode.Visual;
            first.PreferredPropertiesMode = PropertiesExplorerMode.Columns;
            first.PropertyNameColumnWidth = 220;
            first.EventTimeColumnWidth = 82;
            first.EventNameColumnWidth = 204;
            first.EventSourceColumnWidth = 172;
            first.EventHandledByColumnWidth = 156;
            first.EventDurationColumnWidth = 78;
            first.IsAccelerateBannerDismissed = true;
            first.SaveNow();
        }

        // Reloading with different Options defaults must honor persisted user choices.
        using (var second = new DevToolsSettingsService(
                   new DevToolsOptions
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
            Assert.That(second.EventTimeColumnWidth, Is.EqualTo(82).Within(0.01));
            Assert.That(second.EventNameColumnWidth, Is.EqualTo(204).Within(0.01));
            Assert.That(second.EventSourceColumnWidth, Is.EqualTo(172).Within(0.01));
            Assert.That(second.EventHandledByColumnWidth, Is.EqualTo(156).Within(0.01));
            Assert.That(second.EventDurationColumnWidth, Is.EqualTo(78).Within(0.01));
            Assert.That(second.IsAccelerateBannerDismissed, Is.True);

            // Clamping protects persisted values against out-of-range inputs.
            second.EventTimeColumnWidth = 10;
            second.EventNameColumnWidth = 999;
            second.EventSourceColumnWidth = double.NaN;
            Assert.That(second.EventTimeColumnWidth, Is.EqualTo(EventsViewModel.MinTimeColumnWidth).Within(0.01));
            Assert.That(second.EventNameColumnWidth, Is.EqualTo(EventsViewModel.MaxEventColumnWidth).Within(0.01));
            Assert.That(second.EventSourceColumnWidth, Is.EqualTo(EventsViewModel.DefaultSourceColumnWidth).Within(0.01));

            second.ResetToDefaults();
            Assert.That(second.Theme, Is.EqualTo(DevToolsThemePreference.Light));
            Assert.That(second.Density, Is.EqualTo(DevToolsDensity.Comfortable));
            Assert.That(second.AlternatingPropertyRows, Is.True);
            Assert.That(second.ShowImplementedInterfaces, Is.True);
            Assert.That(second.PreferredTreeMode, Is.EqualTo(ElementsTreeMode.Hybrid));
            Assert.That(second.PreferredPropertiesMode, Is.EqualTo(PropertiesExplorerMode.DrillIn));
            Assert.That(second.PropertyNameColumnWidth, Is.EqualTo(PropertiesExplorerViewModel.DefaultNameColumnWidth));
            Assert.That(second.EventTimeColumnWidth, Is.EqualTo(EventsViewModel.DefaultTimeColumnWidth));
            Assert.That(second.EventNameColumnWidth, Is.EqualTo(EventsViewModel.DefaultEventColumnWidth));
            Assert.That(second.EventSourceColumnWidth, Is.EqualTo(EventsViewModel.DefaultSourceColumnWidth));
            Assert.That(second.EventHandledByColumnWidth, Is.EqualTo(EventsViewModel.DefaultHandledByColumnWidth));
            Assert.That(second.EventDurationColumnWidth, Is.EqualTo(EventsViewModel.DefaultDurationColumnWidth));
            Assert.That(second.IsAccelerateBannerDismissed, Is.False);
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
                DefaultPropertyEditorRegistry.Create(),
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

    [Test]
    public void EventRecorderSettings_RespectOptionsDefaults_AndPersistAcrossReload()
    {
        var initialOptions = new DevToolsOptions
        {
            SettingsDirectory = _tempDir,
            SettingsProfile = "EventRecorderProfile",
            EventRecorder = new EventRecorderOptions
            {
                Enabled = false,
                MaxEventCount = 25_000,
                MaxMemoryMegabytes = 32,
                GroupDuplicates = false,
                CaptureFilter = "-PointerMoved",
            },
        };

        using (var first = new DevToolsSettingsService(initialOptions))
        {
            Assert.Multiple(() =>
            {
                Assert.That(first.EventRecorderEnabled, Is.False);
                Assert.That(first.EventRecorderMaxCount, Is.EqualTo(25_000));
                Assert.That(first.EventRecorderMaxMemoryMegabytes, Is.EqualTo(32));
                Assert.That(first.EventRecorderGroupDuplicates, Is.False);
                Assert.That(first.EventRecorderCaptureFilter, Is.EqualTo("-PointerMoved"));
                Assert.That(first.TimelineWheelMode, Is.EqualTo(TimelineWheelMode.Zoom));
            });

            first.EventRecorderEnabled = true;
            first.EventRecorderMaxCount = 2_000;
            first.EventRecorderMaxMemoryMegabytes = 0;
            first.EventRecorderGroupDuplicates = true;
            first.EventRecorderCaptureFilter = "-InputElement.Pointer*";
            first.TimelineWheelMode = TimelineWheelMode.Pan;
            first.SaveNow();
        }

        using (var second = new DevToolsSettingsService(
                   new DevToolsOptions
                   {
                       SettingsDirectory = _tempDir,
                       SettingsProfile = "EventRecorderProfile",
                       EventRecorder = new EventRecorderOptions
                       {
                           Enabled = false,
                           MaxEventCount = 10_000,
                           MaxMemoryMegabytes = 16,
                           GroupDuplicates = false,
                           CaptureFilter = "-KeyUp",
                       },
                   }))
        {
            Assert.Multiple(() =>
            {
                Assert.That(second.EventRecorderEnabled, Is.True);
                Assert.That(second.EventRecorderMaxCount, Is.EqualTo(2_000));
                Assert.That(second.EventRecorderMaxMemoryMegabytes, Is.EqualTo(0));
                Assert.That(second.EventRecorderGroupDuplicates, Is.True);
                Assert.That(second.EventRecorderCaptureFilter, Is.EqualTo("-InputElement.Pointer*"));
                Assert.That(second.TimelineWheelMode, Is.EqualTo(TimelineWheelMode.Pan));
            });

            second.ResetToDefaults();
            Assert.Multiple(() =>
            {
                Assert.That(second.EventRecorderEnabled, Is.False);
                Assert.That(second.EventRecorderMaxCount, Is.EqualTo(10_000));
                Assert.That(second.EventRecorderMaxMemoryMegabytes, Is.EqualTo(16));
                Assert.That(second.EventRecorderGroupDuplicates, Is.False);
                Assert.That(second.EventRecorderCaptureFilter, Is.EqualTo("-KeyUp"));
                Assert.That(second.TimelineWheelMode, Is.EqualTo(TimelineWheelMode.Zoom));
            });
        }
    }

    [Test]
    public void ConsoleSettings_RespectOptionsDefaults_Clamp_AndPersistAcrossReload()
    {
        var initialOptions = new DevToolsOptions
        {
            SettingsDirectory = _tempDir,
            SettingsProfile = "ConsoleProfile",
            Console = new ConsoleOptions
            {
                MaxLogCount = 25_000,
                CaptureAvaloniaLogger = false,
                AvaloniaLoggerMinLevel = DevToolsLogLevel.Error,
                CaptureSystemTrace = false,
                CaptureStandardOutput = true,
                CaptureUnobservedTaskExceptions = false,
                GroupConsecutiveDuplicates = false,
                CaptureFilter = "-Avalonia/Visual",
            },
        };

        using (var first = new DevToolsSettingsService(initialOptions))
        {
            Assert.Multiple(() =>
            {
                Assert.That(first.ConsoleMaxLogCount, Is.EqualTo(25_000));
                Assert.That(first.ConsoleCaptureAvaloniaLogger, Is.False);
                Assert.That(first.ConsoleAvaloniaLoggerMinLevel, Is.EqualTo(DevToolsLogLevel.Error));
                Assert.That(first.ConsoleCaptureSystemTrace, Is.False);
                Assert.That(first.ConsoleCaptureStandardOutput, Is.True);
                Assert.That(first.ConsoleCaptureUnobservedTaskExceptions, Is.False);
                Assert.That(first.ConsoleGroupDuplicates, Is.False);
                Assert.That(first.ConsoleCaptureFilter, Is.EqualTo("-Avalonia/Visual"));
            });

            first.ConsoleMaxLogCount = 10; // Clamped to min.
            Assert.That(first.ConsoleMaxLogCount, Is.EqualTo(DevToolsSettingsService.MinConsoleMaxLogCount));
            first.ConsoleMaxLogCount = 2_000;
            first.ConsoleCaptureAvaloniaLogger = true;
            first.ConsoleAvaloniaLoggerMinLevel = DevToolsLogLevel.Debug;
            first.ConsoleCaptureSystemTrace = true;
            first.ConsoleCaptureStandardOutput = false;
            first.ConsoleCaptureUnobservedTaskExceptions = true;
            first.ConsoleGroupDuplicates = true;
            first.ConsoleCaptureFilter = "-Binding";
            first.SaveNow();
        }

        using (var second = new DevToolsSettingsService(
                   new DevToolsOptions
                   {
                       SettingsDirectory = _tempDir,
                       SettingsProfile = "ConsoleProfile",
                       Console = new ConsoleOptions
                       {
                           MaxLogCount = 10_000,
                           CaptureAvaloniaLogger = false,
                           AvaloniaLoggerMinLevel = DevToolsLogLevel.Fatal,
                           CaptureSystemTrace = false,
                           CaptureStandardOutput = true,
                           CaptureUnobservedTaskExceptions = false,
                           GroupConsecutiveDuplicates = false,
                           CaptureFilter = "-Trace",
                       },
                   }))
        {
            Assert.Multiple(() =>
            {
                Assert.That(second.ConsoleMaxLogCount, Is.EqualTo(2_000));
                Assert.That(second.ConsoleCaptureAvaloniaLogger, Is.True);
                Assert.That(second.ConsoleAvaloniaLoggerMinLevel, Is.EqualTo(DevToolsLogLevel.Debug));
                Assert.That(second.ConsoleCaptureSystemTrace, Is.True);
                Assert.That(second.ConsoleCaptureStandardOutput, Is.False);
                Assert.That(second.ConsoleCaptureUnobservedTaskExceptions, Is.True);
                Assert.That(second.ConsoleGroupDuplicates, Is.True);
                Assert.That(second.ConsoleCaptureFilter, Is.EqualTo("-Binding"));
            });

            second.ResetToDefaults();
            Assert.Multiple(() =>
            {
                Assert.That(second.ConsoleMaxLogCount, Is.EqualTo(10_000));
                Assert.That(second.ConsoleCaptureAvaloniaLogger, Is.False);
                Assert.That(second.ConsoleAvaloniaLoggerMinLevel, Is.EqualTo(DevToolsLogLevel.Fatal));
                Assert.That(second.ConsoleCaptureSystemTrace, Is.False);
                Assert.That(second.ConsoleCaptureStandardOutput, Is.True);
                Assert.That(second.ConsoleCaptureUnobservedTaskExceptions, Is.False);
                Assert.That(second.ConsoleGroupDuplicates, Is.False);
                Assert.That(second.ConsoleCaptureFilter, Is.EqualTo("-Trace"));
            });
        }
    }

    [Test]
    public void DismissBannerCommand_PersistsState_AndResetToDefaultsRestoresVisibility()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            using var session = new DevToolsSession(
                app,
                new DevToolsOptions
                {
                    SettingsDirectory = _tempDir,
                    SettingsProfile = "BannerTest",
                    PersistSettings = true,
                });
            var window = new DevToolsWindow(session);
            try
            {
                var vm = window.DataContext as DevToolsShellViewModel;
                Assert.That(vm, Is.Not.Null);
                if (vm is null)
                {
                    return;
                }

                Assert.That(vm.IsBannerVisible, Is.True);
                Assert.That(session.Settings.IsAccelerateBannerDismissed, Is.False);

                vm.DismissBannerCommand.Execute(null);
                Assert.That(vm.IsBannerVisible, Is.False);
                Assert.That(session.Settings.IsAccelerateBannerDismissed, Is.True);

                session.Settings.SaveNow();
                using (var reloaded = new DevToolsSettingsService(
                           new DevToolsOptions
                           {
                               SettingsDirectory = _tempDir,
                               SettingsProfile = "BannerTest",
                               PersistSettings = true,
                           }))
                {
                    Assert.That(reloaded.IsAccelerateBannerDismissed, Is.True);
                }

                session.Settings.ResetToDefaults();
                Assert.That(vm.IsBannerVisible, Is.True);
                Assert.That(session.Settings.IsAccelerateBannerDismissed, Is.False);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void WindowAndSplitterSettings_InitializeFromOptions_Clamp_Persist_AndReset()
    {
        var customOptions = new DevToolsOptions
        {
            SettingsDirectory = _tempDir,
            SettingsProfile = "WindowSplitters",
            Size = new Size(1024, 680),
            PersistSettings = true,
        };

        using (var first = new DevToolsSettingsService(customOptions))
        {
            Assert.Multiple(() =>
            {
                Assert.That(first.WindowWidth, Is.EqualTo(1024).Within(0.01));
                Assert.That(first.WindowHeight, Is.EqualTo(680).Within(0.01));
                Assert.That(first.WindowMaximized, Is.False);
                Assert.That(first.ElementsTreePaneRatio, Is.EqualTo(DevToolsColumnDefaults.DefaultElementsTreePaneRatio).Within(0.001));
                Assert.That(first.ChangesPreviewPaneWidth, Is.EqualTo(DevToolsColumnDefaults.DefaultChangesPreviewPaneWidth).Within(0.01));
                Assert.That(first.EventsWaterfallPaneWidth, Is.EqualTo(DevToolsColumnDefaults.DefaultEventsWaterfallPaneWidth).Within(0.01));
                Assert.That(first.ElementEventsWaterfallHeight, Is.EqualTo(DevToolsColumnDefaults.DefaultElementEventsWaterfallHeight).Within(0.01));
            });

            first.WindowWidth = 99999;
            first.WindowHeight = 10;
            first.WindowMaximized = true;
            first.ElementsTreePaneRatio = 0.01;
            first.ChangesPreviewPaneWidth = 512;
            first.EventsWaterfallPaneWidth = 440;
            first.ElementEventsWaterfallHeight = 290;
            first.SaveNow();
        }

        using (var reloaded = new DevToolsSettingsService(
                   new DevToolsOptions
                   {
                       SettingsDirectory = _tempDir,
                       SettingsProfile = "WindowSplitters",
                       Size = new Size(1280, 720),
                       PersistSettings = true,
                   }))
        {
            Assert.Multiple(() =>
            {
                Assert.That(reloaded.WindowWidth, Is.EqualTo(DevToolsColumnDefaults.MaxWindowWidth).Within(0.01));
                Assert.That(reloaded.WindowHeight, Is.EqualTo(DevToolsColumnDefaults.MinWindowHeight).Within(0.01));
                Assert.That(reloaded.WindowMaximized, Is.True);
                Assert.That(reloaded.ElementsTreePaneRatio, Is.EqualTo(DevToolsColumnDefaults.MinElementsTreePaneRatio).Within(0.001));
                Assert.That(reloaded.ChangesPreviewPaneWidth, Is.EqualTo(512).Within(0.01));
                Assert.That(reloaded.EventsWaterfallPaneWidth, Is.EqualTo(440).Within(0.01));
                Assert.That(reloaded.ElementEventsWaterfallHeight, Is.EqualTo(290).Within(0.01));
            });

            reloaded.ResetToDefaults();
            Assert.Multiple(() =>
            {
                Assert.That(reloaded.WindowWidth, Is.EqualTo(1280).Within(0.01));
                Assert.That(reloaded.WindowHeight, Is.EqualTo(720).Within(0.01));
                Assert.That(reloaded.WindowMaximized, Is.False);
                Assert.That(reloaded.ElementsTreePaneRatio, Is.EqualTo(DevToolsColumnDefaults.DefaultElementsTreePaneRatio).Within(0.001));
                Assert.That(reloaded.ChangesPreviewPaneWidth, Is.EqualTo(DevToolsColumnDefaults.DefaultChangesPreviewPaneWidth).Within(0.01));
                Assert.That(reloaded.EventsWaterfallPaneWidth, Is.EqualTo(DevToolsColumnDefaults.DefaultEventsWaterfallPaneWidth).Within(0.01));
                Assert.That(reloaded.ElementEventsWaterfallHeight, Is.EqualTo(DevToolsColumnDefaults.DefaultElementEventsWaterfallHeight).Within(0.01));
            });
        }
    }

    [Test]
    public void ComputeStartupPosition_CentersWindowInsideWorkingArea()
    {
        var workingArea = new PixelRect(1920, 40, 1920, 1040);
        var centered = DevToolsWindow.ComputeStartupPosition(workingArea, new Size(1000, 600), scaling: 1.0);
        var clamped = DevToolsWindow.ComputeStartupPosition(workingArea, new Size(2400, 1400), scaling: 1.0);
        var scaled = DevToolsWindow.ComputeStartupPosition(workingArea, new Size(800, 400), scaling: 1.5);

        Assert.Multiple(() =>
        {
            Assert.That(centered, Is.EqualTo(new PixelPoint(1920 + 460, 40 + 220)));
            Assert.That(clamped, Is.EqualTo(new PixelPoint(1920, 40)));
            Assert.That(scaled, Is.EqualTo(new PixelPoint(1920 + 360, 40 + 220)));
        });
    }

    [Test]
    public void SplitterPersistence_RestoresAndSavesOnDragCompleted()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var grid = new Grid
            {
                Width = 800,
                Height = 400,
                ColumnDefinitions =
                [
                    new ColumnDefinition(1, GridUnitType.Star),
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(1, GridUnitType.Star),
                ],
            };
            var splitter = new GridSplitter { Width = 4, [Grid.ColumnProperty] = 1 };
            grid.Children.Add(splitter);

            double savedRatio = 0.35;
            using var sub = SplitterPersistence.AttachColumnStarRatio(
                grid,
                0,
                2,
                splitter,
                () => savedRatio,
                r => savedRatio = r);

            var window = new Window { Width = 800, Height = 400, Content = grid };
            window.Show();
            try
            {
                window.UpdateLayout();
                Assert.That(grid.ColumnDefinitions[0].Width.Value, Is.EqualTo(0.35).Within(0.001));

                grid.ColumnDefinitions[0].Width = new GridLength(600, GridUnitType.Pixel);
                grid.ColumnDefinitions[2].Width = new GridLength(196, GridUnitType.Pixel);
                window.UpdateLayout();

                splitter.RaiseEvent(new VectorEventArgs
                {
                    RoutedEvent = Thumb.DragCompletedEvent,
                    Vector = new Vector(100, 0),
                });

                Assert.That(savedRatio, Is.EqualTo(600.0 / 796.0).Within(0.01));
            }
            finally
            {
                window.Close();
            }

            var pixelGrid = new Grid
            {
                Width = 600,
                Height = 400,
                RowDefinitions =
                [
                    new RowDefinition(1, GridUnitType.Star),
                    new RowDefinition(GridLength.Auto),
                    new RowDefinition(200, GridUnitType.Pixel),
                ],
            };
            var rowSplitter = new GridSplitter { Height = 4, [Grid.RowProperty] = 1 };
            pixelGrid.Children.Add(rowSplitter);

            double savedHeight = 260;
            using var rowSub = SplitterPersistence.AttachRowPixelHeight(
                pixelGrid,
                2,
                rowSplitter,
                () => savedHeight,
                h => savedHeight = h);

            var rowWindow = new Window { Width = 600, Height = 400, Content = pixelGrid };
            rowWindow.Show();
            try
            {
                rowWindow.UpdateLayout();
                Assert.That(pixelGrid.RowDefinitions[2].Height.Value, Is.EqualTo(260).Within(0.01));

                pixelGrid.RowDefinitions[2].Height = new GridLength(180, GridUnitType.Pixel);
                rowWindow.UpdateLayout();
                rowSplitter.RaiseEvent(new VectorEventArgs
                {
                    RoutedEvent = Thumb.DragCompletedEvent,
                    Vector = new Vector(0, 80),
                });
                Assert.That(savedHeight, Is.EqualTo(180).Within(0.01));
            }
            finally
            {
                rowWindow.Close();
            }
        });
    }
}
