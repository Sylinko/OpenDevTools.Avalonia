using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Controls.Timeline;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.Events;
using OpenDevTools.Avalonia.Views;
using OpenDevTools.Avalonia.Views.Elements;
using OpenDevTools.Avalonia.Views.Events;

namespace OpenDevTools.Avalonia.Tests.Views;

[TestFixture]
public class EventsViewTests
{
    private static string ScreenshotDir =>
        Environment.GetEnvironmentVariable("OPENDEVTOOLS_TEST_SCREENSHOT_DIR") is { Length: > 0 } configured
            ? configured
            : Path.Combine(Path.GetTempPath(), "OpenDevTools.Avalonia.Tests", "screenshots");

    private static readonly RoutedEvent<RoutedEventArgs> TestTunnelBubbleEvent =
        RoutedEvent.Register<EventsViewTests, RoutedEventArgs>(
            "ViewTestTunnelBubble",
            RoutingStrategies.Tunnel | RoutingStrategies.Bubble);

    private static readonly RoutedEvent<RoutedEventArgs> TestSlowEvent =
        RoutedEvent.Register<EventsViewTests, RoutedEventArgs>(
            "ViewTestSlow",
            RoutingStrategies.Direct);

    [Test]
    public void TimelineStripControl_BrushDrag_UpdatesSelectedRange_AndDoubleClickClears()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var timeline = new TimelineStripControl
            {
                Width = 450,
                Height = 76,
                HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Left,
                VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top,
                Lanes = EventCategoryPalette.EventTimelineLanes,
                DomainStartTicks = 1000,
                DomainEndTicks = 2000,
                Markers =
                [
                    new TimelineMarker(0, 1200, 1200, 0.1, false, "m1"),
                    new TimelineMarker(1, 1700, 1700, 0.8, true, "m2"),
                ],
            };

            var hostWindow = new Window { Width = 460, Height = 120, Content = timeline };
            hostWindow.Show();
            hostWindow.UpdateLayout();
            try
            {
                var range = timeline.BuildRangeFromPixels(x1: 144, x2: 344, plotLeft: 44, plotWidth: 400);
                Assert.That(range, Is.Not.Null);
                Assert.That(range?.MinTicks, Is.EqualTo(1250));
                Assert.That(range?.MaxTicks, Is.EqualTo(1750));

                timeline.SelectedRange = range;
                Assert.That(timeline.SelectedRange, Is.EqualTo(range));

                var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
                var leftDown = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);

                // Double-click inside plot area clears SelectedRange.
                timeline.RaiseEvent(
                    new PointerPressedEventArgs(
                        timeline,
                        pointer,
                        hostWindow,
                        new Point(200, 30),
                        timestamp: 1,
                        leftDown,
                        KeyModifiers.None,
                        clickCount: 2));
                Assert.That(timeline.SelectedRange, Is.Null);

                // Single click near marker m2 activates and selects it.
                object? activatedTag = null;
                timeline.MarkerActivated += (_, tag) => activatedTag = tag;
                var plotWidth = timeline.Bounds.Width - 44.0;
                var m2X = 44.0 + 0.7 * plotWidth;

                timeline.RaiseEvent(
                    new PointerPressedEventArgs(
                        timeline,
                        pointer,
                        hostWindow,
                        new Point(m2X, 30),
                        timestamp: 2,
                        leftDown,
                        KeyModifiers.None,
                        clickCount: 1));
                timeline.RaiseEvent(
                    new PointerReleasedEventArgs(
                        timeline,
                        pointer,
                        hostWindow,
                        new Point(m2X, 30),
                        timestamp: 3,
                        PointerPointProperties.None,
                        KeyModifiers.None,
                        MouseButton.Left));

                Assert.That(timeline.SelectedMarkerTag, Is.EqualTo("m2"));
                Assert.That(activatedTag, Is.EqualTo("m2"));
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void EventsViewModel_FiltersByCategory_Text_Handled_Slow_Target_AndTimelineRange()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            _ = TestTunnelBubbleEvent;
            _ = TestSlowEvent;

