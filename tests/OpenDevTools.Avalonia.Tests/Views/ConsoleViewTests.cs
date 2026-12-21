using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.Console;
using OpenDevTools.Avalonia.Views;
using OpenDevTools.Avalonia.Views.Console;

namespace OpenDevTools.Avalonia.Tests.Views;

[TestFixture]
[NonParallelizable]
public class ConsoleViewTests
{
    private static DevToolsOptions CreateIsolatedOptions() =>
        new()
        {
            PersistSettings = false,
            Console = new ConsoleOptions
            {
                CaptureAvaloniaLogger = false,
                CaptureSystemTrace = false,
                CaptureStandardOutput = false,
                CaptureUnobservedTaskExceptions = false,
            },
        };

    [Test]
    public void DevToolsWindow_ConsoleTab_DisplaysLogs_SupportsMultiExpandLazyDetails_AndCollapseAll()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            using var handle = app.AttachDevTools(CreateIsolatedOptions());
            var collector = app.GetDevToolsLogCollector();
            Assert.That(collector, Is.Not.Null);
            if (collector is null)
            {
                return;
            }

            collector.Log(
                DevToolsLogLevel.Information,
                "Request completed",
                source: "Http",
                category: "Client",
                properties: [new KeyValuePair<string, object?>("status", 200), new KeyValuePair<string, object?>("path", "/api/items")]);
            collector.Log(
                DevToolsLogLevel.Warning,
                "Slow layout pass",
                source: "Avalonia",
                category: "Layout");
            collector.Log(
                DevToolsLogLevel.Error,
                "Unhandled crash",
                source: "App",
                category: "UI",
                exception: new InvalidOperationException("bad state"),
                properties: [new KeyValuePair<string, object?>("retry", false)]);

            using var session = new DevToolsSession(app, CreateIsolatedOptions());
            session.LogCollector.Log(
                DevToolsLogLevel.Information,
                "Request completed",
                source: "Http",
                category: "Client",
                properties: [new KeyValuePair<string, object?>("status", 200), new KeyValuePair<string, object?>("path", "/api/items")]);
            session.LogCollector.Log(
                DevToolsLogLevel.Error,
                "Unhandled crash",
                source: "App",
                category: "UI",
                exception: new InvalidOperationException("bad state"),
                properties: [new KeyValuePair<string, object?>("retry", false)]);

