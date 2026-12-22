using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.Events;
using OpenDevTools.Avalonia.Views;

namespace OpenDevTools.Avalonia.Tests.Services;

[TestFixture]
public class EventFlightRecorderTests
{
    private static readonly RoutedEvent<RoutedEventArgs> TestTunnelBubbleEvent =
        RoutedEvent.Register<EventFlightRecorderTests, RoutedEventArgs>(
            "TestTunnelBubble",
            RoutingStrategies.Tunnel | RoutingStrategies.Bubble);

    private static readonly RoutedEvent<RoutedEventArgs> TestDirectEvent =
        RoutedEvent.Register<EventFlightRecorderTests, RoutedEventArgs>(
            "TestDirect",
            RoutingStrategies.Direct);

    private static readonly RoutedEvent<RoutedEventArgs> TestFilteredEvent =
        RoutedEvent.Register<EventFlightRecorderTests, RoutedEventArgs>(
            "TestFiltered",
            RoutingStrategies.Direct);

    private static DevToolsSettingsService CreateMemorySettings(
        bool enabled = true,
        int maxCount = 10_000,
        int maxMemoryMb = 16,
        bool groupDuplicates = true,
        string captureFilter = "")
    {
        return new DevToolsSettingsService(
            new DevToolsOptions
            {
                PersistSettings = false,
                EventRecorder = new EventRecorderOptions
                {
                    Enabled = enabled,
                    MaxEventCount = maxCount,
                    MaxMemoryMegabytes = maxMemoryMb,
                    GroupDuplicates = groupDuplicates,
                    CaptureFilter = captureFilter,
                },
            });
    }

    [Test]
    public void TunnelAndBubble_MergeIntoSingleEntry_WithOrderedHops()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            using var settings = CreateMemorySettings(groupDuplicates: false);
            using var recorder = new EventFlightRecorderService(settings, new EventRecorderOptions());

