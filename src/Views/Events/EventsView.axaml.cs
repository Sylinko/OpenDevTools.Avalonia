using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Controls.Timeline;
using OpenDevTools.Avalonia.Services.Events;

namespace OpenDevTools.Avalonia.Views.Events;

internal partial class EventsView : DevUserControl<EventsViewModel>
{
    private Border? _activeResizer;
    private string? _resizingColumnKey;
    private double _resizeStartX;
    private double _resizeStartWidth;

    public EventsView()
    {
        InitializeComponent();
        Timeline.MarkerActivated += OnTimelineMarkerActivated;
        Timeline.LaneToggled += OnTimelineLaneToggled;
        Timeline.ContextMenuRequested += OnTimelineContextMenuRequested;
    }

    public void FocusFilterBox()
    {
        EventsFilterBox?.Focus();
        EventsFilterBox?.SelectAll();
    }

    protected override void OnViewModelAttached(EventsViewModel viewModel, CompositeDisposable subscriptions)
    {
        if (EventsSplitGrid is not null && EventsSplitter is not null)
        {
            subscriptions.Add(SplitterPersistence.AttachColumnPixelWidth(
                EventsSplitGrid,
                columnIndex: 2,
                EventsSplitter,
                () => viewModel.Settings.EventsWaterfallPaneWidth,
                width => viewModel.Settings.EventsWaterfallPaneWidth = width));
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Handled || e.Key != Key.Escape || e.Source is TextBox or SelectableTextBlock || ViewModel is not { } vm)
        {
            return;
        }

        if (vm.HasTimeRange)
        {
            vm.SelectedTimeRange = null;
            e.Handled = true;
        }
        else if (vm.IsZoomed)
        {
            vm.ViewportRange = null;
            e.Handled = true;
        }
    }

    private void OnTimelineMarkerActivated(object? sender, object? tag)
    {
        if (EventsList.SelectedItem is not null)
        {
            ListBoxAssist.ScrollIntoView(EventsList, EventsList.SelectedItem);
        }
    }

    private void OnTimelineLaneToggled(object? sender, TimelineLaneInfo lane)
    {
        ViewModel?.ToggleLane(lane.Key);
    }

    private void OnTimelineContextMenuRequested(object? sender, TimelineContextMenuRequest request)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        var flyout = new MenuFlyout();
        switch (request.TargetKind)
        {
            case TimelineContextTargetKind.LaneLegend when request.Lane is { } lane:
                flyout.Items.Add(
                    DevMenuItems.Create(
                        lane.IsEnabled ? $"Hide {lane.Label}" : $"Show {lane.Label}",
                        lane.IsEnabled ? DevIconKind.EyeOff : DevIconKind.Eye,
                        () => vm.ToggleLane(lane.Key)));
                flyout.Items.Add(
                    DevMenuItems.Create(
                        $"Solo {lane.Label}",
                        DevIconKind.Target,
                        () => vm.SoloLane(lane.Key)));
                flyout.Items.Add(new Separator());
                flyout.Items.Add(
                    DevMenuItems.Create(
                        "Show All Categories",
                        DevIconKind.Checks,
                        vm.ShowAllLanes));
                break;

            case TimelineContextTargetKind.Marker when request.Marker is { Tag: RecordedEventEntry entry }:
                flyout.Items.Add(
                    DevMenuItems.Create(
                        "Zoom Around Event (±50 ms)",
                        DevIconKind.Search,
                        () => vm.ZoomAroundEntry(entry, TimeSpan.FromMilliseconds(50))));
                flyout.Items.Add(
                    DevMenuItems.Create(
                        "Select Event",
                        DevIconKind.Events,
                        () =>
                        {
                            vm.SelectEntry(entry);
                            if (EventsList.SelectedItem is not null)
                            {
                                ListBoxAssist.ScrollIntoView(EventsList, EventsList.SelectedItem);
                            }
                        }));
                flyout.Items.Add(new Separator());
                flyout.Items.Add(
                    DevMenuItems.Create(
                        "Locate Source",
                        DevIconKind.Target,
                        () => vm.LocateEntrySource(entry),
                        isEnabled: entry.Source?.IsAlive == true));
                if (entry.HandledBy is not null)
                {
                    flyout.Items.Add(
                        DevMenuItems.Create(
                            "Locate Handler",
                            DevIconKind.Target,
                            () => vm.LocateEntryHandler(entry),
                            isEnabled: entry.HandledBy.IsAlive));
                }

                flyout.Items.Add(new Separator());
                flyout.Items.Add(DevMenuItems.Create("Filter by Event", DevIconKind.Sliders, () => vm.FilterByEntryEvent(entry)));
                flyout.Items.Add(
                    DevMenuItems.Create(
                        "Filter by Source",
                        DevIconKind.Sliders,
                        () => vm.FilterByEntrySource(entry),
                        isEnabled: entry.Source is not null));
                flyout.Items.Add(
                    DevMenuItems.Create(
                        $"Ignore {entry.RoutedEvent.Name} at Source",
                        DevIconKind.Ban,
                        () => vm.IgnoreEntryEventAtSource(entry)));
                flyout.Items.Add(new Separator());
                flyout.Items.Add(DevMenuItems.Create("Copy Event for AI", DevIconKind.Copy, () => vm.CopyEntryForAi(entry)));
                break;

            case TimelineContextTargetKind.Selection:
                flyout.Items.Add(DevMenuItems.Create("Zoom to Selection", DevIconKind.Search, vm.ZoomToSelection));
                flyout.Items.Add(DevMenuItems.Create("Copy Selection for AI", DevIconKind.Copy, vm.CopySelectionForAiCommand));
                flyout.Items.Add(DevMenuItems.Create("Clear Selection", DevIconKind.Close, () => vm.SelectedTimeRange = null));
                if (vm.IsZoomed)
                {
                    flyout.Items.Add(new Separator());
                    flyout.Items.Add(DevMenuItems.Create("Reset Zoom (Fit All)", DevIconKind.Reset, () => vm.ViewportRange = null));
                }

                break;

            default:
                if (vm.IsZoomed)
                {
                    flyout.Items.Add(DevMenuItems.Create("Reset Zoom (Fit All)", DevIconKind.Reset, () => vm.ViewportRange = null));
                }

                if (vm.HasTimeRange)
                {
                    flyout.Items.Add(DevMenuItems.Create("Clear Selection", DevIconKind.Close, () => vm.SelectedTimeRange = null));
                }

                if (flyout.Items.Count > 0)
                {
                    flyout.Items.Add(new Separator());
                }

                flyout.Items.Add(
                    DevMenuItems.Create(
                        vm.PauseToolTip,
                        vm.IsActivelyRecording ? DevIconKind.Pause : DevIconKind.Play,
                        vm.TogglePauseCommand));
                flyout.Items.Add(DevMenuItems.Create("Clear All Events", DevIconKind.Trash, vm.ClearCommand));
                break;
        }