            var window = new DevToolsWindow(session) { Width = 1100, Height = 700 };
            window.Show();
            try
            {
                window.ViewModel.SelectView(DevToolsViewKind.Console);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var vm = window.ViewModel.Console;
                Assert.That(vm.Rows.Count, Is.EqualTo(2));

                // Collapsed rows must NOT allocate DetailContent.
                Assert.That(vm.Rows[0].DetailContent, Is.Null);
                Assert.That(vm.Rows[1].DetailContent, Is.Null);
                Assert.That(vm.ExpandedCount, Is.EqualTo(0));

                // Option A: multiple rows can be expanded simultaneously!
                vm.Rows[0].IsExpanded = true;
                vm.Rows[1].IsExpanded = true;
                Assert.That(vm.ExpandedCount, Is.EqualTo(2));
                Assert.That(vm.HasExpandedRows, Is.True);
                Assert.That(vm.Rows[0].DetailContent, Is.Not.Null);
                Assert.That(vm.Rows[1].DetailContent, Is.Not.Null);

                // Property search filters inside expanded card.
                var detail0 = vm.Rows[0].DetailContent;
                Assert.That(detail0, Is.Not.Null);
                if (detail0 is not null)
                {
                    Assert.That(detail0.FilteredProperties.Count, Is.EqualTo(2));
                    detail0.PropertySearchText = "status";
                    Assert.That(detail0.FilteredProperties.Count, Is.EqualTo(1));
                    Assert.That(detail0.FilteredProperties[0].Key, Is.EqualTo("status"));
                }

                // Collapse All clears expansion & releases DetailContent.
                vm.CollapseAllCommand.Execute(null);
                Assert.That(vm.ExpandedCount, Is.EqualTo(0));
                Assert.That(vm.Rows[0].DetailContent, Is.Null);
                Assert.That(vm.Rows[1].DetailContent, Is.Null);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void ConsoleViewModel_LevelSolo_FilterChips_FindBar_AndRefreshHoldWorkCorrectly()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            using var session = new DevToolsSession(app, CreateIsolatedOptions());
            using var vm = new ConsoleViewModel(session, () => null, _ => { });
            vm.IsViewActive = true;

            session.LogCollector.Log(DevToolsLogLevel.Information, "alpha info", source: "Core");
            session.LogCollector.Log(DevToolsLogLevel.Warning, "beta warn alpha", source: "UI");
            session.LogCollector.Log(DevToolsLogLevel.Error, "gamma error", source: "UI");
            vm.SyncNow();

            Assert.That(vm.Rows.Count, Is.EqualTo(3));
            Assert.That(vm.InformationCount, Is.EqualTo(1));
            Assert.That(vm.WarningCount, Is.EqualTo(1));
            Assert.That(vm.ErrorCount, Is.EqualTo(1));

            // Solo Warning, then solo again to restore all.
            vm.SoloLevel(DevToolsLogLevel.Warning);
            Assert.That(vm.Rows.Count, Is.EqualTo(1));
            Assert.That(vm.Rows[0].Level, Is.EqualTo(DevToolsLogLevel.Warning));
            vm.SoloLevel(DevToolsLogLevel.Warning);
            Assert.That(vm.Rows.Count, Is.EqualTo(3));

            // Include / Exclude chip conflict replacement.
            var excludeUi = new ConsoleFilterChip(ConsoleFilterChipKind.Source, string.Empty, "UI", IsExclude: true);
            vm.AddFilterChip(excludeUi);
            Assert.That(vm.Rows.Count, Is.EqualTo(1));
            Assert.That(vm.Rows[0].Record.Source, Is.EqualTo("Core"));

            var includeUi = new ConsoleFilterChip(ConsoleFilterChipKind.Source, string.Empty, "UI", IsExclude: false);
            vm.AddFilterChip(includeUi);
            Assert.That(vm.FilterChips.Count, Is.EqualTo(1));
            Assert.That(vm.Rows.Count, Is.EqualTo(2));
            vm.ClearChipsCommand.Execute(null);
            Assert.That(vm.Rows.Count, Is.EqualTo(3));

            // Context-preserving Find bar highlights matches without hiding rows.
            vm.IsFindBarOpen = true;
            vm.FindQuery = "alpha";
            Assert.That(vm.Rows.Count, Is.EqualTo(3));
            Assert.That(vm.FindMatchCount, Is.EqualTo(2));
            Assert.That(vm.FindMatchSummary, Is.EqualTo("1 / 2"));
            vm.FindNextCommand.Execute(null);
            Assert.That(vm.FindMatchSummary, Is.EqualTo("2 / 2"));
            vm.FindNextCommand.Execute(null);
            Assert.That(vm.FindMatchSummary, Is.EqualTo("1 / 2"));
            vm.CloseFindCommand.Execute(null);
            Assert.That(vm.Rows.All(static r => !r.IsFindMatch), Is.True);

            // Hold Ctrl pauses live refresh and flushes on release.
            session.RefreshHold.SetHeld(true);
            session.LogCollector.Log(DevToolsLogLevel.Information, "held-entry", source: "Core");
            Dispatcher.UIThread.RunJobs();
            Assert.That(vm.Rows.Count, Is.EqualTo(3));

            session.RefreshHold.SetHeld(false);
            Dispatcher.UIThread.RunJobs();
            Assert.That(vm.Rows.Count, Is.EqualTo(4));
            Assert.That(vm.Rows[^1].SummaryMessage, Is.EqualTo("held-entry"));
        });
    }

    [Test]
    public void ReadOnlyTimestampTip_ResolvesInMorphingToolTipService_AndKeepsPopupNonHitTestable()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            using var session = new DevToolsSession(app, CreateIsolatedOptions());
            var window = new DevToolsWindow(session) { Width = 1100, Height = 700 };
            window.Show();
            try
            {
                window.ViewModel.SelectView(DevToolsViewKind.Console);
                session.LogCollector.Log(
                    DevToolsLogLevel.Information,
                    "timestamp-tip-log",
                    source: "Http",
                    properties: [new KeyValuePair<string, object?>("method", "GET")]);
                window.ViewModel.Console.SyncNow();
                window.ViewModel.Console.Rows[0].IsExpanded = true;

                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();

                var tsTip = window.ViewModel.Console.Rows[0].TimestampTip;
                Assert.Multiple(() =>
                {
                    Assert.That(window.TryFindResource("ConsoleTimestampTipTemplate", out _), Is.True);
                    Assert.That(window.TryFindResource("ConsoleQuickFilterHoverTipTemplate", out _), Is.False);
                    Assert.That(window.TryFindResource("ConsolePropertyHoverTipTemplate", out _), Is.False);
                    Assert.That(window.ToolTipService.Popup.IsHitTestVisible, Is.False);
                    Assert.That(tsTip.IsoText, Does.EndWith("Z"));
                    Assert.That(tsTip.RelativeTimeText, Is.Not.Empty);
                });

                // Property actions are exposed through commands used by ContextMenu.
                var detail = window.ViewModel.Console.Rows[0].DetailContent;
                Assert.That(detail, Is.Not.Null);
                Assert.That(detail?.FilteredProperties.Count, Is.EqualTo(1));
                detail?.FilteredProperties[0].FilterCommand.Execute(null);
                Assert.That(window.ViewModel.Console.FilterChips.Count, Is.EqualTo(1));
                Assert.That(window.ViewModel.Console.FilterChips[0].DisplayText, Is.EqualTo("method=GET"));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void SwitchingAvaloniaMinLevelToVerboseAtRuntime_DoesNotLeakDetachedDevToolsVisualsOrLoop()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var options = new DevToolsOptions
            {
                PersistSettings = false,
                Console = new ConsoleOptions
                {
                    CaptureAvaloniaLogger = true,
                    AvaloniaLoggerMinLevel = DevToolsLogLevel.Warning,
                    CaptureSystemTrace = false,
                    CaptureStandardOutput = false,
                    CaptureUnobservedTaskExceptions = false,
                },
            };

            using var session = new DevToolsSession(app, options);
            var window = new DevToolsWindow(session) { Width = 1100, Height = 700 };
            window.Show();
            try
            {
                window.ViewModel.SelectView(DevToolsViewKind.Console);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();

                // Lower min level to Verbose while DevToolsWindow is already open and loaded.
                session.Settings.ConsoleAvaloniaLoggerMinLevel = DevToolsLogLevel.Verbose;

                // Emit host logs, expand/collapse rows, clear, and switch views back and forth.
                for (var i = 0; i < 150; i++)
                {
                    session.LogCollector.Log(DevToolsLogLevel.Information, $"host-burst-{i}", source: "Host");
                }

                var consoleVm = window.ViewModel.Console;
                consoleVm.SyncNow();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();

                consoleVm.Rows[0].IsExpanded = true;
                consoleVm.Rows[1].IsExpanded = true;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                consoleVm.CollapseAllCommand.Execute(null);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                window.ViewModel.SelectView(DevToolsViewKind.Settings);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.ViewModel.SelectView(DevToolsViewKind.Console);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();

                session.LogCollector.Clear();
                consoleVm.SyncNow();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();

                var snapshot = new List<DevToolsLogRecord>();
                session.LogCollector.CopySnapshot(snapshot, out _);
                var leakedVisualLogs = snapshot
                    .Where(static r => r.Source == "Avalonia" &&
                        r.Category == "Visual" &&
                        (r.Message.Contains("Detached from visual tree", StringComparison.Ordinal) ||
                            r.Message.Contains("Attached to visual tree", StringComparison.Ordinal)))
                    .ToList();
                Assert.That(leakedVisualLogs, Is.Empty, "DevTools visual attach/detach logs must never leak into Console.");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void ConsoleViewModel_SteadyStateRingEviction_UpdatesIncrementallyWithoutFullRebuild_AndUpdatesCoalescedTailInPlace()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var options = new DevToolsOptions
            {
                PersistSettings = false,
                Console = new ConsoleOptions
                {
                    MaxLogCount = 100,
                    CaptureAvaloniaLogger = false,
                    CaptureSystemTrace = false,
                    CaptureStandardOutput = false,
                    CaptureUnobservedTaskExceptions = false,
                    GroupConsecutiveDuplicates = true,
                },
            };

            using var session = new DevToolsSession(app, options);
            using var vm = new ConsoleViewModel(session, () => null, _ => { });
            vm.IsViewActive = true;

            for (var i = 1; i <= 100; i++)
            {
                session.LogCollector.Log(DevToolsLogLevel.Information, $"inf-{i}");
            }

            for (var i = 1; i <= 50; i++)
            {
                session.LogCollector.Log(DevToolsLogLevel.Warning, $"wrn-{i}");
            }

            vm.SyncNow();
            Assert.That(vm.Rows.Count, Is.EqualTo(150));
            var survivingInfoRow = vm.Rows[60]; // inf-61
            var pinnedWarningRow = vm.Rows[100]; // wrn-1

            // Stream 50 more Information entries past the per-level cap (100); oldest INF evicts while WRN stays intact.
            for (var i = 101; i <= 150; i++)
            {
                session.LogCollector.Log(DevToolsLogLevel.Information, $"inf-{i}");
            }

            vm.SyncNow();
            Assert.Multiple(() =>
            {
                Assert.That(vm.Rows.Count, Is.EqualTo(150));
                Assert.That(vm.Rows[10], Is.SameAs(survivingInfoRow));
                Assert.That(vm.Rows[50], Is.SameAs(pinnedWarningRow));
                Assert.That(vm.InformationCount, Is.EqualTo(100));
                Assert.That(vm.WarningCount, Is.EqualTo(50));
            });

            // Coalesce consecutive duplicate tail entries in-place.
            var tailRow = vm.Rows[^1];
            Assert.That(tailRow.RepeatCount, Is.EqualTo(1));
            session.LogCollector.Log(DevToolsLogLevel.Information, "inf-150");
            session.LogCollector.Log(DevToolsLogLevel.Information, "inf-150");
            vm.SyncNow();

            Assert.Multiple(() =>
            {
                Assert.That(vm.Rows.Count, Is.EqualTo(150));
                Assert.That(vm.Rows[^1], Is.SameAs(tailRow));
                Assert.That(tailRow.RepeatCount, Is.EqualTo(3));
                Assert.That(tailRow.IsCoalesced, Is.True);
                Assert.That(tailRow.RepeatBadgeText, Is.EqualTo("3"));
            });

            // Per-level isolation: flooding 250 Verbose logs never evicts existing INF/WRN rows.
            for (var i = 1; i <= 250; i++)
            {
                session.LogCollector.Log(DevToolsLogLevel.Verbose, $"vrb-{i}");
            }

            vm.SyncNow();
            Assert.Multiple(() =>
            {
                Assert.That(vm.InformationCount, Is.EqualTo(100));
                Assert.That(vm.WarningCount, Is.EqualTo(50));
                Assert.That(vm.VerboseCount, Is.EqualTo(100));
                Assert.That(vm.Rows.Count, Is.EqualTo(250));
            });

            // When Verbose is hidden, flooding more Verbose logs must emit zero Rows changes.
            vm.ShowVerbose = false;
            Assert.That(vm.Rows.Count, Is.EqualTo(150));
            var rowsChangesWhileHidden = 0;
            vm.Rows.CollectionChanged += (_, _) => rowsChangesWhileHidden++;
            for (var i = 251; i <= 400; i++)
            {
                session.LogCollector.Log(DevToolsLogLevel.Verbose, $"vrb-{i}");
            }

            vm.SyncNow();
            Assert.Multiple(() =>
            {
                Assert.That(rowsChangesWhileHidden, Is.Zero);
                Assert.That(vm.Rows.Count, Is.EqualTo(150));
                Assert.That(vm.InformationCount, Is.EqualTo(100));
                Assert.That(vm.WarningCount, Is.EqualTo(50));
            });
        });
    }

    [Test]
    public void ConsoleView_AutoScroll_SurvivesEvictionAndExtentChanges_DisengagesOnWheelUp_AndResumesOnToggle()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var options = new DevToolsOptions
            {
                PersistSettings = false,
                Console = new ConsoleOptions
                {
                    MaxLogCount = 100,
                    CaptureAvaloniaLogger = false,
                    CaptureSystemTrace = false,
                    CaptureStandardOutput = false,
                    CaptureUnobservedTaskExceptions = false,
                },
            };

            using var session = new DevToolsSession(app, options);
            var window = new DevToolsWindow(session) { Width = 1100, Height = 450 };
            window.Show();
            try
            {
                window.ViewModel.SelectView(DevToolsViewKind.Console);
                var vm = window.ViewModel.Console;
                for (var i = 1; i <= 100; i++)
                {
                    session.LogCollector.Log(DevToolsLogLevel.Information, $"seed-{i}");
                }

                vm.SyncNow();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var consoleView = window.GetVisualDescendants().OfType<ConsoleView>().First();
                var listBox = consoleView.FindControl<ListBox>("ConsoleList");
                Assert.That(listBox, Is.Not.Null);
                if (listBox is null)
                {
                    return;
                }

                // Trigger eviction + growth: AutoScroll must remain enabled and pinned to tail.
                for (var i = 101; i <= 160; i++)
                {
                    session.LogCollector.Log(DevToolsLogLevel.Information, $"evict-{i}");
                }

                vm.SyncNow();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.That(vm.IsAutoScrollEnabled, Is.True);

                var scrollViewer = listBox.GetVisualDescendants().OfType<ScrollViewer>().First();
                var maxOffset = Math.Max(0.0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
                Assert.That(scrollViewer.Offset.Y, Is.GreaterThanOrEqualTo(maxOffset - 8.0));

                // Wheel up on list must immediately disengage AutoScroll.
                listBox.RaiseEvent(
                    new PointerWheelEventArgs(
                        listBox,
                        new Pointer(1, PointerType.Mouse, isPrimary: true),
                        window,
                        new Point(100, 100),
                        0,
                        new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other),
                        KeyModifiers.None,
                        new Vector(0, 1)));
                Assert.That(vm.IsAutoScrollEnabled, Is.False);

                // Toggling AutoScroll back ON must immediately scroll back to the tail.
                scrollViewer.Offset = new Vector(0, 0);
                vm.ToggleAutoScrollCommand.Execute(null);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                maxOffset = Math.Max(0.0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
                Assert.Multiple(() =>
                {
                    Assert.That(vm.IsAutoScrollEnabled, Is.True);
                    Assert.That(scrollViewer.Offset.Y, Is.GreaterThanOrEqualTo(maxOffset - 8.0));
                });

                // Jumping to an earlier Find match must disengage AutoScroll so new logs do not yank user back.
                vm.IsFindBarOpen = true;
                vm.FindQuery = "evict-110";
                Assert.That(vm.IsAutoScrollEnabled, Is.False);

                // Expanding a row via keyboard (Enter) while AutoScroll is enabled must also disengage AutoScroll.
                vm.ToggleAutoScrollCommand.Execute(null);
                Assert.That(vm.IsAutoScrollEnabled, Is.True);
                var firstRow = vm.Rows[0];
                vm.SelectedRow = firstRow;
                listBox.RaiseEvent(
                    new KeyEventArgs
                    {
                        RoutedEvent = InputElement.KeyDownEvent,
                        Key = Key.Enter,
                        Source = listBox,
                    });
                Assert.Multiple(() =>
                {
                    Assert.That(firstRow.IsExpanded, Is.True);
                    Assert.That(vm.IsAutoScrollEnabled, Is.False);
                });

                // Level filtering must preserve alternating visual container parity via ListBoxAssist.
                vm.ShowInformation = true;
                session.LogCollector.Log(DevToolsLogLevel.Warning, "filter-parity-a");
                session.LogCollector.Log(DevToolsLogLevel.Information, "skip-me");
                session.LogCollector.Log(DevToolsLogLevel.Warning, "filter-parity-b");
                vm.SyncNow();
                vm.SoloLevel(DevToolsLogLevel.Warning);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.Multiple(() =>
                {
                    Assert.That(listBox.ContainerFromIndex(0)?.Classes.Contains("alt-row"), Is.False);
                    Assert.That(listBox.ContainerFromIndex(1)?.Classes.Contains("alt-row"), Is.True);
                });
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void LiveRefreshScheduler_LeadingEdge_ExecutesFirstPromptlyAndThrottlesBurst()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var executions = 0;
            using var scheduler = new LiveRefreshScheduler(
                () => executions++,
                throttleInterval: TimeSpan.FromMilliseconds(200),
                priority: DispatcherPriority.Background,
                leadingEdge: true);

            // First burst executes promptly on the next dispatcher pass (leading edge).
            scheduler.Request();
            scheduler.Request();
            scheduler.Request();
            Dispatcher.UIThread.RunJobs();
            Assert.That(executions, Is.EqualTo(1));

            // Subsequent requests inside the 200ms window defer to the trailing timer.
            scheduler.Request();
            scheduler.Request();
            Dispatcher.UIThread.RunJobs();
            Assert.That(executions, Is.EqualTo(1));
            Assert.That(scheduler.IsPending, Is.True);

            scheduler.FlushIfPending();
            Assert.That(executions, Is.EqualTo(2));
            Assert.That(scheduler.IsPending, Is.False);
        });
    }

    [Test]
    public void OwnershipCache_CachesHostAcrossDetach_AndMarksNewChildrenInReusedDevToolsContainer()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var hostChild = new TextBlock { Text = "host" };
            var hostWindow = new Window { Content = hostChild };
            hostWindow.Show();
            try
            {
                hostWindow.UpdateLayout();

                Assert.Multiple(() =>
                {
                    Assert.That(Internals.AvaloniaInternals.DoesBelongToDevTools(hostChild), Is.False);
                    Assert.That(Internals.AvaloniaInternals.TryGetKnownOwnership(hostChild, out var isDevTools), Is.True);
                    Assert.That(isDevTools, Is.False);
                    Assert.That(Internals.AvaloniaInternals.IsHostEventTarget(hostChild), Is.True);
                });

                hostWindow.Content = null;
                hostWindow.UpdateLayout();

                Assert.Multiple(() =>
                {
                    Assert.That(Internals.AvaloniaInternals.TryGetKnownOwnership(hostChild, out var cachedIsDevTools), Is.True);
                    Assert.That(cachedIsDevTools, Is.False);
                    Assert.That(Internals.AvaloniaInternals.DoesBelongToDevTools(hostChild), Is.False);
                });
            }
            finally
            {
                hostWindow.Close();
            }

            var container = new Border();
            Internals.AvaloniaInternals.MarkDevToolsSubtree(container);

            var addedChild = new TextBlock { Text = "new-child" };
            container.Child = addedChild;
            Internals.AvaloniaInternals.MarkDevToolsSubtree(container);

            Assert.Multiple(() =>
            {
                Assert.That(Internals.AvaloniaInternals.TryGetKnownOwnership(addedChild, out var childIsDevTools), Is.True);
                Assert.That(childIsDevTools, Is.True);
            });
        });
    }
}