            var leaf = new Border { Name = "Leaf" };
            var parent = new StackPanel { Name = "Parent", Children = { leaf } };
            var window = new Window { Name = "HostWindow", Content = parent };
            window.Show();
            try
            {
                recorder.Clear();
                parent.AddHandler(TestTunnelBubbleEvent, (_, _) => { }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
                leaf.AddHandler(TestTunnelBubbleEvent, (_, _) => { }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);

                leaf.RaiseEvent(new RoutedEventArgs(TestTunnelBubbleEvent));

                var entries = recorder.GetSnapshot();
                Assert.That(entries.Count, Is.EqualTo(1));

                var entry = entries[0];
                Assert.That(entry.RoutedEvent, Is.SameAs(TestTunnelBubbleEvent));
                Assert.That(entry.Source?.Matches(leaf), Is.True);
                Assert.That(entry.ObservedRoutes, Is.EqualTo(RoutingStrategies.Tunnel | RoutingStrategies.Bubble));
                Assert.That(entry.IsHandled, Is.False);
                Assert.That(entry.HandledBy, Is.Null);

                var tunnelEnd = -1;
                var bubbleStart = -1;
                for (var i = 0; i < entry.Hops.Count; i++)
                {
                    if (entry.Hops[i].Route == RoutingStrategies.Tunnel)
                    {
                        tunnelEnd = i;
                    }
                    else if (bubbleStart < 0 && entry.Hops[i].Route == RoutingStrategies.Bubble)
                    {
                        bubbleStart = i;
                    }
                }

                Assert.That(tunnelEnd, Is.GreaterThanOrEqualTo(0));
                Assert.That(bubbleStart, Is.GreaterThan(tunnelEnd));
                Assert.That(entry.Hops.Any(h => h.Route == RoutingStrategies.Tunnel && h.Target.Matches(parent)), Is.True);
                Assert.That(entry.Hops.Any(h => h.Route == RoutingStrategies.Bubble && h.Target.Matches(leaf)), Is.True);
                Assert.That(entry.Hops.Any(h => h.Route == RoutingStrategies.Bubble && h.Target.Matches(parent)), Is.True);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void HandledBy_AttributesClassHandler_WhenClickingChildInsideButton()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            using var settings = CreateMemorySettings(groupDuplicates: false);
            using var recorder = new EventFlightRecorderService(settings, new EventRecorderOptions());

            var label = new TextBlock { Name = "Caption", Text = "Click me" };
            var button = new Button { Name = "SubmitButton", Content = label };
            var window = new Window { Content = button, Width = 300, Height = 200 };
            window.Show();
            window.UpdateLayout();
            try
            {
                recorder.Clear();

                var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
                var props = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
                var pressedArgs = new PointerPressedEventArgs(
                    label,
                    pointer,
                    window,
                    new Point(10, 10),
                    timestamp: 1,
                    props,
                    KeyModifiers.None);

                label.RaiseEvent(pressedArgs);

                var entry = recorder.GetSnapshot().LastOrDefault(e => ReferenceEquals(e.RoutedEvent, InputElement.PointerPressedEvent));
                Assert.That(entry, Is.Not.Null);
                if (entry is null)
                {
                    return;
                }

                Assert.That(entry.IsHandled, Is.True);
                Assert.That(entry.Source?.Matches(label), Is.True);
                Assert.That(
                    entry.HandledBy?.Matches(button),
                    Is.True,
                    $"Expected Button to handle event, actual: {entry.HandledBy?.LastKnownDescription}");
                Assert.That(entry.HandledBy?.Matches(label), Is.False);
                Assert.That(entry.Hops.Count(h => h.DidHandle), Is.EqualTo(1));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void HandledBy_AttributesInstanceHandler_OnBubbleAndTunnelAndLastHop()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            using var settings = CreateMemorySettings(groupDuplicates: false);
            using var recorder = new EventFlightRecorderService(settings, new EventRecorderOptions());

            // Bubble instance handler on inner Border.
            var inner = new Border { Name = "Inner" };
            var middle = new StackPanel { Name = "Middle", Children = { inner } };
            var outer = new Grid { Name = "Outer", Children = { middle } };
            var window = new Window { Name = "Win", Content = outer };
            window.Show();
            try
            {
                EventHandler<RoutedEventArgs> bubbleHandler = (_, args) => args.Handled = true;
                inner.AddHandler(TestTunnelBubbleEvent, bubbleHandler, RoutingStrategies.Bubble);
                inner.RaiseEvent(new RoutedEventArgs(TestTunnelBubbleEvent));
                var bubbleEntry = recorder.GetSnapshot().Last();
                Assert.That(bubbleEntry.HandledBy?.Matches(inner), Is.True);
                Assert.That(bubbleEntry.FinalRoute, Is.EqualTo(RoutingStrategies.Bubble));

                // Tunnel instance handler on middle StackPanel.
                inner.RemoveHandler(TestTunnelBubbleEvent, bubbleHandler);
                recorder.Clear();
                EventHandler<RoutedEventArgs> tunnelHandler = (_, args) => args.Handled = true;
                middle.AddHandler(TestTunnelBubbleEvent, tunnelHandler, RoutingStrategies.Tunnel);
                inner.RaiseEvent(new RoutedEventArgs(TestTunnelBubbleEvent));
                var tunnelEntry = recorder.GetSnapshot().Last();
                Assert.That(tunnelEntry.HandledBy?.Matches(middle), Is.True);
                Assert.That(tunnelEntry.FinalRoute, Is.EqualTo(RoutingStrategies.Tunnel));

                // Last-hop instance handler on Window.
                middle.RemoveHandler(TestTunnelBubbleEvent, tunnelHandler);
                recorder.Clear();
                window.AddHandler(TestTunnelBubbleEvent, bubbleHandler, RoutingStrategies.Bubble);
                inner.RaiseEvent(new RoutedEventArgs(TestTunnelBubbleEvent));
                var lastHopEntry = recorder.GetSnapshot().Last();
                Assert.That(lastHopEntry.HandledBy?.Matches(window), Is.True);
                Assert.That(lastHopEntry.FinalRoute, Is.EqualTo(RoutingStrategies.Bubble));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void PerHopDuration_CapturesSlowHandler()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            using var settings = CreateMemorySettings(groupDuplicates: false);
            using var recorder = new EventFlightRecorderService(settings, new EventRecorderOptions());

            var target = new Border { Name = "SlowTarget" };
            var window = new Window { Content = target };
            window.Show();
            try
            {
                var waitTicks = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(3));
                target.AddHandler(
                    TestDirectEvent,
                    (_, _) =>
                    {
                        var start = Stopwatch.GetTimestamp();
                        while (Stopwatch.GetTimestamp() - start < waitTicks)
                        {
                            // Busy-wait briefly so hop duration is deterministically measurable.
                        }
                    });

                target.RaiseEvent(new RoutedEventArgs(TestDirectEvent));

                var entry = recorder.GetSnapshot().Last();
                var targetHop = entry.Hops.First(h => h.Target.Matches(target));
                Assert.That(targetHop.Duration, Is.GreaterThan(TimeSpan.FromMilliseconds(1)));
                Assert.That(entry.Duration, Is.GreaterThanOrEqualTo(targetHop.Duration));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void SmartMode_CoalescesHighFrequencyPointerMovedAndWheel_WithinWindow()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            using var settings = CreateMemorySettings();
            using var recorder = new EventFlightRecorderService(
                settings,
                new EventRecorderOptions { HighFrequencyCoalesceWindow = TimeSpan.FromSeconds(5) });

            var surface = new Border
            {
                Name = "Surface",
                Width = 200,
                Height = 200,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
            };
            var window = new Window { Content = surface };
            window.Show();
            try
            {
                recorder.Clear();
                var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);

                void RaiseMove(double x, double y)
                {
                    surface.RaiseEvent(
                        new PointerEventArgs(
                            InputElement.PointerMovedEvent,
                            surface,
                            pointer,
                            window,
                            new Point(x, y),
                            timestamp: 1,
                            PointerPointProperties.None,
                            KeyModifiers.None));
                }

                void RaiseWheel(double dx, double dy)
                {
                    surface.RaiseEvent(
                        new PointerWheelEventArgs(
                            surface,
                            pointer,
                            window,
                            new Point(10, 10),
                            timestamp: 1,
                            PointerPointProperties.None,
                            KeyModifiers.None,
                            new Vector(dx, dy)));
                }

                RaiseMove(1, 2);
                RaiseMove(5, 6);
                RaiseMove(20, 30);

                surface.RaiseEvent(
                    new PointerPressedEventArgs(
                        surface,
                        pointer,
                        window,
                        new Point(20, 30),
                        timestamp: 2,
                        new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                        KeyModifiers.None));

                RaiseMove(25, 35);
                RaiseMove(40, 50);

                RaiseWheel(0, -1);
                RaiseWheel(0, -2);

                var smartEntries = recorder.GetSnapshot();
                Assert.That(smartEntries.Count, Is.EqualTo(4));
                Assert.That(smartEntries[0].RepeatCount, Is.EqualTo(3));
                Assert.That(smartEntries[0].IsCoalesced, Is.True);
                Assert.That(smartEntries[0].PayloadSummary, Does.Contain("(1,2) → (20,30)"));
                Assert.That(smartEntries[0].PayloadSummary, Does.Not.Contain("×3"));
                Assert.That(smartEntries[0].MaxEventDuration, Is.LessThanOrEqualTo(smartEntries[0].TotalProcessingDuration));
                Assert.That(smartEntries[0].SpanDuration, Is.GreaterThanOrEqualTo(smartEntries[0].MaxEventDuration));
                Assert.That(smartEntries[1].RoutedEvent, Is.SameAs(InputElement.PointerPressedEvent));
                Assert.That(smartEntries[2].RepeatCount, Is.EqualTo(2));
                Assert.That(smartEntries[3].RepeatCount, Is.EqualTo(2));
                Assert.That(smartEntries[3].PayloadSummary, Does.Contain("Δ(0, -3)"));
                Assert.That(smartEntries[3].PayloadSummary, Does.Not.Contain("×2"));

                recorder.Clear();
                settings.EventRecorderGroupDuplicates = false;
                RaiseMove(10, 10);
                RaiseMove(11, 11);

                var allEntries = recorder.GetSnapshot();
                Assert.That(allEntries.Count, Is.EqualTo(2));
                Assert.That(allEntries[0].RepeatCount, Is.EqualTo(1));
                Assert.That(allEntries[1].RepeatCount, Is.EqualTo(1));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void CaptureFilter_SkipsSubscribingExcludedEvents_AndUpdatesLive()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            // Ensure static fields are initialized before EventFlightRecorderService snapshots RoutedEventRegistry.
            _ = TestDirectEvent;
            _ = TestFilteredEvent;

            using var settings = CreateMemorySettings(captureFilter: "-TestFiltered, -InputElement.PointerMoved");
            using var recorder = new EventFlightRecorderService(settings, new EventRecorderOptions());

            var surface = new Border { Name = "Surface" };
            var window = new Window { Content = surface };
            window.Show();
            try
            {
                Assert.That(TestFilteredEvent.HasRaisedSubscriptions, Is.False);
                Assert.That(TestDirectEvent.HasRaisedSubscriptions, Is.True);

                recorder.Clear();
                var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
                surface.RaiseEvent(
                    new PointerEventArgs(
                        InputElement.PointerMovedEvent,
                        surface,
                        pointer,
                        window,
                        new Point(10, 10),
                        timestamp: 1,
                        PointerPointProperties.None,
                        KeyModifiers.None));
                surface.RaiseEvent(new RoutedEventArgs(TestFilteredEvent));
                surface.RaiseEvent(new RoutedEventArgs(TestDirectEvent));

                var entries = recorder.GetSnapshot();
                Assert.That(entries.Count, Is.EqualTo(1));
                Assert.That(entries[0].RoutedEvent, Is.SameAs(TestDirectEvent));

                // Clearing the capture filter subscribes previously excluded events live.
                settings.EventRecorderCaptureFilter = string.Empty;
                Assert.That(TestFilteredEvent.HasRaisedSubscriptions, Is.True);
                surface.RaiseEvent(new RoutedEventArgs(TestFilteredEvent));
                Assert.That(recorder.GetSnapshot().Last().RoutedEvent, Is.SameAs(TestFilteredEvent));

                // Re-adding the exclude rule unsubscribes it live.
                settings.EventRecorderCaptureFilter = "-EventFlightRecorderTests.TestFiltered";
                Assert.That(TestFilteredEvent.HasRaisedSubscriptions, Is.False);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void LazyControlType_AutoDiscoversNewlyRegisteredRoutedEvent_OnFirstHostEvent()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            using var settings = CreateMemorySettings(groupDuplicates: false);
            using var recorder = new EventFlightRecorderService(settings, new EventRecorderOptions());

            var lazyEvent = RoutedEvent.Register<UnseenHostControl, RoutedEventArgs>(
                $"Lazy_{Guid.NewGuid():N}",
                RoutingStrategies.Direct);
            Assert.That(lazyEvent.HasRaisedSubscriptions, Is.False);

            var hostControl = new UnseenHostControl { Name = "LazyHost" };
            var window = new Window { Content = hostControl };
            window.Show();
            try
            {
                hostControl.RaiseEvent(new RoutedEventArgs(TestDirectEvent));
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs(
                    global::Avalonia.Threading.DispatcherPriority.Background);

                Assert.That(lazyEvent.HasRaisedSubscriptions, Is.True);

                recorder.Clear();
                hostControl.RaiseEvent(new RoutedEventArgs(lazyEvent));
                Assert.That(recorder.GetSnapshot().Any(e => ReferenceEquals(e.RoutedEvent, lazyEvent)), Is.True);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void RingBuffer_EvictsByMaxEventCount_AndMaxMemoryBudget()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            // Count-based eviction.
            using (var countSettings = CreateMemorySettings(groupDuplicates: false, maxCount: 100, maxMemoryMb: 0))
            using (var countRecorder = new EventFlightRecorderService(countSettings, new EventRecorderOptions()))
            {
                var target = new Border();
                var window = new Window { Content = target };
                window.Show();
                try
                {
                    countRecorder.Clear();
                    for (var i = 0; i < 150; i++)
                    {
                        target.RaiseEvent(new RoutedEventArgs(TestDirectEvent));
                    }

                    var snapshot = countRecorder.GetSnapshot();
                    Assert.That(countRecorder.Count, Is.EqualTo(100));
                    Assert.That(countRecorder.DroppedCount, Is.EqualTo(50));
                    Assert.That(snapshot[^1].SequenceId - snapshot[0].SequenceId, Is.EqualTo(99));
                }
                finally
                {
                    window.Close();
                }
            }

            // Memory-based soft cap eviction using a deep chain so each event estimates ~4+ KB.
            using (var memSettings = CreateMemorySettings(groupDuplicates: false, maxCount: 1000, maxMemoryMb: 1))
            using (var memRecorder = new EventFlightRecorderService(memSettings, new EventRecorderOptions()))
            {
                var root = new Border();
                var current = root;
                for (var i = 0; i < 110; i++)
                {
                    var child = new Border();
                    current.Child = child;
                    current = child;
                }

                var window = new Window { Content = root };
                window.Show();
                try
                {
                    memRecorder.Clear();
                    for (var i = 0; i < 320; i++)
                    {
                        current.RaiseEvent(new RoutedEventArgs(TestTunnelBubbleEvent));
                    }

                    Assert.That(memRecorder.Count, Is.LessThan(320));
                    Assert.That(memRecorder.DroppedCount, Is.GreaterThan(0));
                    Assert.That(memRecorder.EstimatedBytes, Is.LessThanOrEqualTo(1024L * 1024L));
                }
                finally
                {
                    window.Close();
                }
            }
        });
    }

    [Test]
    public void DisabledPaused_AndRecordOnAttachFalse_UnsubscribeUntilActive()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            using var settings = CreateMemorySettings(enabled: false);
            using var recorder = new EventFlightRecorderService(settings, new EventRecorderOptions { RecordOnAttach = false });

            var target = new Border();
            var window = new Window { Content = target };
            window.Show();
            try
            {
                Assert.That(recorder.IsActivelyRecording, Is.False);
                Assert.That(recorder.SubscribedEventCount, Is.EqualTo(0));

                target.RaiseEvent(new RoutedEventArgs(TestDirectEvent));
                Assert.That(recorder.Count, Is.EqualTo(0));

                // Still inactive while window is closed and RecordOnAttach is false.
                settings.EventRecorderEnabled = true;
                Assert.That(recorder.IsActivelyRecording, Is.False);
                Assert.That(recorder.SubscribedEventCount, Is.EqualTo(0));
                target.RaiseEvent(new RoutedEventArgs(TestDirectEvent));
                Assert.That(recorder.Count, Is.EqualTo(0));

                // Opening DevTools activates subscriptions.
                recorder.SetDevToolsWindowOpen(true);
                Assert.That(recorder.IsActivelyRecording, Is.True);
                Assert.That(recorder.SubscribedEventCount, Is.GreaterThan(0));
                target.RaiseEvent(new RoutedEventArgs(TestDirectEvent));
                Assert.That(recorder.Count, Is.EqualTo(1));

                // Pausing truly unsubscribes all routed events so HasRaisedSubscriptions drops to false.
                recorder.IsPaused = true;
                Assert.That(recorder.IsActivelyRecording, Is.False);
                Assert.That(recorder.SubscribedEventCount, Is.EqualTo(0));
                Assert.That(TestDirectEvent.HasRaisedSubscriptions, Is.False);
                target.RaiseEvent(new RoutedEventArgs(TestDirectEvent));
                Assert.That(recorder.Count, Is.EqualTo(1));

                // Resuming resubscribes routed events.
                recorder.IsPaused = false;
                Assert.That(recorder.IsActivelyRecording, Is.True);
                Assert.That(recorder.SubscribedEventCount, Is.GreaterThan(0));
                target.RaiseEvent(new RoutedEventArgs(TestDirectEvent));
                Assert.That(recorder.Count, Is.EqualTo(2));

                // Closing DevTools unsubscribes again.
                recorder.SetDevToolsWindowOpen(false);
                Assert.That(recorder.IsActivelyRecording, Is.False);
                Assert.That(recorder.SubscribedEventCount, Is.EqualTo(0));
                target.RaiseEvent(new RoutedEventArgs(TestDirectEvent));
                Assert.That(recorder.Count, Is.EqualTo(2));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void DevToolsSelfIsolation_IgnoresEventsRaisedInsideDevToolsWindow()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var originalClock = AvaloniaInternals.GetGlobalClock();
            try
            {
                // Touch TestDirectEvent before creating DevToolsSession so it is registered in RoutedEventRegistry
                // prior to initial subscription (avoids beforefieldinit lazy initialization when this test runs first).
                _ = TestDirectEvent;

                using var session = new DevToolsSession(
                    app,
                    new DevToolsOptions
                    {
                        PersistSettings = false,
                        EventRecorder = new EventRecorderOptions
                        {
                            Enabled = true,
                            GroupDuplicates = false,
                            RecordOnAttach = true,
                        },
                    });

                var hostTarget = new Border { Name = "HostTarget" };
                var hostWindow = new Window { Content = hostTarget };
                var devToolsWindow = new DevToolsWindow(session);
                var devToolsChild = new Border { Name = "InsideDevTools" };
                devToolsWindow.Content = devToolsChild;

                hostWindow.Show();
                devToolsWindow.Show();
                try
                {
                    session.EventRecorder.Clear();

                    devToolsChild.RaiseEvent(new RoutedEventArgs(TestDirectEvent));
                    Assert.That(session.EventRecorder.Count, Is.EqualTo(0));

                    hostTarget.RaiseEvent(new RoutedEventArgs(TestDirectEvent));
                    var entries = session.EventRecorder.GetSnapshot();
                    Assert.That(entries.Count, Is.EqualTo(1));
                    Assert.That(entries[0].Source?.Matches(hostTarget), Is.True);
                }
                finally
                {
                    devToolsWindow.Close();
                    hostWindow.Close();
                }
            }
            finally
            {
                if (originalClock is not null)
                {
                    AvaloniaInternals.SetGlobalClock(originalClock);
                }
            }
        });
    }

    [Test]
    public void DevToolsSelfIsolation_IgnoresUnloadedEvents_WhenDevToolsContainersDetachOrRecycle()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var originalClock = AvaloniaInternals.GetGlobalClock();
            try
            {
                using var session = new DevToolsSession(
                    app,
                    new DevToolsOptions
                    {
                        PersistSettings = false,
                        EventRecorder = new EventRecorderOptions
                        {
                            Enabled = true,
                            GroupDuplicates = false,
                            RecordOnAttach = true,
                        },
                    });

                var listBox = new ListBox
                {
                    ItemsSource = Enumerable.Range(0, 40).Select(i => $"Item {i}").ToArray(),
                    Height = 120,
                };
                var devToolsWindow = new DevToolsWindow(session) { Content = listBox, Width = 400, Height = 200 };
                devToolsWindow.Show();
                devToolsWindow.UpdateLayout();
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                try
                {
                    session.EventRecorder.Clear();

                    // Replace and clear ItemsSource so realized ListBoxItems and ContentPresenters detach and fire Unloaded.
                    listBox.ItemsSource = Enumerable.Range(100, 40).Select(i => $"NewItem {i}").ToArray();
                    devToolsWindow.UpdateLayout();
                    global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                    listBox.ItemsSource = null;
                    devToolsWindow.UpdateLayout();
                    global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                    Assert.That(session.EventRecorder.Count, Is.EqualTo(0));
                }
                finally
                {
                    devToolsWindow.Close();
                }
            }
            finally
            {
                if (originalClock is not null)
                {
                    AvaloniaInternals.SetGlobalClock(originalClock);
                }
            }
        });
    }

    [Test]
    public void HostUnloadedAndPostDetachCustomEvent_AreRecorded_WhileNeverAttachedPhantomIsIgnored()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            using var settings = CreateMemorySettings(groupDuplicates: false);
            using var recorder = new EventFlightRecorderService(settings, new EventRecorderOptions());

            var hostControl = new Border { Name = "HostCard" };
            var hostWindow = new Window { Content = hostControl };
            hostWindow.Show();
            hostWindow.UpdateLayout();
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            try
            {
                recorder.Clear();

                // Detaching a previously-loaded host control fires Control.Unloaded after visual detachment.
                hostWindow.Content = null;
                hostWindow.UpdateLayout();
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var unloadedEntries = recorder.GetSnapshot();
                Assert.That(
                    unloadedEntries.Any(e => ReferenceEquals(e.RoutedEvent, Control.UnloadedEvent) && e.Source?.Matches(hostControl) == true),
                    Is.True);

                // Raising a custom routed event on the detached host control is still recorded via weak host stamp.
                recorder.Clear();
                hostControl.RaiseEvent(new RoutedEventArgs(TestDirectEvent));
                Assert.That(recorder.Count, Is.EqualTo(1));
                Assert.That(recorder.GetSnapshot()[0].Source?.Matches(hostControl), Is.True);

                // Raising a custom routed event on a never-attached phantom control is ignored.
                var phantom = new Border { Name = "NeverAttached" };
                phantom.RaiseEvent(new RoutedEventArgs(TestDirectEvent));
                Assert.That(recorder.Count, Is.EqualTo(1));
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void TrackedElementRef_PreservesCrimeSceneMetadata_WithoutPreventingGc()
    {
        var (tracked, weak) = CreateEphemeralTrackedRef();

        for (var i = 0; i < 5 && weak.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Assert.That(weak.IsAlive, Is.False);
        Assert.That(tracked.IsAlive, Is.False);
        Assert.That(tracked.LastKnownDescription, Is.EqualTo("Border#EphemeralCard.card"));
        Assert.That(tracked.DisplayNameWithLiveness, Is.EqualTo("Border#EphemeralCard.card (detached)"));
    }

    [Test]
    public void GetEntriesForTarget_FiltersByAllOnRoute_SourceOnly_HandledHere()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            using var settings = CreateMemorySettings(groupDuplicates: false);
            using var recorder = new EventFlightRecorderService(settings, new EventRecorderOptions());

            var child = new Border { Name = "Child" };
            var parent = new StackPanel { Name = "Parent", Children = { child } };
            var window = new Window { Content = parent };
            window.Show();
            try
            {
                recorder.Clear();
                parent.AddHandler(TestTunnelBubbleEvent, (_, args) => args.Handled = true, RoutingStrategies.Bubble);
                child.RaiseEvent(new RoutedEventArgs(TestTunnelBubbleEvent));

                Assert.That(recorder.GetEntriesForTarget(parent, EventTargetScope.AllOnRoute).Count, Is.EqualTo(1));
                Assert.That(recorder.GetEntriesForTarget(parent, EventTargetScope.SourceOnly).Count, Is.EqualTo(0));
                Assert.That(recorder.GetEntriesForTarget(parent, EventTargetScope.HandledHere).Count, Is.EqualTo(1));

                Assert.That(recorder.GetEntriesForTarget(child, EventTargetScope.AllOnRoute).Count, Is.EqualTo(1));
                Assert.That(recorder.GetEntriesForTarget(child, EventTargetScope.SourceOnly).Count, Is.EqualTo(1));
                Assert.That(recorder.GetEntriesForTarget(child, EventTargetScope.HandledHere).Count, Is.EqualTo(0));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void EventTraceExporter_ProducesNeutralFactualMarkdownWithWaterfall()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            using var settings = CreateMemorySettings(groupDuplicates: false);
            using var recorder = new EventFlightRecorderService(settings, new EventRecorderOptions());

            var child = new Border { Name = "ActionItem" };
            var parent = new StackPanel { Name = "Container", Children = { child } };
            var window = new Window { Content = parent };
            window.Show();
            try
            {
                recorder.Clear();
                parent.AddHandler(TestTunnelBubbleEvent, (_, args) => args.Handled = true, RoutingStrategies.Bubble);
                child.RaiseEvent(new RoutedEventArgs(TestTunnelBubbleEvent));

                var entries = recorder.GetSnapshot();
                var traceMarkdown = EventTraceExporter.ExportTraceForAi(entries, scopeDescription: "Border#ActionItem");
                var singleMarkdown = EventTraceExporter.ExportSingleEventForAi(entries[0]);

                Assert.Multiple(() =>
                {
                    Assert.That(traceMarkdown, Does.StartWith("# Avalonia Routed Event Trace"));
                    Assert.That(traceMarkdown, Does.Contain("Recorded by OpenDevTools.Avalonia during runtime inspection."));
                    Assert.That(traceMarkdown, Does.Contain("Scope: Border#ActionItem"));
                    Assert.That(traceMarkdown, Does.Contain("EventFlightRecorderTests.TestTunnelBubble"));
                    Assert.That(traceMarkdown, Does.Contain("handledBy=`StackPanel#Container`"));
                    Assert.That(traceMarkdown, Does.Not.Contain("Apply the following"));

                    Assert.That(singleMarkdown, Does.Contain("## Route Waterfall"));
                    Assert.That(singleMarkdown, Does.Contain("Tunnel ↓"));
                    Assert.That(singleMarkdown, Does.Contain("Bubble ↑"));
                    Assert.That(singleMarkdown, Does.Contain("**[HANDLED]**"));
                });
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void SmartMode_Coalesce_RetainsSlowestHopTrace_SeparatesSpanFromDuration_AndCapsBurstSpan()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            using var settings = CreateMemorySettings();
            using var recorder = new EventFlightRecorderService(
                settings,
                new EventRecorderOptions
                {
                    HighFrequencyCoalesceWindow = TimeSpan.FromSeconds(5),
                    HighFrequencyMaxCoalesceSpan = TimeSpan.FromMilliseconds(120),
                });

            var surface = new Border { Name = "CoalesceSurface", Width = 200, Height = 200 };
            var window = new Window { Content = surface };
            window.Show();
            try
            {
                var moveIndex = 0;
                var slowTicks = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(4));
                surface.AddHandler(
                    InputElement.PointerMovedEvent,
                    (_, _) =>
                    {
                        moveIndex++;
                        if (moveIndex == 2)
                        {
                            var start = Stopwatch.GetTimestamp();
                            while (Stopwatch.GetTimestamp() - start < slowTicks)
                            {
                                // Make the second occurrence the slowest sample in the burst.
                            }
                        }
                    });

                recorder.Clear();
                var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);

                void RaiseMove(double x, double y)
                {
                    surface.RaiseEvent(
                        new PointerEventArgs(
                            InputElement.PointerMovedEvent,
                            surface,
                            pointer,
                            window,
                            new Point(x, y),
                            timestamp: (ulong)moveIndex,
                            PointerPointProperties.None,
                            KeyModifiers.None));
                }

                // Burst 1: fast -> slow (4ms) -> fast, separated by idle gap still well inside 120ms max span.
                RaiseMove(0, 0);
                Thread.Sleep(20);
                RaiseMove(10, 10);
                RaiseMove(20, 20);

                // Exceed HighFrequencyMaxCoalesceSpan (120ms) while remaining well under 5s gap window.
                Thread.Sleep(150);
                RaiseMove(30, 30);

                var entries = recorder.GetSnapshot();
                Assert.That(entries.Count, Is.EqualTo(2));

                var burst = entries[0];
                Assert.Multiple(() =>
                {
                    Assert.That(burst.RepeatCount, Is.EqualTo(3));
                    Assert.That(burst.SpanDuration, Is.GreaterThan(burst.MaxEventDuration));
                    Assert.That(burst.MaxEventDuration.TotalMilliseconds, Is.GreaterThanOrEqualTo(3.5));
                    Assert.That(burst.Duration, Is.EqualTo(burst.MaxEventDuration));
                    Assert.That(burst.TotalProcessingDuration, Is.GreaterThanOrEqualTo(burst.MaxEventDuration));
                    Assert.That(burst.AverageEventDuration, Is.LessThan(burst.MaxEventDuration));
                    Assert.That(burst.Hops.Max(h => h.Duration.TotalMilliseconds), Is.GreaterThanOrEqualTo(3.0));
                    Assert.That(entries[1].RepeatCount, Is.EqualTo(1));
                });

                // Verify ExportTraceForAi / ExportSingleEventForAi include peak/avg/total/span metadata cleanly.
                var traceMd = EventTraceExporter.ExportTraceForAi(entries);
                var singleMd = EventTraceExporter.ExportSingleEventForAi(burst);
                Assert.Multiple(() =>
                {
                    Assert.That(traceMd, Does.Contain("peak; avg="));
                    Assert.That(singleMd, Does.Contain("Peak event duration:"));
                    Assert.That(singleMd, Does.Contain("Burst wall-clock span:"));
                    Assert.That(singleMd, Does.Contain("## Route Waterfall (Slowest Sample)"));
                });
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void EventPayloadFormatter_FourTierPipeline_BuiltIn_DebuggerDisplay_ToString_AndScalarProperties()
    {
        var border = new Border { Width = 120, Height = 80 };

        // Tier 1: Built-in fast paths.
        var sizeArgs = new SizeChangedEventArgs(Control.SizeChangedEvent, border, new Size(480, 320), new Size(520, 360));
        Assert.That(EventPayloadFormatter.Extract(sizeArgs, border).Summary, Is.EqualTo("480×320 → 520×360"));

        var rangeArgs = new RangeBaseValueChangedEventArgs(10.0, 25.5, RangeBase.ValueChangedEvent);
        Assert.That(EventPayloadFormatter.Extract(rangeArgs, border).Summary, Is.EqualTo("10 → 25.5"));

        var plainArgs = new RoutedEventArgs(TestDirectEvent);
        Assert.That(EventPayloadFormatter.Extract(plainArgs, border).Summary, Is.Null);

        // Tier 2: [DebuggerDisplay] safe subset (private member, ,nq, ,x, and \{ \} escapes).
        var displayArgs = new SampleDebuggerDisplayEventArgs("Tab A", 0x2A);
        Assert.That(EventPayloadFormatter.Extract(displayArgs, border).Summary, Is.EqualTo("Tab A (#0x2a) {ok}"));

        // Tier 2 unsupported expression gracefully falls back to Tier 3 (override ToString).
        var complexDisplayArgs = new ComplexDebuggerDisplayFallbackEventArgs(5);
        Assert.That(EventPayloadFormatter.Extract(complexDisplayArgs, border).Summary, Is.EqualTo("CustomToString(5)"));

        // Tier 3: Explicit override ToString().
        var toStringArgs = new SampleToStringEventArgs("Ready");
        Assert.That(EventPayloadFormatter.Extract(toStringArgs, border).Summary, Is.EqualTo("State: Ready"));

        // Tier 4: Safe declared scalar properties; non-scalar reference getter must NEVER be invoked.
        var scalarArgs = new SampleScalarOnlyEventArgs(1, 4, true);
        var scalarSummary = EventPayloadFormatter.Extract(scalarArgs, border).Summary;
        Assert.Multiple(() =>
        {
            Assert.That(scalarSummary, Is.EqualTo("OldIndex=1, NewIndex=4, IsPinned=True"));
            Assert.That(scalarArgs.WasHeavyRefAccessed, Is.False);
        });
    }

    [DebuggerDisplay("{_label,nq} (#{Id,x}) \\{ok\\}")]
    private sealed class SampleDebuggerDisplayEventArgs(string label, int id) : RoutedEventArgs
    {
        private readonly string _label = label;

        public int Id { get; } = id;
    }

    [DebuggerDisplay("{Id > 0 ? 1 : 0}")]
    private sealed class ComplexDebuggerDisplayFallbackEventArgs(int id) : RoutedEventArgs
    {
        public int Id { get; } = id;

        public override string ToString() => $"CustomToString({Id})";
    }

    private sealed class SampleToStringEventArgs(string state) : RoutedEventArgs
    {
        public override string ToString() => $"State: {state}";
    }

    private sealed class SampleScalarOnlyEventArgs(int oldIndex, int newIndex, bool isPinned) : RoutedEventArgs
    {
        public int OldIndex { get; } = oldIndex;

        public int NewIndex { get; } = newIndex;

        public bool IsPinned { get; } = isPinned;

        public bool WasHeavyRefAccessed;

        public object? HeavyRef
        {
            get
            {
                WasHeavyRefAccessed = true;
                throw new InvalidOperationException("Non-scalar reference property must not be accessed.");
            }
        }
    }

    [Test]
    public void EventPayloadFormatter_GuardsReentrancyAndTripsCircuitBreaker()
    {
        ReentrantEventArgs.ExtractDepthSeen = 0;
        var reentrant = EventPayloadFormatter.Extract(new ReentrantEventArgs(), null);
        Assert.That(reentrant.Summary, Is.EqualTo("ReentrantSummary"));
        Assert.That(ReentrantEventArgs.ExtractDepthSeen, Is.EqualTo(1));

        ThrowingEventArgs.CallCount = 0;
        var first = EventPayloadFormatter.Extract(new ThrowingEventArgs(), null);
        var second = EventPayloadFormatter.Extract(new ThrowingEventArgs(), null);
        Assert.That(first.Summary, Is.Null);
        Assert.That(second.Summary, Is.Null);
        Assert.That(ThrowingEventArgs.CallCount, Is.EqualTo(1));
    }

    [Test]
    public void EventPayloadFormatter_OverloadedIndexerDebuggerDisplay_AndSurrogatePairTruncation()
    {
        var indexerResult = EventPayloadFormatter.Extract(new OverloadedIndexerEventArgs(), null);
        Assert.That(indexerResult.Summary, Is.Not.EqualTo("broken"));

        var prefix = new string('a', 58);
        var longText = prefix + "😀tail";
        var truncated = EventPayloadFormatter.Extract(new LongSurrogateTextEventArgs(longText), null);
        Assert.That(truncated.Summary, Is.Not.Null);
        var summary = truncated.Summary ?? string.Empty;
        Assert.Multiple(() =>
        {
            Assert.That(summary.EndsWith('…'), Is.True);
            Assert.That(char.IsHighSurrogate(summary[^2]), Is.False);
            Assert.That(summary, Is.EqualTo(prefix + "…"));
        });
    }

    [Test]
    public void EventTraceExporter_UsesMinimumStartStopwatchTicksAsOrigin()
    {
        var start = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(100));
        var later = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(125));
        var now = DateTimeOffset.UtcNow;

        var newerEntry = new RecordedEventEntry(
            sequenceId: 2,
            startTimestamp: now.AddMilliseconds(25),
            endTimestamp: now.AddMilliseconds(26),
            startStopwatchTicks: later,
            endStopwatchTicks: later + 10,
            routedEvent: TestDirectEvent,
            category: EventCategory.Other,
            source: null,
            handledBy: null,
            finalRoute: RoutingStrategies.Direct,
            observedRoutes: RoutingStrategies.Direct,
            isHandled: false,
            payload: default,
            hops: []);
        var olderEntry = new RecordedEventEntry(
            sequenceId: 1,
            startTimestamp: now,
            endTimestamp: now.AddMilliseconds(1),
            startStopwatchTicks: start,
            endStopwatchTicks: start + 10,
            routedEvent: TestDirectEvent,
            category: EventCategory.Other,
            source: null,
            handledBy: null,
            finalRoute: RoutingStrategies.Direct,
            observedRoutes: RoutingStrategies.Direct,
            isHandled: false,
            payload: default,
            hops: []);

        var trace = EventTraceExporter.ExportTraceForAi([newerEntry, olderEntry]);
        Assert.Multiple(() =>
        {
            Assert.That(trace, Does.Contain("+25.0 ms"));
            Assert.That(trace, Does.Contain("+0.0 ms"));
            Assert.That(trace, Does.Not.Contain("+-"));
        });
    }

    [DebuggerDisplay("{Item}")]
    private sealed class OverloadedIndexerEventArgs : RoutedEventArgs
    {
        public string this[int index] => index.ToString();

        public string this[string key] => key;

        public string Label { get; } = "ok";
    }

    [DebuggerDisplay("{Text,nq}")]
    private sealed class LongSurrogateTextEventArgs(string text) : RoutedEventArgs
    {
        public string Text { get; } = text;
    }

    private sealed class ReentrantEventArgs : RoutedEventArgs
    {
        public static int ExtractDepthSeen;

        public override string ToString()
        {
            var inner = EventPayloadFormatter.Extract(new ReentrantEventArgs(), null);
            if (inner.Summary is null)
            {
                ExtractDepthSeen++;
            }

            return "ReentrantSummary";
        }
    }

    private sealed class ThrowingEventArgs : RoutedEventArgs
    {
        public static int CallCount;

        public override string ToString()
        {
            CallCount++;
            throw new InvalidOperationException("Boom");
        }
    }

    private sealed class UnseenHostControl : Border;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (TrackedElementRef Ref, WeakReference Weak) CreateEphemeralTrackedRef()
    {
        var border = new Border { Name = "EphemeralCard" };
        border.Classes.Add("card");
        return (TrackedElementRef.GetOrCreate(border), new WeakReference(border));
    }
}