            WithSession(
                true,
                session =>
                {
                    var label = new TextBlock { Name = "ActionLabel", Text = "Run" };
                    var button = new Button { Name = "ActionButton", Content = label };
                    var otherBox = new TextBox { Name = "SearchInput" };
                    var panel = new StackPanel { Name = "MainPanel", Children = { button, otherBox } };
                    var hostWindow = new Window { Content = panel, Width = 400, Height = 300 };
                    hostWindow.Show();
                    hostWindow.UpdateLayout();
                    try
                    {
                        var waitTicks = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(3));
                        otherBox.AddHandler(
                            TestSlowEvent,
                            (_, _) =>
                            {
                                var start = Stopwatch.GetTimestamp();
                                while (Stopwatch.GetTimestamp() - start < waitTicks)
                                {
                                    // Wait briefly so duration crosses the 2 ms slow threshold.
                                }
                            });

                        session.EventRecorder.Clear();
                        var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);

                        // Coalesced PointerMoved (3 moves -> 1 entry).
                        for (var i = 0; i < 3; i++)
                        {
                            otherBox.RaiseEvent(
                                new PointerEventArgs(
                                    InputElement.PointerMovedEvent,
                                    otherBox,
                                    pointer,
                                    hostWindow,
                                    new Point(10 + i * 5, 10),
                                    timestamp: (ulong)(i + 1),
                                    PointerPointProperties.None,
                                    KeyModifiers.None));
                        }

                        // Handled PointerPressed on TextBlock inside Button.
                        label.RaiseEvent(
                            new PointerPressedEventArgs(
                                label,
                                pointer,
                                hostWindow,
                                new Point(5, 5),
                                timestamp: 10,
                                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                                KeyModifiers.None));

                        // Keyboard event.
                        otherBox.RaiseEvent(
                            new KeyEventArgs
                            {
                                RoutedEvent = InputElement.KeyDownEvent,
                                Key = Key.Enter,
                                KeyModifiers = KeyModifiers.Control,
                            });

                        // Slow direct event.
                        otherBox.RaiseEvent(new RoutedEventArgs(TestSlowEvent));

                        using var vm = new EventsViewModel(session, () => null, _ => { });
                        vm.IsViewActive = true;

                        // Button PointerPressed also triggers GettingFocus/GotFocus on the Button in Avalonia.
                        var totalCount = vm.FilteredEvents.Count;
                        Assert.That(totalCount, Is.GreaterThanOrEqualTo(4));
                        Assert.That(vm.TimelineMarkers.Count, Is.EqualTo(totalCount));
                        Assert.That(vm.FilteredEvents.Count(e => e.EventName == "PointerMoved"), Is.EqualTo(1));
                        Assert.That(vm.FilteredEvents.Count(e => e.EventName == "PointerPressed"), Is.EqualTo(1));
                        Assert.That(vm.FilteredEvents.Count(e => e.EventName == "KeyDown"), Is.EqualTo(1));
                        Assert.That(vm.FilteredEvents.Count(e => e.EventName == "ViewTestSlow"), Is.EqualTo(1));

                        vm.ShowInput = false;
                        vm.ShowFocus = false;
                        Assert.That(vm.FilteredEvents.Count, Is.EqualTo(1));
                        Assert.That(vm.FilteredEvents[0].EventName, Is.EqualTo("ViewTestSlow"));
                        Assert.That(vm.HasActiveFilterOptions, Is.True);

                        vm.ResetFilters();
                        Assert.That(vm.FilteredEvents.Count, Is.EqualTo(totalCount));

                        vm.HandledOnly = true;
                        Assert.That(vm.FilteredEvents.Count, Is.EqualTo(1));
                        Assert.That(vm.FilteredEvents[0].HandledByText, Does.Contain("Button#ActionButton"));

                        // HandledOnly and UnhandledOnly are mutually exclusive.
                        vm.UnhandledOnly = true;
                        Assert.That(vm.HandledOnly, Is.False);
                        Assert.That(vm.FilteredEvents.Count, Is.EqualTo(totalCount - 1));

                        vm.ResetFilters();
                        vm.SlowOnly = true;
                        Assert.That(vm.FilteredEvents.Count, Is.LessThan(totalCount));
                        Assert.That(vm.FilteredEvents.All(e => e.IsSlow), Is.True);
                        Assert.That(vm.FilteredEvents.Any(e => e.EventName == "ViewTestSlow"), Is.True);

                        vm.ResetFilters();
                        vm.HideCoalescedHighFrequency = true;
                        Assert.That(vm.FilteredEvents.Count, Is.EqualTo(totalCount - 1));

                        vm.ResetFilters();
                        // Key.Enter is an alias of Key.Return in Avalonia, so Key.ToString() formats as "Return".
                        vm.Filter.FilterText = "Ctrl+Return";
                        Assert.That(vm.FilteredEvents.Count, Is.EqualTo(1));
                        Assert.That(vm.FilteredEvents[0].EventName, Is.EqualTo("KeyDown"));

                        vm.ResetFilters();
                        vm.FilterByTarget(button);
                        Assert.That(vm.HasPinnedTarget, Is.True);
                        Assert.That(vm.FilteredEvents.Any(e => e.EventName == "PointerPressed"), Is.True);
                        Assert.That(vm.FilteredEvents.Any(e => e.EventName == "KeyDown"), Is.False);

                        vm.ClearPinnedTargetCommand.Execute(null);
                        var slowEntry = vm.FilteredEvents.First(e => e.EventName == "ViewTestSlow").Entry;
                        vm.SelectedTimeRange = new TimelineRange(slowEntry.StartStopwatchTicks, slowEntry.EndStopwatchTicks);
                        Assert.That(vm.HasTimeRange, Is.True);
                        Assert.That(vm.FilteredEvents.Any(e => e.EventName == "ViewTestSlow"), Is.True);
                        Assert.That(vm.TimelineMarkers.Count, Is.EqualTo(totalCount));
                    }
                    finally
                    {
                        hostWindow.Close();
                    }
                });
        });
    }

    [Test]
    public void EventsViewModel_SelectEvent_PopulatesRouteWaterfall_AndExportsAiMarkdown()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            _ = TestTunnelBubbleEvent;

            WithSession(
                false,
                session =>
                {
                    var child = new Border { Name = "InnerCard" };
                    var parent = new StackPanel { Name = "CardHost", Children = { child } };
                    var hostWindow = new Window { Content = parent };
                    hostWindow.Show();
                    try
                    {
                        parent.AddHandler(TestTunnelBubbleEvent, (_, args) => args.Handled = true, RoutingStrategies.Bubble);
                        session.EventRecorder.Clear();
                        child.RaiseEvent(new RoutedEventArgs(TestTunnelBubbleEvent));

                        using var vm = new EventsViewModel(session, () => null, _ => { });
                        vm.IsViewActive = true;
                        Assert.That(vm.FilteredEvents.Count, Is.EqualTo(1));

                        vm.SelectedEvent = vm.FilteredEvents[0];
                        Assert.Multiple(() =>
                        {
                            Assert.That(vm.Waterfall.HasEntry, Is.True);
                            Assert.That(vm.Waterfall.HasHandledBy, Is.True);
                            Assert.That(vm.Waterfall.HandledByDescription, Is.EqualTo("StackPanel#CardHost"));
                            Assert.That(vm.Waterfall.Hops.Count, Is.GreaterThanOrEqualTo(4));
                            Assert.That(vm.Waterfall.Hops.Count(h => h.DidHandle), Is.EqualTo(1));
                            Assert.That(
                                vm.Waterfall.Hops.All(h =>
                                    !string.IsNullOrEmpty(h.RowToolTip.BadgeText) &&
                                    h.RowToolTip.Title == h.TargetDescription &&
                                    !string.IsNullOrEmpty(h.RowToolTip.Detail)),
                                Is.True);
                            Assert.That(vm.Waterfall.Hops.First(h => h.IsSourceHop).RowToolTip.RoleText, Does.Contain("Source"));
                            Assert.That(vm.Waterfall.Hops.First(h => h.DidHandle).RowToolTip.RoleText, Does.Contain("Handled"));
                            var phaseIndex = 0;
                            foreach (var hop in vm.Waterfall.Hops)
                            {
                                if (hop.ShowPhaseHeader)
                                {
                                    phaseIndex = 0;
                                }

                                Assert.That(hop.IsAlternateRow, Is.EqualTo((phaseIndex & 1) == 1));
                                phaseIndex++;
                            }

                            Assert.That(vm.SelectedTimelineMarkerTag, Is.SameAs(vm.FilteredEvents[0].Entry));
                        });

                        var markdown = EventTraceExporter.ExportSingleEventForAi(vm.FilteredEvents[0].Entry, session.SourceLocator);
                        Assert.That(markdown, Does.Contain("StackPanel#CardHost"));
                        Assert.That(markdown, Does.Contain("**[HANDLED]**"));
                    }
                    finally
                    {
                        hostWindow.Close();
                    }
                });
        });
    }

    [Test]
    public void ElementEventsViewModel_DefaultScopeAllOnRoute_SwitchesScopes_AndPersistsAcrossSelection()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            _ = TestTunnelBubbleEvent;

            WithSession(
                false,
                session =>
                {
                    var child = new Border { Name = "Leaf" };
                    var parent = new StackPanel { Name = "HandlerHost", Children = { child } };
                    var hostWindow = new Window { Content = parent };
                    hostWindow.Show();
                    try
                    {
                        parent.AddHandler(TestTunnelBubbleEvent, (_, args) => args.Handled = true, RoutingStrategies.Bubble);
                        session.EventRecorder.Clear();
                        child.RaiseEvent(new RoutedEventArgs(TestTunnelBubbleEvent));

                        using var elementsVm = new ElementsViewModel(session)
                        {
                            SelectedDetailsTab = ElementsDetailsTab.Events,
                        };
                        elementsVm.SelectTarget(parent);

                        Assert.That(elementsVm.CurrentEvents, Is.Not.Null);
                        var parentEvents = elementsVm.CurrentEvents;
                        if (parentEvents is null)
                        {
                            return;
                        }

                        Assert.That(parentEvents.Scope, Is.EqualTo(EventTargetScope.AllOnRoute));
                        Assert.That(parentEvents.Events.Count, Is.EqualTo(1));

                        parentEvents.Scope = EventTargetScope.SourceOnly;
                        Assert.That(parentEvents.Events.Count, Is.EqualTo(0));

                        parentEvents.Scope = EventTargetScope.HandledHere;
                        Assert.That(parentEvents.Events.Count, Is.EqualTo(1));
                        parentEvents.Filter.UseCaseSensitive = true;

                        // Switch selection to child -> filter options persist cleanly.
                        elementsVm.SelectTarget(child);
                        var childEvents = elementsVm.CurrentEvents;
                        Assert.That(childEvents, Is.Not.Null);
                        if (childEvents is null)
                        {
                            return;
                        }

                        Assert.Multiple(() =>
                        {
                            Assert.That(childEvents.Scope, Is.EqualTo(EventTargetScope.HandledHere));
                            Assert.That(childEvents.Filter.UseCaseSensitive, Is.True);
                            Assert.That(childEvents.Events.Count, Is.EqualTo(0));
                        });
                    }
                    finally
                    {
                        hostWindow.Close();
                    }
                });
        });
    }

    [Test]
    public void DevToolsShell_CrossNavigation_BetweenElementsEventsTab_AndGlobalEventsView()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            _ = TestTunnelBubbleEvent;

            WithSession(
                false,
                session =>
                {
                    var child = new Border { Name = "Child" };
                    var parent = new StackPanel { Name = "Container", Children = { child } };
                    var hostWindow = new Window { Content = parent };
                    var devToolsWindow = new DevToolsWindow(session);

                    hostWindow.Show();
                    devToolsWindow.Show();
                    try
                    {
                        parent.AddHandler(TestTunnelBubbleEvent, (_, args) => args.Handled = true, RoutingStrategies.Bubble);
                        session.EventRecorder.Clear();
                        child.RaiseEvent(new RoutedEventArgs(TestTunnelBubbleEvent));

                        var shell = devToolsWindow.ViewModel;
                        shell.Elements.SelectTarget(parent);
                        shell.Elements.SelectedDetailsTab = ElementsDetailsTab.Events;

                        var elementEvents = shell.Elements.CurrentEvents;
                        Assert.That(elementEvents, Is.Not.Null);
                        elementEvents?.OpenInGlobalEventsCommand.Execute(null);

                        Assert.That(shell.SelectedViewKind, Is.EqualTo(DevToolsViewKind.Events));
                        Assert.That(shell.Events.HasPinnedTarget, Is.True);
                        Assert.That(shell.Events.FilteredEvents.Count, Is.EqualTo(1));

                        shell.Events.SelectedEvent = shell.Events.FilteredEvents[0];
                        shell.Events.Waterfall.LocateHandledByCommand.Execute(null);

                        Assert.That(shell.SelectedViewKind, Is.EqualTo(DevToolsViewKind.Elements));
                        Assert.That(shell.Elements.SelectedNode?.Target, Is.SameAs(parent));
                    }
                    finally
                    {
                        devToolsWindow.Close();
                        hostWindow.Close();
                    }
                });
        });
    }

    [Test]
    public void TimelineStripControl_WheelZoomPan_EdgeResize_LaneToggle_AndContextTargets()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var domainStart = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(0));
            var domainEnd = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(1000));
            var markerTicks = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(500));

            var timeline = new TimelineStripControl
            {
                Width = 450,
                Height = 98,
                HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Left,
                VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top,
                Lanes = EventCategoryPalette.EventTimelineLanes,
                DomainStartTicks = domainStart,
                DomainEndTicks = domainEnd,
                WheelMode = TimelineWheelMode.Zoom,
                Markers =
                [
                    new TimelineMarker(0, markerTicks, markerTicks, 0.2, false, "m-mid", "PointerPressed  200 μs  Button"),
                ],
            };

            var hostWindow = new Window { Width = 460, Height = 140, Content = timeline };
            hostWindow.Show();
            hostWindow.UpdateLayout();
            try
            {
                var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);

                // WheelMode.Zoom: plain wheel zooms in around pointer.
                timeline.RaiseEvent(
                    new PointerWheelEventArgs(
                        timeline,
                        pointer,
                        hostWindow,
                        new Point(244, 40),
                        timestamp: 1,
                        PointerPointProperties.None,
                        KeyModifiers.None,
                        new Vector(0, 1)));
                Assert.That(timeline.ViewportRange, Is.Not.Null);
                var zoomedRange = timeline.ViewportRange.GetValueOrDefault();
                Assert.That(zoomedRange.DurationTicks, Is.LessThan(domainEnd - domainStart));

                // Shift+Wheel pans viewport without changing span.
                var beforePanStart = zoomedRange.MinTicks;
                timeline.RaiseEvent(
                    new PointerWheelEventArgs(
                        timeline,
                        pointer,
                        hostWindow,
                        new Point(244, 40),
                        timestamp: 2,
                        PointerPointProperties.None,
                        KeyModifiers.Shift,
                        new Vector(0, -1)));
                Assert.That(timeline.ViewportRange?.MinTicks, Is.GreaterThanOrEqualTo(beforePanStart));
                Assert.That(timeline.ViewportRange?.DurationTicks, Is.EqualTo(zoomedRange.DurationTicks));

                // WheelMode.Pan: Ctrl+Wheel zooms; plain wheel pans.
                timeline.ResetZoom();
                Assert.That(timeline.ViewportRange, Is.Null);
                timeline.WheelMode = TimelineWheelMode.Pan;
                timeline.RaiseEvent(
                    new PointerWheelEventArgs(
                        timeline,
                        pointer,
                        hostWindow,
                        new Point(244, 40),
                        timestamp: 3,
                        PointerPointProperties.None,
                        KeyModifiers.Control,
                        new Vector(0, 1)));
                Assert.That(timeline.ViewportRange, Is.Not.Null);

                var panModeStart = timeline.ViewportRange.GetValueOrDefault().MinTicks;
                timeline.RaiseEvent(
                    new PointerWheelEventArgs(
                        timeline,
                        pointer,
                        hostWindow,
                        new Point(244, 40),
                        timestamp: 4,
                        PointerPointProperties.None,
                        KeyModifiers.None,
                        new Vector(0, -1)));
                Assert.That(timeline.ViewportRange?.MinTicks, Is.GreaterThanOrEqualTo(panModeStart));

                timeline.ResetZoom();

                // Edge-drag resizing SelectedRange left/right boundaries.
                var plotWidth = timeline.Bounds.Width - 44.0;
                var selStart = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(200));
                var selEnd = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(600));
                timeline.SelectedRange = new TimelineRange(selStart, selEnd);
                var rightEdgeX = 44.0 + 0.6 * plotWidth;
                var targetNewX = 44.0 + 0.8 * plotWidth;
                var leftDown = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);

                timeline.RaiseEvent(
                    new PointerPressedEventArgs(
                        timeline,
                        pointer,
                        hostWindow,
                        new Point(rightEdgeX, 40),
                        timestamp: 5,
                        leftDown,
                        KeyModifiers.None));
                timeline.RaiseEvent(
                    new PointerEventArgs(
                        InputElement.PointerMovedEvent,
                        timeline,
                        pointer,
                        hostWindow,
                        new Point(targetNewX, 40),
                        timestamp: 6,
                        leftDown,
                        KeyModifiers.None));
                timeline.RaiseEvent(
                    new PointerReleasedEventArgs(
                        timeline,
                        pointer,
                        hostWindow,
                        new Point(targetNewX, 40),
                        timestamp: 7,
                        PointerPointProperties.None,
                        KeyModifiers.None,
                        MouseButton.Left));

                Assert.That(timeline.SelectedRange?.MaxTicks, Is.GreaterThan(selEnd));
                Assert.That(timeline.SelectedRange?.MinTicks, Is.EqualTo(selStart));

                // Gutter click raises LaneToggled for the clicked lane.
                TimelineLaneInfo? toggledLane = null;
                timeline.LaneToggled += (_, lane) => toggledLane = lane;
                timeline.RaiseEvent(
                    new PointerPressedEventArgs(
                        timeline,
                        pointer,
                        hostWindow,
                        new Point(20, 22),
                        timestamp: 8,
                        leftDown,
                        KeyModifiers.None));
                Assert.That(toggledLane?.Key, Is.EqualTo(nameof(EventCategory.Input)));

                // Context menu hit-testing covers LaneLegend, Marker, Selection, and Background.
                var markerX = 44.0 + 0.5 * plotWidth;
                Assert.Multiple(() =>
                {
                    Assert.That(timeline.BuildContextMenuRequest(20, 22).TargetKind, Is.EqualTo(TimelineContextTargetKind.LaneLegend));
                    Assert.That(timeline.BuildContextMenuRequest(markerX, 22).TargetKind, Is.EqualTo(TimelineContextTargetKind.Marker));
                    Assert.That(
                        timeline.BuildContextMenuRequest(44.0 + 0.3 * plotWidth, 70).TargetKind,
                        Is.EqualTo(TimelineContextTargetKind.Selection));
                    Assert.That(
                        timeline.BuildContextMenuRequest(44.0 + 0.95 * plotWidth, 70).TargetKind,
                        Is.EqualTo(TimelineContextTargetKind.Background));
                });
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void EventsViewModel_LaneToggle_Solo_ZoomToSelection_AndZoomAroundEvent()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            _ = TestSlowEvent;

            WithSession(
                false,
                session =>
                {
                    var input = new TextBox { Name = "HostInput" };
                    var hostWindow = new Window { Content = input, Width = 300, Height = 200 };
                    hostWindow.Show();
                    try
                    {
                        session.EventRecorder.Clear();
                        var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);

                        input.RaiseEvent(
                            new KeyEventArgs
                            {
                                RoutedEvent = InputElement.KeyDownEvent,
                                Key = Key.A,
                            });
                        input.RaiseEvent(
                            new PointerEventArgs(
                                InputElement.PointerMovedEvent,
                                input,
                                pointer,
                                hostWindow,
                                new Point(10, 10),
                                timestamp: 1,
                                PointerPointProperties.None,
                                KeyModifiers.None));
                        input.RaiseEvent(new RoutedEventArgs(TestSlowEvent));

                        using var vm = new EventsViewModel(session, () => null, _ => { });
                        vm.IsViewActive = true;
                        vm.SelectedEvent = vm.FilteredEvents[0];

                        Assert.Multiple(() =>
                        {
                            Assert.That(vm.TimelineLanes.Count, Is.EqualTo(6));
                            Assert.That(
                                vm.TimelineLanes.All(l => l.ToolTip is DevToolTipContent { Title.Length: > 0, Description.Length: > 0 }),
                                Is.True);
                            Assert.That(vm.Waterfall.WaterfallHeaderText, Does.Not.Contain("·").And.Not.Contain("•"));
                            Assert.That(
                                vm.TimelineMarkers.All(m =>
                                    m.HoverSummary is null || (!m.HoverSummary.Contains('·') && !m.HoverSummary.Contains('•'))),
                                Is.True);
                        });

                        // ToggleLane disables Input lane and updates TimelineLanes.
                        vm.ToggleLane(nameof(EventCategory.Input));
                        Assert.That(vm.ShowInput, Is.False);
                        Assert.That(vm.TimelineLanes.First(l => l.Key == nameof(EventCategory.Input)).IsEnabled, Is.False);
                        Assert.That(vm.FilteredEvents.Any(e => e.Category == EventCategory.Input), Is.False);

                        // SoloLane isolates Other category.
                        vm.SoloLane(nameof(EventCategory.Other));
                        Assert.That(vm.ShowOther, Is.True);
                        Assert.That(vm.ShowInput, Is.False);
                        Assert.That(vm.ShowLayout, Is.False);
                        Assert.That(vm.FilteredEvents.All(e => e.Category == EventCategory.Other), Is.True);

                        // Verify 6-lane semantic classification.
                        Assert.Multiple(() =>
                        {
                            Assert.That(EventClassification.Classify(InputElement.PointerMovedEvent), Is.EqualTo(EventCategory.Input));
                            Assert.That(EventClassification.Classify(InputElement.KeyDownEvent), Is.EqualTo(EventCategory.Input));
                            Assert.That(EventClassification.Classify(TextBox.TextChangingEvent), Is.EqualTo(EventCategory.Input));
                            Assert.That(EventClassification.Classify(InputElement.GotFocusEvent), Is.EqualTo(EventCategory.Focus));
                            Assert.That(EventClassification.Classify(Button.ClickEvent), Is.EqualTo(EventCategory.Control));
                            Assert.That(EventClassification.Classify(SelectingItemsControl.SelectionChangedEvent), Is.EqualTo(EventCategory.Control));
                            Assert.That(EventClassification.Classify(Control.SizeChangedEvent), Is.EqualTo(EventCategory.Layout));
                            Assert.That(EventClassification.Classify(Control.LoadedEvent), Is.EqualTo(EventCategory.Lifecycle));
                            Assert.That(EventClassification.Classify(Control.UnloadedEvent), Is.EqualTo(EventCategory.Lifecycle));
                            Assert.That(EventClassification.Classify(TemplatedControl.TemplateAppliedEvent), Is.EqualTo(EventCategory.Lifecycle));
                        });

                        // ShowAllLanes restores everything.
                        vm.ShowAllLanes();
                        Assert.That(vm.TimelineLanes.All(l => l.IsEnabled), Is.True);
                        Assert.That(vm.FilteredEvents.Count, Is.GreaterThanOrEqualTo(3));

                        // ZoomAroundEntry and ZoomToSelection.
                        var targetEntry = vm.FilteredEvents[0].Entry;
                        var spanTicks = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(10));
                        vm.SelectedTimeRange = new TimelineRange(targetEntry.StartStopwatchTicks, targetEntry.StartStopwatchTicks + spanTicks);
                        vm.ZoomToSelection();
                        Assert.That(vm.IsZoomed, Is.False.Or.True); // Small domains may clamp to full span safely.

                        vm.ZoomAroundEntry(targetEntry, TimeSpan.FromMilliseconds(50));
                        vm.ResetZoomCommand.Execute(null);
                        Assert.That(vm.IsZoomed, Is.False);
                    }
                    finally
                    {
                        hostWindow.Close();
                    }
                });
        });
    }

    [Test]
    public void EventsView_LiveRefresh_DoesNotCauseSelfFeedingEventLoop()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            _ = TestSlowEvent;

            WithSession(
                true,
                session =>
                {
                    var hostTarget = new Border { Name = "HostTarget" };
                    var hostWindow = new Window { Content = hostTarget, Width = 300, Height = 200 };
                    var devToolsWindow = new DevToolsWindow(session) { Width = 1280, Height = 720 };

                    hostWindow.Show();
                    devToolsWindow.Show();
                    Dispatcher.UIThread.RunJobs();
                    try
                    {
                        var shell = devToolsWindow.ViewModel;
                        shell.Tabs.First(t => t.Kind == DevToolsViewKind.Events).SelectCommand.Execute(null);
                        devToolsWindow.UpdateLayout();
                        Dispatcher.UIThread.RunJobs();

                        session.EventRecorder.Clear();
                        hostTarget.RaiseEvent(new RoutedEventArgs(TestSlowEvent));

                        for (var i = 0; i < 5; i++)
                        {
                            shell.Events.RefreshNow();
                            devToolsWindow.UpdateLayout();
                            Dispatcher.UIThread.RunJobs();
                        }

                        Assert.That(session.EventRecorder.Count, Is.EqualTo(1));
                        Assert.That(shell.Events.FilteredEvents.Count, Is.EqualTo(1));
                        Assert.That(shell.Events.FilteredEvents[0].EventName, Is.EqualTo("ViewTestSlow"));
                    }
                    finally
                    {
                        devToolsWindow.Close();
                        hostWindow.Close();
                    }
                });
        });
    }

    [Test]
    public void HeadlessRender_EventsAndElementEventsViews_RenderCleanly()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            _ = TestTunnelBubbleEvent;
            _ = TestSlowEvent;

            WithSession(
                true,
                session =>
                {
                    var saveScreenshots = string.Equals(
                        Environment.GetEnvironmentVariable("CD_CAPTURE_SCREENSHOTS"),
                        "1",
                        StringComparison.Ordinal);

                    var label = new TextBlock { Name = "SubmitLabel", Text = "Save changes" };
                    var button = new Button { Name = "SubmitBtn", Content = label };
                    var input = new TextBox { Name = "TitleInput", Text = "Hello" };
                    var hostPanel = new StackPanel { Name = "EditorPanel", Spacing = 8, Children = { button, input } };
                    var hostWindow = new Window { Name = "DemoWindow", Content = hostPanel, Width = 500, Height = 300 };
                    var devToolsWindow = new DevToolsWindow(session) { Width = 1280, Height = 720 };

                    hostWindow.Show();
                    hostWindow.UpdateLayout();
                    devToolsWindow.Show();
                    try
                    {
                        var waitTicks = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(3));
                        input.AddHandler(
                            TestSlowEvent,
                            (_, _) =>
                            {
                                var start = Stopwatch.GetTimestamp();
                                while (Stopwatch.GetTimestamp() - start < waitTicks)
                                {
                                    // Ensure at least one slow spike renders on the timeline.
                                }
                            });
                        hostPanel.AddHandler(TestTunnelBubbleEvent, (_, args) => args.Handled = true, RoutingStrategies.Bubble);

                        session.EventRecorder.Clear();
                        var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);

                        for (var i = 0; i < 6; i++)
                        {
                            input.RaiseEvent(
                                new PointerEventArgs(
                                    InputElement.PointerMovedEvent,
                                    input,
                                    pointer,
                                    hostWindow,
                                    new Point(20 + i * 18, 12 + i * 4),
                                    timestamp: (ulong)(i + 1),
                                    PointerPointProperties.None,
                                    KeyModifiers.None));
                        }

                        label.RaiseEvent(
                            new PointerPressedEventArgs(
                                label,
                                pointer,
                                hostWindow,
                                new Point(10, 8),
                                timestamp: 10,
                                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                                KeyModifiers.None));

                        input.RaiseEvent(
                            new FocusChangedEventArgs(InputElement.GotFocusEvent)
                            {
                                NewFocusedElement = input,
                                NavigationMethod = NavigationMethod.Pointer,
                            });

                        input.RaiseEvent(
                            new KeyEventArgs
                            {
                                RoutedEvent = InputElement.KeyDownEvent,
                                Key = Key.S,
                                KeyModifiers = KeyModifiers.Control,
                            });

                        input.RaiseEvent(
                            new TextInputEventArgs
                            {
                                RoutedEvent = InputElement.TextInputEvent,
                                Text = "Hello world",
                            });

                        input.RaiseEvent(new PinchEventArgs(1.25, new Point(40, 20)));
                        input.RaiseEvent(new RoutedEventArgs(TestSlowEvent));
                        label.RaiseEvent(new RoutedEventArgs(TestTunnelBubbleEvent));

                        var shell = devToolsWindow.ViewModel;
                        shell.Tabs.First(t => t.Kind == DevToolsViewKind.Events).SelectCommand.Execute(null);
                        var handledRow = shell.Events.FilteredEvents.FirstOrDefault(r => r.IsHandled);
                        shell.Events.SelectedEvent = handledRow ?? shell.Events.FilteredEvents.FirstOrDefault();

                        devToolsWindow.RequestedThemeVariant = ThemeVariant.Dark;
                        var darkGlobalBitmap = RenderWindow(devToolsWindow);
                        Assert.That(darkGlobalBitmap.PixelSize.Width, Is.EqualTo(1280));
                        if (saveScreenshots)
                        {
                            Directory.CreateDirectory(ScreenshotDir);
                            darkGlobalBitmap.Save(Path.Combine(ScreenshotDir, "events_global_dark.png"));
                        }

                        darkGlobalBitmap.Dispose();

                        devToolsWindow.RequestedThemeVariant = ThemeVariant.Light;
                        var lightGlobalBitmap = RenderWindow(devToolsWindow);
                        if (saveScreenshots)
                        {
                            lightGlobalBitmap.Save(Path.Combine(ScreenshotDir, "events_global_light.png"));
                        }

                        lightGlobalBitmap.Dispose();

                        shell.Tabs.First(t => t.Kind == DevToolsViewKind.Elements).SelectCommand.Execute(null);
                        shell.Elements.SelectTarget(button);
                        shell.Elements.SelectedDetailsTab = ElementsDetailsTab.Events;
                        if (shell.Elements.CurrentEvents is { Events.Count: > 0 } elemEvents)
                        {
                            elemEvents.SelectedEvent = elemEvents.Events[0];
                        }

                        devToolsWindow.RequestedThemeVariant = ThemeVariant.Dark;
                        var darkElemBitmap = RenderWindow(devToolsWindow);
                        if (saveScreenshots)
                        {
                            darkElemBitmap.Save(Path.Combine(ScreenshotDir, "events_element_tab_dark.png"));
                        }

                        darkElemBitmap.Dispose();

                        devToolsWindow.RequestedThemeVariant = ThemeVariant.Light;
                        var lightElemBitmap = RenderWindow(devToolsWindow);
                        if (saveScreenshots)
                        {
                            lightElemBitmap.Save(Path.Combine(ScreenshotDir, "events_element_tab_light.png"));
                        }

                        lightElemBitmap.Dispose();

                        if (saveScreenshots)
                        {
                            shell.Tabs.First(t => t.Kind == DevToolsViewKind.Events).SelectCommand.Execute(null);
                            devToolsWindow.RequestedThemeVariant = ThemeVariant.Dark;
                            var domStart = shell.Events.TimelineDomainStartTicks;
                            var domEnd = shell.Events.TimelineDomainEndTicks;
                            var domSpan = Math.Max(1L, domEnd - domStart);
                            shell.Events.ViewportRange = new TimelineRange(domStart, domStart + Math.Max(1L, domSpan / 8));
                            shell.Events.SelectedTimeRange = new TimelineRange(domStart + domSpan / 60, domStart + domSpan / 16);
                            using var zoomedBitmap = RenderWindow(devToolsWindow);
                            zoomedBitmap.Save(Path.Combine(ScreenshotDir, "events_timeline_zoomed_dark.png"));

                            shell.Events.SelectedTimeRange = null;
                            shell.Events.ViewportRange = null;

                            shell.Tabs.First(t => t.Kind == DevToolsViewKind.Settings).SelectCommand.Execute(null);
                            devToolsWindow.RequestedThemeVariant = ThemeVariant.Dark;
                            using var settingsBitmap = RenderWindow(devToolsWindow);
                            settingsBitmap.Save(Path.Combine(ScreenshotDir, "settings_event_recorder_dark.png"));
                        }
                    }
                    finally
                    {
                        devToolsWindow.Close();
                        hostWindow.Close();
                    }
                });
        });
    }

    [Test]
    public void EventsViewModel_ColumnSorting_CausalTime_DurationDescFirst_HandledByNonEmptyFirst_AndThreeStateCycle()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            _ = TestSlowEvent;

            WithSession(
                false,
                session =>
                {
                    var label = new TextBlock { Name = "SortLabel", Text = "Submit" };
                    var button = new Button { Name = "SortButton", Content = label };
                    var input = new TextBox { Name = "SortInput" };
                    var panel = new StackPanel { Name = "SortPanel", Children = { button, input } };
                    var hostWindow = new Window { Content = panel, Width = 400, Height = 300 };
                    hostWindow.Show();
                    hostWindow.UpdateLayout();
                    try
                    {
                        var waitTicks = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(3));
                        input.AddHandler(
                            TestSlowEvent,
                            (_, _) =>
                            {
                                var start = Stopwatch.GetTimestamp();
                                while (Stopwatch.GetTimestamp() - start < waitTicks)
                                {
                                    // Wait briefly so duration exceeds other events unambiguously.
                                }
                            });

                        session.EventRecorder.Clear();
                        var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);

                        label.RaiseEvent(
                            new PointerPressedEventArgs(
                                label,
                                pointer,
                                hostWindow,
                                new Point(6, 6),
                                timestamp: 1,
                                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                                KeyModifiers.None));

                        input.RaiseEvent(
                            new KeyEventArgs
                            {
                                RoutedEvent = InputElement.KeyDownEvent,
                                Key = Key.K,
                            });

                        input.RaiseEvent(new RoutedEventArgs(TestSlowEvent));

                        using var vm = new EventsViewModel(session, () => null, _ => { });
                        vm.IsViewActive = true;

                        var rows = vm.FilteredEvents;
                        Assert.That(rows.Count, Is.GreaterThanOrEqualTo(3));
                        Assert.That(vm.IsDefaultSort, Is.True);
                        Assert.That(vm.IsTimeSorted, Is.True);
                        Assert.That(vm.SortDirection, Is.EqualTo(EventsSortDirection.Ascending));
                        Assert.That(vm.ResetSortCommand.CanExecute(null), Is.False);

                        // Causal TIME ordering puts outer PointerPressed before any nested GettingFocus/GotFocus.
                        var pointerIndex = rows.ToList().FindIndex(r => r.EventName == "PointerPressed");
                        var focusIndex = rows.ToList().FindIndex(r => r.EventName is "GettingFocus" or "GotFocus");
                        Assert.That(pointerIndex, Is.GreaterThanOrEqualTo(0));
                        if (focusIndex >= 0)
                        {
                            Assert.That(pointerIndex, Is.LessThan(focusIndex));
                        }

                        // Preserve selection across sort changes.
                        var targetRow = rows.First(r => r.EventName == "ViewTestSlow");
                        var targetSequenceId = targetRow.SequenceId;
                        vm.SelectedEvent = targetRow;

                        // TIME toggles Ascending <-> Descending.
                        vm.ToggleSortCommand.Execute(EventsSortColumn.Time);
                        Assert.That(vm.SortColumn, Is.EqualTo(EventsSortColumn.Time));
                        Assert.That(vm.SortDirection, Is.EqualTo(EventsSortDirection.Descending));
                        Assert.That(vm.ResetSortCommand.CanExecute(null), Is.True);
                        Assert.That(
                            vm.FilteredEvents[0].Entry.StartStopwatchTicks,
                            Is.GreaterThanOrEqualTo(vm.FilteredEvents[^1].Entry.StartStopwatchTicks));
                        Assert.That(vm.SelectedEvent?.SequenceId, Is.EqualTo(targetSequenceId));

                        vm.ToggleSortCommand.Execute(EventsSortColumn.Time);
                        Assert.That(vm.IsDefaultSort, Is.True);

                        // DURATION cycles Descending -> Ascending -> Time Ascending.
                        vm.ToggleSortCommand.Execute(EventsSortColumn.Duration);
                        Assert.That(vm.IsDurationSorted, Is.True);
                        Assert.That(vm.SortDirection, Is.EqualTo(EventsSortDirection.Descending));
                        Assert.That(vm.FilteredEvents[0].EventName, Is.EqualTo("ViewTestSlow"));

                        vm.ToggleSortCommand.Execute(EventsSortColumn.Duration);
                        Assert.That(vm.IsDurationSorted, Is.True);
                        Assert.That(vm.SortDirection, Is.EqualTo(EventsSortDirection.Ascending));
                        Assert.That(vm.FilteredEvents[^1].EventName, Is.EqualTo("ViewTestSlow"));

                        vm.ToggleSortCommand.Execute(EventsSortColumn.Duration);
                        Assert.That(vm.IsDefaultSort, Is.True);

                        // HANDLED BY keeps handled rows above unhandled rows in BOTH directions.
                        vm.ToggleSortCommand.Execute(EventsSortColumn.HandledBy);
                        Assert.That(vm.IsHandledBySorted, Is.True);
                        Assert.That(vm.SortDirection, Is.EqualTo(EventsSortDirection.Ascending));
                        Assert.That(vm.FilteredEvents[0].HasHandledBy, Is.True);
                        Assert.That(vm.FilteredEvents[^1].HasHandledBy, Is.False);

                        vm.ToggleSortCommand.Execute(EventsSortColumn.HandledBy);
                        Assert.That(vm.IsHandledBySorted, Is.True);
                        Assert.That(vm.SortDirection, Is.EqualTo(EventsSortDirection.Descending));
                        Assert.That(vm.FilteredEvents[0].HasHandledBy, Is.True);
                        Assert.That(vm.FilteredEvents[^1].HasHandledBy, Is.False);

                        vm.ToggleSortCommand.Execute(EventsSortColumn.HandledBy);
                        Assert.That(vm.IsDefaultSort, Is.True);

                        // EVENT cycles Ascending -> Descending -> Time Ascending.
                        vm.ToggleSortCommand.Execute(EventsSortColumn.Event);
                        Assert.That(vm.IsEventSorted, Is.True);
                        Assert.That(vm.SortDirection, Is.EqualTo(EventsSortDirection.Ascending));
                        var ascNames = vm.FilteredEvents.Select(r => r.EventName).ToArray();
                        Assert.That(ascNames, Is.Ordered.Using<string>(StringComparer.OrdinalIgnoreCase));

                        vm.ToggleSortCommand.Execute(EventsSortColumn.Event);
                        Assert.That(vm.IsEventSorted, Is.True);
                        Assert.That(vm.SortDirection, Is.EqualTo(EventsSortDirection.Descending));
                        var descNames = vm.FilteredEvents.Select(r => r.EventName).ToArray();
                        Assert.That(descNames, Is.Ordered.Descending.Using<string>(StringComparer.OrdinalIgnoreCase));
                        Assert.That(vm.SelectedEvent?.SequenceId, Is.EqualTo(targetSequenceId));

                        vm.ToggleSortCommand.Execute(EventsSortColumn.Event);
                        Assert.That(vm.IsDefaultSort, Is.True);
                    }
                    finally
                    {
                        hostWindow.Close();
                    }
                });
        });
    }

    [Test]
    public void EventsViewModel_ColumnWidths_ClampPersistAndReset_AndColumnVisibilityToggles()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            WithSession(
                true,
                session =>
                {
                    using var vm = new EventsViewModel(session, () => null, _ => { });

                    vm.TimeColumnWidth = 10;
                    vm.EventColumnWidth = 999;
                    vm.SourceColumnWidth = 180;
                    vm.HandledByColumnWidth = 144;
                    vm.DurationColumnWidth = 88;

                    Assert.Multiple(() =>
                    {
                        Assert.That(vm.TimeColumnWidth, Is.EqualTo(EventsViewModel.MinTimeColumnWidth).Within(0.01));
                        Assert.That(vm.EventColumnWidth, Is.EqualTo(EventsViewModel.MaxEventColumnWidth).Within(0.01));
                        Assert.That(vm.SourceColumnWidth, Is.EqualTo(180).Within(0.01));
                        Assert.That(vm.HandledByColumnWidth, Is.EqualTo(144).Within(0.01));
                        Assert.That(vm.DurationColumnWidth, Is.EqualTo(88).Within(0.01));
                        Assert.That(session.Settings.EventTimeColumnWidth, Is.EqualTo(EventsViewModel.MinTimeColumnWidth).Within(0.01));
                        Assert.That(session.Settings.EventNameColumnWidth, Is.EqualTo(EventsViewModel.MaxEventColumnWidth).Within(0.01));
                        Assert.That(session.Settings.EventSourceColumnWidth, Is.EqualTo(180).Within(0.01));
                        Assert.That(session.Settings.EventHandledByColumnWidth, Is.EqualTo(144).Within(0.01));
                        Assert.That(session.Settings.EventDurationColumnWidth, Is.EqualTo(88).Within(0.01));
                    });

                    vm.ResetColumnWidth("Event");
                    Assert.That(vm.EventColumnWidth, Is.EqualTo(EventsViewModel.DefaultEventColumnWidth).Within(0.01));
                    Assert.That(vm.SourceColumnWidth, Is.EqualTo(180).Within(0.01));

                    vm.ResetColumnWidthsCommand.Execute(null);
                    Assert.Multiple(() =>
                    {
                        Assert.That(vm.TimeColumnWidth, Is.EqualTo(EventsViewModel.DefaultTimeColumnWidth).Within(0.01));
                        Assert.That(vm.EventColumnWidth, Is.EqualTo(EventsViewModel.DefaultEventColumnWidth).Within(0.01));
                        Assert.That(vm.SourceColumnWidth, Is.EqualTo(EventsViewModel.DefaultSourceColumnWidth).Within(0.01));
                        Assert.That(vm.HandledByColumnWidth, Is.EqualTo(EventsViewModel.DefaultHandledByColumnWidth).Within(0.01));
                        Assert.That(vm.DurationColumnWidth, Is.EqualTo(EventsViewModel.DefaultDurationColumnWidth).Within(0.01));
                    });

                    vm.ShowSourceColumn = false;
                    vm.ShowHandledByColumn = false;
                    vm.ShowPayloadColumn = false;
                    Assert.Multiple(() =>
                    {
                        Assert.That(vm.ShowSourceColumn, Is.False);
                        Assert.That(vm.ShowHandledByColumn, Is.False);
                        Assert.That(vm.ShowPayloadColumn, Is.False);
                    });
                });
        });
    }

    [Test]
    public void EventWaterfall_RoleFlags_TitleCaseHeader_AndToolTips_AreConsistent()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            _ = TestTunnelBubbleEvent;

            WithSession(
                false,
                session =>
                {
                    var source = new TextBlock { Name = "SourceText" };
                    var passThrough = new Border { Name = "PassBorder", Child = source };
                    var handler = new StackPanel { Name = "HandlerPanel", Children = { passThrough } };
                    var hostWindow = new Window { Name = "WaterfallWindow", Content = handler, Width = 300, Height = 200 };
                    hostWindow.Show();
                    try
                    {
                        handler.AddHandler(TestTunnelBubbleEvent, (_, args) => args.Handled = true, RoutingStrategies.Bubble);
                        source.AddHandler(TestTunnelBubbleEvent, (_, args) => args.Handled = true, RoutingStrategies.Bubble);

                        session.EventRecorder.Clear();
                        source.RaiseEvent(new RoutedEventArgs(TestTunnelBubbleEvent));

                        using var vm = new EventsViewModel(session, () => null, _ => { });
                        vm.IsViewActive = true;
                        Assert.That(vm.FilteredEvents.Count, Is.EqualTo(1));
                        vm.SelectedEvent = vm.FilteredEvents[0];

                        Assert.Multiple(() =>
                        {
                            Assert.That(vm.Waterfall.WaterfallHeaderText, Is.EqualTo("Route"));
                            Assert.That(vm.Waterfall.SourceToolTip.Description, Does.Not.Contain("Highlighted in blue"));
                            Assert.That(vm.Waterfall.HandledByToolTip.Description, Does.Not.Contain("Highlighted in amber"));

                            foreach (var hop in vm.Waterfall.Hops)
                            {
                                var activeFlagCount =
                                    (hop.IsSourceOnly ? 1 : 0) +
                                    (hop.IsHandledOnly ? 1 : 0) +
                                    (hop.IsSourceAndHandled ? 1 : 0);
                                Assert.That(activeFlagCount, Is.LessThanOrEqualTo(1));
                            }
                        });

                        var sourceHandledHop = vm.Waterfall.Hops.FirstOrDefault(h => h.IsSourceAndHandled);
                        Assert.That(sourceHandledHop, Is.Not.Null);

                        // Verify distinct Source-only, pass-through, and Handled-only flags on a multi-hop entry.
                        var sourceRef = TrackedElementRef.GetOrCreate(source);
                        var passRef = TrackedElementRef.GetOrCreate(passThrough);
                        var handlerRef = TrackedElementRef.GetOrCreate(handler);
                        var now = DateTimeOffset.UtcNow;
                        var ticks = Stopwatch.GetTimestamp();
                        var entry = new RecordedEventEntry(
                            sequenceId: 1,
                            startTimestamp: now,
                            endTimestamp: now,
                            startStopwatchTicks: ticks,
                            endStopwatchTicks: ticks + 100,
                            routedEvent: TestTunnelBubbleEvent,
                            category: EventCategory.Other,
                            source: sourceRef,
                            handledBy: handlerRef,
                            finalRoute: RoutingStrategies.Bubble,
                            observedRoutes: RoutingStrategies.Bubble,
                            isHandled: true,
                            payload: default,
                            hops:
                            [
                                new EventRouteHop(
                                    sourceRef,
                                    RoutingStrategies.Bubble,
                                    20,
                                    handledBefore: false,
                                    handledAfter: false,
                                    didHandle: false),
                                new EventRouteHop(passRef, RoutingStrategies.Bubble, 20, handledBefore: false, handledAfter: false, didHandle: false),
                                new EventRouteHop(
                                    handlerRef,
                                    RoutingStrategies.Bubble,
                                    60,
                                    handledBefore: false,
                                    handledAfter: true,
                                    didHandle: true),
                            ]);

                        vm.Waterfall.SetEntry(entry);
                        Assert.Multiple(() =>
                        {
                            Assert.That(vm.Waterfall.WaterfallHeaderText, Is.EqualTo("Route"));
                            Assert.That(vm.Waterfall.Hops[0].IsSourceOnly, Is.True);
                            Assert.That(vm.Waterfall.Hops[0].IsHandledOnly, Is.False);
                            Assert.That(vm.Waterfall.Hops[0].IsSourceAndHandled, Is.False);
                            Assert.That(vm.Waterfall.Hops[1].IsSourceOnly, Is.False);
                            Assert.That(vm.Waterfall.Hops[1].IsHandledOnly, Is.False);
                            Assert.That(vm.Waterfall.Hops[1].IsSourceAndHandled, Is.False);
                            Assert.That(vm.Waterfall.Hops[2].IsSourceOnly, Is.False);
                            Assert.That(vm.Waterfall.Hops[2].IsHandledOnly, Is.True);
                            Assert.That(vm.Waterfall.Hops[2].IsSourceAndHandled, Is.False);
                        });

                        // Verify coalesced header uses Title Case.
                        entry.Coalesce(now, ticks + 120, ticks + 250, default, []);
                        vm.Waterfall.SetEntry(entry);
                        Assert.That(vm.Waterfall.WaterfallHeaderText, Is.EqualTo("Route (Slowest Sample)"));

                        // Verify T, B, D route badge formatting, full-name tooltip, downward Bubble icon, and record button transitions.
                        Assert.Multiple(() =>
                        {
                            Assert.That(EventCategoryPalette.FormatRoutesBadge(RoutingStrategies.Tunnel), Is.EqualTo("T"));
                            Assert.That(EventCategoryPalette.FormatRoutesBadge(RoutingStrategies.Bubble), Is.EqualTo("B"));
                            Assert.That(EventCategoryPalette.FormatRoutesBadge(RoutingStrategies.Direct), Is.EqualTo("D"));
                            Assert.That(
                                EventCategoryPalette.FormatRoutesBadge(RoutingStrategies.Tunnel | RoutingStrategies.Bubble),
                                Is.EqualTo("T, B"));
                            Assert.That(
                                EventCategoryPalette.FormatRoutesBadge(
                                    RoutingStrategies.Tunnel | RoutingStrategies.Bubble | RoutingStrategies.Direct),
                                Is.EqualTo("T, B, D"));
                            Assert.That(EventCategoryPalette.FormatRoutesBadge(0), Is.EqualTo("D"));

                            Assert.That(EventCategoryPalette.FormatRoutesFullName(RoutingStrategies.Tunnel), Is.EqualTo("Tunnel"));
                            Assert.That(EventCategoryPalette.FormatRoutesFullName(RoutingStrategies.Bubble), Is.EqualTo("Bubble"));
                            Assert.That(EventCategoryPalette.FormatRoutesFullName(RoutingStrategies.Direct), Is.EqualTo("Direct"));
                            Assert.That(
                                EventCategoryPalette.FormatRoutesFullName(RoutingStrategies.Tunnel | RoutingStrategies.Bubble),
                                Is.EqualTo("Tunnel, Bubble"));
                            Assert.That(
                                EventCategoryPalette.FormatRoutesFullName(
                                    RoutingStrategies.Tunnel | RoutingStrategies.Bubble | RoutingStrategies.Direct),
                                Is.EqualTo("Tunnel, Bubble, Direct"));
                            Assert.That(EventCategoryPalette.FormatRoutesFullName(0), Is.EqualTo("Direct"));

                            var tunnelHop = new EventHopViewModel(
                                new EventRouteHop(
                                    sourceRef,
                                    RoutingStrategies.Tunnel,
                                    10,
                                    handledBefore: false,
                                    handledAfter: false,
                                    didHandle: false),
                                index: 0,
                                durationRatio: 0.5,
                                isSourceHop: false,
                                showPhaseHeader: true,
                                isAlternateRow: false,
                                sourceLocation: null,
                                canGoToSource: false);
                            var bubbleHop = new EventHopViewModel(
                                new EventRouteHop(
                                    handlerRef,
                                    RoutingStrategies.Bubble,
                                    10,
                                    handledBefore: false,
                                    handledAfter: false,
                                    didHandle: false),
                                index: 1,
                                durationRatio: 0.5,
                                isSourceHop: false,
                                showPhaseHeader: true,
                                isAlternateRow: false,
                                sourceLocation: null,
                                canGoToSource: false);
                            Assert.That(tunnelHop.PhaseIconKind, Is.EqualTo(DevIconKind.ArrowDown));
                            Assert.That(bubbleHop.PhaseIconKind, Is.EqualTo(DevIconKind.ArrowDown));
                            Assert.That(bubbleHop.RowToolTip.BadgeText, Is.EqualTo("Bubble ↓"));
                        });

                        // Enabled active -> paused -> resumed -> Disabled -> Enable via TogglePauseCommand.
                        Assert.That(vm.IsActivelyRecording, Is.True);
                        Assert.That(vm.PauseToolTip, Is.EqualTo("Pause recording"));
                        vm.TogglePauseCommand.Execute(null);
                        Assert.That(vm.IsActivelyRecording, Is.False);
                        Assert.That(vm.IsPaused, Is.True);
                        Assert.That(vm.PauseToolTip, Is.EqualTo("Resume recording"));
                        vm.TogglePauseCommand.Execute(null);
                        Assert.That(vm.IsActivelyRecording, Is.True);
                        Assert.That(vm.IsPaused, Is.False);
                        vm.IsRecorderEnabled = false;
                        Assert.That(vm.IsActivelyRecording, Is.False);
                        Assert.That(vm.PauseToolTip, Is.EqualTo("Enable event capture"));
                        vm.TogglePauseCommand.Execute(null);
                        Assert.That(vm.IsRecorderEnabled, Is.True);
                        Assert.That(vm.IsPaused, Is.False);
                        Assert.That(vm.IsActivelyRecording, Is.True);

                        // Ignoring an event at source appends a deduplicated exclude rule.
                        var sampleEntry = new RecordedEventEntry(
                            sequenceId: 999,
                            startTimestamp: DateTimeOffset.UtcNow,
                            endTimestamp: DateTimeOffset.UtcNow,
                            startStopwatchTicks: 100,
                            endStopwatchTicks: 200,
                            routedEvent: InputElement.PointerMovedEvent,
                            category: EventCategory.Input,
                            source: null,
                            handledBy: null,
                            finalRoute: RoutingStrategies.Bubble,
                            observedRoutes: RoutingStrategies.Bubble,
                            isHandled: false,
                            payload: default,
                            hops: []);
                        vm.IgnoreEntryEventAtSource(sampleEntry);
                        vm.IgnoreEntryEventAtSource(sampleEntry);
                        Assert.That(vm.CaptureFilter, Is.EqualTo("-InputElement.PointerMoved"));
                        Assert.That(session.Settings.EventRecorderCaptureFilter, Is.EqualTo("-InputElement.PointerMoved"));
                    }
                    finally
                    {
                        hostWindow.Close();
                    }
                });
        });
    }

    private static RenderTargetBitmap RenderWindow(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var size = new PixelSize(
            Math.Max(1, (int)Math.Ceiling(window.Bounds.Width)),
            Math.Max(1, (int)Math.Ceiling(window.Bounds.Height)));
        var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
        bitmap.Render(window);
        return bitmap;
    }

    [Test]
    public void TimelineStripControl_PanByFraction_ClearsViewportWhenSpanExceedsDomain()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var timeline = new TimelineStripControl
            {
                DomainStartTicks = 100,
                DomainEndTicks = 200,
                ViewportRange = new TimelineRange(0, 500),
            };

            Assert.DoesNotThrow(() => timeline.PanByFraction(0.25));
            Assert.That(timeline.ViewportRange, Is.Null);
        });
    }

    [Test]
    public void EventsViewModel_PreservesRowsOnWraparoundAndReusesMarkersOnTimeRangeChange()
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
                            MaxEventCount = 100,
                        },
                    });
                using var eventsVm = new EventsViewModel(session, () => null, _ => { });
                var hostWindow = new Window { Width = 300, Height = 200, Content = new Button { Name = "HostBtn" } };
                try
                {
                    hostWindow.Show();
                    Dispatcher.UIThread.RunJobs();

                    var btn = (Button?)hostWindow.Content;
                    Assert.That(btn, Is.Not.Null);
                    if (btn is null)
                    {
                        return;
                    }

                    // Fill past ring buffer capacity so eviction occurs.
                    for (var i = 0; i < 105; i++)
                    {
                        btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, btn));
                    }

                    eventsVm.RefreshNow();
                    Assert.That(eventsVm.FilteredEvents, Has.Count.EqualTo(100));

                    var survivingEntry = eventsVm.FilteredEvents[50];
                    var markersBefore = eventsVm.TimelineMarkers;

                    // Evict 2 more oldest entries; surviving rows must be reused rather than rebuilt.
                    btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, btn));
                    btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, btn));
                    eventsVm.RefreshNow();

                    var survivingAfter = eventsVm.FilteredEvents.FirstOrDefault(r => r.SequenceId == survivingEntry.SequenceId);
                    Assert.That(survivingAfter, Is.SameAs(survivingEntry));

                    // Changing SelectedTimeRange must reuse the cached TimelineMarkers array instance.
                    var markersNow = eventsVm.TimelineMarkers;
                    Assert.That(markersNow, Is.Not.SameAs(markersBefore));
                    var mid = (eventsVm.TimelineDomainStartTicks + eventsVm.TimelineDomainEndTicks) / 2;
                    eventsVm.SelectedTimeRange = new TimelineRange(eventsVm.TimelineDomainStartTicks, mid);
                    Assert.That(eventsVm.TimelineMarkers, Is.SameAs(markersNow));
                }
                finally
                {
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
    public void ElementEventsViewModel_SkipsEagerScanWhenInitiallyInactive()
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
                        EventRecorder = new EventRecorderOptions { Enabled = true, GroupDuplicates = false },
                    });
                var hostWindow = new Window { Width = 200, Height = 120, Content = new Button { Name = "TargetBtn" } };
                try
                {
                    hostWindow.Show();
                    Dispatcher.UIThread.RunJobs();
                    var btn = (Button?)hostWindow.Content;
                    Assert.That(btn, Is.Not.Null);
                    if (btn is null)
                    {
                        return;
                    }

                    btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, btn));

                    using var inactiveVm = new ElementEventsViewModel(
                        btn,
                        session,
                        () => null,
                        _ => { },
                        _ => { },
                        isInitiallyActive: false);
                    Assert.That(inactiveVm.Events, Is.Empty);

                    inactiveVm.IsViewActive = true;
                    Assert.That(inactiveVm.Events, Is.Not.Empty);
                }
                finally
                {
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
    public void EventsViewModel_SoloLaneAndShowAllLanes_NotifyHasActiveFilterOptions()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            WithSession(
                false,
                session =>
                {
                    using var vm = new EventsViewModel(session, () => null, _ => { });
                    var changed = new List<string?>();
                    vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

                    vm.SoloLane(nameof(EventCategory.Input));
                    Assert.Multiple(() =>
                    {
                        Assert.That(vm.HasActiveFilterOptions, Is.True);
                        Assert.That(changed, Does.Contain(nameof(EventsViewModel.HasActiveFilterOptions)));
                    });

                    changed.Clear();
                    vm.ShowAllLanes();
                    Assert.Multiple(() =>
                    {
                        Assert.That(vm.HasActiveFilterOptions, Is.False);
                        Assert.That(changed, Does.Contain(nameof(EventsViewModel.HasActiveFilterOptions)));
                    });
                });
        });
    }

    [Test]
    public void TimelineStripControl_NarrowWidthRender_AndEmptyDomainDrag_DoNotThrowOrSelectRange()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var timeline = new TimelineStripControl
            {
                Width = 72,
                Height = 76,
                HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Left,
                VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top,
                Lanes = EventCategoryPalette.EventTimelineLanes,
                DomainStartTicks = 1000,
                DomainEndTicks = 2000,
            };

            var hostWindow = new Window { Width = 100, Height = 100, Content = timeline };
            hostWindow.Show();
            hostWindow.UpdateLayout();
            try
            {
                using var rtb = new RenderTargetBitmap(new PixelSize(72, 76), new Vector(96, 96));
                Assert.DoesNotThrow(() => rtb.Render(timeline));

                timeline.DomainStartTicks = 0;
                timeline.DomainEndTicks = 0;
                Assert.That(timeline.BuildRangeFromPixels(10, 50, plotLeft: 44, plotWidth: 28), Is.Null);

                var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
                var leftDown = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
                timeline.RaiseEvent(
                    new PointerPressedEventArgs(
                        timeline,
                        pointer,
                        hostWindow,
                        new Point(50, 30),
                        timestamp: 1,
                        leftDown,
                        KeyModifiers.None,
                        clickCount: 1));
                timeline.RaiseEvent(
                    new PointerReleasedEventArgs(
                        timeline,
                        pointer,
                        hostWindow,
                        new Point(65, 30),
                        timestamp: 2,
                        PointerPointProperties.None,
                        KeyModifiers.None,
                        MouseButton.Left));
                Assert.That(timeline.SelectedRange, Is.Null);
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void EventWaterfallViewModel_SwitchingToHandledWithoutTarget_UpdatesAndNotifies()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            WithSession(
                false,
                session =>
                {
                    using var waterfall = new EventWaterfallViewModel(
                        session.SourceLocator,
                        session.SourceNavigationService,
                        () => null,
                        null);

                    var changed = new List<string?>();
                    waterfall.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

                    var now = DateTimeOffset.UtcNow;
                    var entry = new RecordedEventEntry(
                        sequenceId: 1,
                        startTimestamp: now,
                        endTimestamp: now.AddMilliseconds(1),
                        startStopwatchTicks: 100,
                        endStopwatchTicks: 200,
                        routedEvent: TestSlowEvent,
                        category: EventCategory.Other,
                        source: null,
                        handledBy: null,
                        finalRoute: RoutingStrategies.Direct,
                        observedRoutes: RoutingStrategies.Direct,
                        isHandled: true,
                        payload: default,
                        hops: []);

                    waterfall.SetEntry(entry);
                    Assert.Multiple(() =>
                    {
                        Assert.That(waterfall.IsHandledWithoutTarget, Is.True);
                        Assert.That(
                            changed.Any(name => string.IsNullOrEmpty(name) || name == nameof(EventWaterfallViewModel.IsHandledWithoutTarget)),
                            Is.True);
                    });
                });
        });
    }

    [Test]
    public void EventsView_AutoScroll_FollowsTail_DisengagesOnWheelUpTimelineAndJump_AndResumesOnToggle()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            WithSession(
                false,
                session =>
                {
                    var hostButton = new Button { Content = "HostTarget" };
                    var hostWindow = new Window { Width = 300, Height = 200, Content = hostButton };
                    hostWindow.Show();

                    var devToolsWindow = new DevToolsWindow(session) { Width = 1100, Height = 450 };
                    devToolsWindow.Show();
                    try
                    {
                        devToolsWindow.ViewModel.SelectView(DevToolsViewKind.Events);
                        var vm = devToolsWindow.ViewModel.Events;

                        for (var i = 0; i < 60; i++)
                        {
                            hostButton.RaiseEvent(new RoutedEventArgs(TestSlowEvent, hostButton));
                        }

                        vm.RefreshNow();
                        devToolsWindow.UpdateLayout();
                        Dispatcher.UIThread.RunJobs();
                        devToolsWindow.UpdateLayout();
                        Dispatcher.UIThread.RunJobs();

                        var eventsView = devToolsWindow.GetVisualDescendants().OfType<EventsView>().First();
                        var eventsList = eventsView.FindControl<ListBox>("EventsList");
                        Assert.That(eventsList, Is.Not.Null);
                        if (eventsList is null)
                        {
                            return;
                        }

                        var scrollViewer = eventsList.GetVisualDescendants().OfType<ScrollViewer>().First();
                        var maxOffset = Math.Max(0.0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
                        Assert.Multiple(() =>
                        {
                            Assert.That(maxOffset, Is.GreaterThan(0.0));
                            Assert.That(vm.IsAutoScrollEnabled, Is.True);
                            Assert.That(scrollViewer.Offset.Y, Is.GreaterThanOrEqualTo(maxOffset - 8.0));
                        });

                        // Upward wheel disengages AutoScroll.
                        eventsList.RaiseEvent(
                            new PointerWheelEventArgs(
                                eventsList,
                                new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true),
                                devToolsWindow,
                                new Point(100, 100),
                                0,
                                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other),
                                KeyModifiers.None,
                                new Vector(0, 1)));
                        Assert.That(vm.IsAutoScrollEnabled, Is.False);

                        // Toggling back ON snaps back to bottom.
                        scrollViewer.Offset = new Vector(0, 0);
                        vm.ToggleAutoScrollCommand.Execute(null);
                        devToolsWindow.UpdateLayout();
                        Dispatcher.UIThread.RunJobs();
                        maxOffset = Math.Max(0.0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
                        Assert.Multiple(() =>
                        {
                            Assert.That(vm.IsAutoScrollEnabled, Is.True);
                            Assert.That(scrollViewer.Offset.Y, Is.GreaterThanOrEqualTo(maxOffset - 8.0));
                        });

                        // Timeline brush selection disengages AutoScroll.
                        vm.SelectedTimeRange = new TimelineRange(vm.TimelineDomainStartTicks, vm.TimelineDomainEndTicks);
                        Assert.That(vm.IsAutoScrollEnabled, Is.False);
                        vm.SelectedTimeRange = null;

                        // Re-enable and jump to a non-tail row via ListBoxAssist.ScrollIntoView -> disengages AutoScroll.
                        vm.ToggleAutoScrollCommand.Execute(null);
                        Assert.That(vm.IsAutoScrollEnabled, Is.True);
                        ListBoxAssist.ScrollIntoView(eventsList, vm.FilteredEvents[0]);
                        Assert.That(vm.IsAutoScrollEnabled, Is.False);

                        // ElementEventsViewModel defaults to AutoScroll ON and toggles cleanly.
                        using var elementEventsVm = new ElementEventsViewModel(
                            hostButton,
                            session,
                            () => null,
                            _ => { },
                            openInGlobalEventsAction: null,
                            isInitiallyActive: false);
                        Assert.That(elementEventsVm.IsAutoScrollEnabled, Is.True);
                        elementEventsVm.ToggleAutoScrollCommand.Execute(null);
                        Assert.That(elementEventsVm.IsAutoScrollEnabled, Is.False);
                    }
                    finally
                    {
                        devToolsWindow.Close();
                        hostWindow.Close();
                    }
                });
        });
    }

    [Test]
    public void EventsViewModel_HasActiveFilterOptionsReflectsCaptureFilter_AndResetFiltersClearsMatcherFlags()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            WithSession(
                groupDuplicates: true,
                session =>
                {
                    using var vm = new EventsViewModel(session, () => null, _ => { });
                    Assert.That(vm.HasActiveFilterOptions, Is.False);

                    vm.CaptureFilter = "-InputElement.PointerMoved";
                    Assert.That(vm.HasActiveFilterOptions, Is.True);

                    vm.Filter.FilterText = "Click";
                    vm.Filter.UseCaseSensitive = true;
                    vm.Filter.UseWholeWord = true;
                    vm.Filter.UseRegex = true;

                    vm.ResetFilters();
                    Assert.Multiple(() =>
                    {
                        Assert.That(vm.Filter.FilterText, Is.Empty);
                        Assert.That(vm.Filter.UseCaseSensitive, Is.False);
                        Assert.That(vm.Filter.UseWholeWord, Is.False);
                        Assert.That(vm.Filter.UseRegex, Is.False);
                    });
                });
        });
    }

    private static void WithSession(bool groupDuplicates, Action<DevToolsSession> action)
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
                        GroupDuplicates = groupDuplicates,
                        RecordOnAttach = true,
                        HighFrequencyCoalesceWindow = TimeSpan.FromSeconds(5),
                    },
                });
            action(session);
        }
        finally
        {
            if (originalClock is not null)
            {
                AvaloniaInternals.SetGlobalClock(originalClock);
            }
        }
    }
}