        flyout.ShowAt(Timeline, showAtPointer: true);
    }

    private void OnColumnResizerPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: string columnKey } border ||
            ViewModel is not { } vm ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.ClickCount >= 2)
        {
            vm.ResetColumnWidth(columnKey);
            e.Handled = true;
            return;
        }

        _activeResizer = border;
        _resizingColumnKey = columnKey;
        _resizeStartX = e.GetPosition(this).X;
        _resizeStartWidth = GetColumnWidth(vm, columnKey);
        border.Classes.Add("dragging");
        e.Pointer.Capture(border);
        e.Handled = true;
    }

    private void OnColumnResizerPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_activeResizer is null ||
            _resizingColumnKey is not { } columnKey ||
            ViewModel is not { } vm)
        {
            return;
        }

        var delta = e.GetPosition(this).X - _resizeStartX;
        var nextWidth = string.Equals(columnKey, "Duration", StringComparison.Ordinal) ? _resizeStartWidth - delta : _resizeStartWidth + delta;
        SetColumnWidth(vm, columnKey, nextWidth);
        e.Handled = true;
    }

    private void OnColumnResizerPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_activeResizer is null)
        {
            return;
        }

        EndColumnResize(e.Pointer);
        e.Handled = true;
    }

    private void OnColumnResizerPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        EndColumnResize(pointer: null);
    }

    private void EndColumnResize(IPointer? pointer)
    {
        if (_activeResizer is { } border)
        {
            border.Classes.Remove("dragging");
            if (pointer is not null && ReferenceEquals(pointer.Captured, border))
            {
                pointer.Capture(null);
            }
        }

        _activeResizer = null;
        _resizingColumnKey = null;
    }

    private static double GetColumnWidth(EventsViewModel vm, string columnKey)
    {
        return columnKey switch
        {
            "Time" => vm.TimeColumnWidth,
            "Event" => vm.EventColumnWidth,
            "Source" => vm.SourceColumnWidth,
            "HandledBy" => vm.HandledByColumnWidth,
            "Duration" => vm.DurationColumnWidth,
            _ => 0.0,
        };
    }

    private static void SetColumnWidth(EventsViewModel vm, string columnKey, double width)
    {
        switch (columnKey)
        {
            case "Time":
                vm.TimeColumnWidth = width;
                break;
            case "Event":
                vm.EventColumnWidth = width;
                break;
            case "Source":
                vm.SourceColumnWidth = width;
                break;
            case "HandledBy":
                vm.HandledByColumnWidth = width;
                break;
            case "Duration":
                vm.DurationColumnWidth = width;
                break;
        }
    }

    private void OnEventsListContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        e.Handled = true;
        if (ViewModel is not { } vm)
        {
            return;
        }

        var item = (e.Source as Visual)?
            .GetSelfAndVisualAncestors()
            .OfType<ListBoxItem>()
            .FirstOrDefault();
        if (item?.DataContext is not RecordedEventRowViewModel row)
        {
            return;
        }

        vm.SelectedEvent = row;
        if (EventsList.Resources.TryGetResource("EventRowContextFlyout", null, out var resource) &&
            resource is MenuFlyout flyout)
        {
            flyout.ShowAt(EventsList, showAtPointer: true);
        }
    }
}
