using System.Runtime.CompilerServices;
using Avalonia.Input.Platform;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Controls.Timeline;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.AiExport;
using OpenDevTools.Avalonia.Services.Events;

namespace OpenDevTools.Avalonia.Views.Events;

internal enum EventsSortColumn
{
    Time,
    Event,
    Source,
    HandledBy,
    Duration,
}

internal enum EventsSortDirection
{
    Ascending,
    Descending,
}

internal sealed class EventsViewModel : ActivatableViewModel
{
    public const double DefaultTimeColumnWidth = DevToolsColumnDefaults.DefaultEventTimeWidth;
    public const double MinTimeColumnWidth = DevToolsColumnDefaults.MinEventTimeWidth;
    public const double MaxTimeColumnWidth = DevToolsColumnDefaults.MaxEventTimeWidth;

    public const double DefaultEventColumnWidth = DevToolsColumnDefaults.DefaultEventNameWidth;
    public const double MinEventColumnWidth = DevToolsColumnDefaults.MinEventNameWidth;
    public const double MaxEventColumnWidth = DevToolsColumnDefaults.MaxEventNameWidth;

    public const double DefaultSourceColumnWidth = DevToolsColumnDefaults.DefaultEventSourceWidth;
    public const double MinSourceColumnWidth = DevToolsColumnDefaults.MinEventSourceWidth;
    public const double MaxSourceColumnWidth = DevToolsColumnDefaults.MaxEventSourceWidth;

    public const double DefaultHandledByColumnWidth = DevToolsColumnDefaults.DefaultEventHandledByWidth;
    public const double MinHandledByColumnWidth = DevToolsColumnDefaults.MinEventHandledByWidth;
    public const double MaxHandledByColumnWidth = DevToolsColumnDefaults.MaxEventHandledByWidth;

    public const double DefaultDurationColumnWidth = DevToolsColumnDefaults.DefaultEventDurationWidth;
    public const double MinDurationColumnWidth = DevToolsColumnDefaults.MinEventDurationWidth;
    public const double MaxDurationColumnWidth = DevToolsColumnDefaults.MaxEventDurationWidth;

    private static readonly TimeSpan RefreshThrottleInterval = TimeSpan.FromMilliseconds(80);
    private static readonly long SlowThresholdTicks = StopwatchHelper.TimeSpanToTicks(
        TimeSpan.FromMilliseconds(RecordedEventRowViewModel.SlowThresholdMs));

    private readonly DevToolsSession _session;
    private readonly Func<IClipboard?> _clipboardProvider;
    private readonly Action<object> _locateElementAction;
    private readonly LiveRefreshScheduler _refreshScheduler;

    private int _filterBatchDepth;
    private bool _batchNeedsLanesRebuild;
    private bool _batchNeedsActiveFilterNotify;
    private bool _batchNeedsRefresh;
    private bool _isSyncingSelection;
    private bool _isSyncingSettings;
    private int _totalSnapshotCount;
    private long? _epochOriginTicks;
    private long _lastOriginTicks;
    private int _lastFilterVersion;
    private int _filterVersion;
    private readonly HashSet<long> _coalescedSequenceIds = [];
    private List<RecordedEventEntry>? _cachedTimelineEntries;
    private TimelineMarker[]? _cachedTimelineMarkers;

    public EventsViewModel(
        DevToolsSession session,
        Func<IClipboard?> clipboardProvider,
        Action<object> locateElementAction)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _clipboardProvider = clipboardProvider ?? throw new ArgumentNullException(nameof(clipboardProvider));
        _locateElementAction = locateElementAction ?? throw new ArgumentNullException(nameof(locateElementAction));

        Filter = new FilterMatcher();
        Filter.FilterChanged += OnFilterChanged;
        LifetimeDisposables.Add(Disposable.Create(() => Filter.FilterChanged -= OnFilterChanged));

        Waterfall = new EventWaterfallViewModel(
            _session.SourceLocator,
            _session.SourceNavigationService,
            _clipboardProvider,
            _locateElementAction,
            _session.AiExportService);

        _refreshScheduler = new LiveRefreshScheduler(
            RefreshNow,
            _session.RefreshHold,
            RefreshThrottleInterval,
            priority: DispatcherPriority.Background,
            canRefresh: () => IsViewActive && !IsDisposed);
        LifetimeDisposables.Add(_refreshScheduler);

        LifetimeDisposables.Add(CopyFeedback);

        TogglePauseCommand = new RelayCommand(() =>
        {
            if (!IsRecorderEnabled)
            {
                IsRecorderEnabled = true;
                IsPaused = false;
            }
            else
            {
                IsPaused = !IsPaused;
            }
        });
        ClearCommand = new RelayCommand(() => _session.EventRecorder.Clear());
        ToggleAutoScrollCommand = new RelayCommand(() => IsAutoScrollEnabled = !IsAutoScrollEnabled);
        ExportFilteredJsonlCommand = new RelayCommand(() => ExportFilteredFile(DiagnosticExportFormat.Jsonl, useFilePicker: false), () => FilteredEvents.Count > 0);
        ExportFilteredTsvCommand = new RelayCommand(() => ExportFilteredFile(DiagnosticExportFormat.Tsv, useFilePicker: false), () => FilteredEvents.Count > 0);
        SaveFilteredEventsAsCommand = new RelayCommand(() => ExportFilteredFile(DiagnosticExportFormat.Jsonl, useFilePicker: true), () => FilteredEvents.Count > 0);
        CopyFilteredForAiCommand = new RelayCommand(CopyFilteredForAi, () => FilteredEvents.Count > 0);
        CopySelectionForAiCommand = new RelayCommand(CopySelectionForAi, () => HasTimeRange && FilteredEvents.Count > 0);
        AiActions =
        [
            new AiCopyMenuAction("Export TSV & Copy Path", DevIconKind.Download, () => ExportFilteredFile(DiagnosticExportFormat.Tsv, useFilePicker: false), () => FilteredEvents.Count > 0, Hint: "TSV"),
            new AiCopyMenuAction("Save As...", DevIconKind.FileCode, () => ExportFilteredFile(DiagnosticExportFormat.Jsonl, useFilePicker: true), () => FilteredEvents.Count > 0, Hint: "File"),
            new AiCopyMenuAction("Copy Summary (Markdown)", DevIconKind.Copy, CopyFilteredForAi, () => FilteredEvents.Count > 0, IsSeparatorBefore: true, Hint: "MD"),
            new AiCopyMenuAction("Copy Selected Event", DevIconKind.Target, CopyRowForAi, () => SelectedEvent is not null, Hint: "MD"),
        ];
        ClearTimeRangeCommand = new RelayCommand(() => SelectedTimeRange = null);
        ClearPinnedTargetCommand = new RelayCommand(() => PinnedTargetFilter = null);
        ResetZoomCommand = new RelayCommand(() => ViewportRange = null, () => IsZoomed);
        ZoomToSelectionCommand = new RelayCommand(ZoomToSelection, () => HasTimeRange);
        ResetFiltersCommand = new RelayCommand(ResetFilters);
        LocateRowSourceCommand = new RelayCommand(LocateRowSource, () => SelectedEvent?.Entry.Source?.IsAlive == true);
        LocateRowHandlerCommand = new RelayCommand(LocateRowHandler, () => SelectedEvent?.Entry.HandledBy?.IsAlive == true);
        FilterByRowEventCommand = new RelayCommand(FilterByRowEvent, () => SelectedEvent is not null);
        FilterByRowSourceCommand = new RelayCommand(FilterByRowSource, () => SelectedEvent?.Entry.Source is not null);
        IgnoreRowEventAtSourceCommand = new RelayCommand(IgnoreRowEventAtSource, () => SelectedEvent is not null);
        CopyRowForAiCommand = new RelayCommand(CopyRowForAi, () => SelectedEvent is not null);
        ToggleSortCommand = new RelayCommand<EventsSortColumn>(ToggleSort);
        ResetSortCommand = new RelayCommand(ResetSort, () => !IsDefaultSort);
        ResetColumnWidthsCommand = new RelayCommand(ResetColumnWidths);

        _isSyncingSettings = true;
        try
        {
            TimeColumnWidth = _session.Settings.EventTimeColumnWidth;
            EventColumnWidth = _session.Settings.EventNameColumnWidth;
            SourceColumnWidth = _session.Settings.EventSourceColumnWidth;
            HandledByColumnWidth = _session.Settings.EventHandledByColumnWidth;
            DurationColumnWidth = _session.Settings.EventDurationColumnWidth;
        }
        finally
        {
            _isSyncingSettings = false;
        }

        _session.EventRecorder.RecordingChanged += OnRecordingChanged;
        LifetimeDisposables.Add(Disposable.Create(() => _session.EventRecorder.RecordingChanged -= OnRecordingChanged));
        LifetimeDisposables.SubscribePropertyChanged(_session.EventRecorder, OnRecorderPropertyChanged);
        LifetimeDisposables.SubscribePropertyChanged(_session.Settings, OnSettingsPropertyChanged);

        TimelineLanes = BuildTimelineLanes();
        UpdateTelemetrySummary();
    }

    public FilterMatcher Filter { get; }

    public EventWaterfallViewModel Waterfall { get; }

    public IReadOnlyList<TimelineLaneInfo> TimelineLanes
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public TimelineWheelMode TimelineWheelMode => _session.Settings.TimelineWheelMode;

    public TimelineRange? ViewportRange
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(IsZoomed));
                RaisePropertyChanged(nameof(ZoomWindowLabel));
                ResetZoomCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsZoomed => ViewportRange is not null;

    public string ZoomWindowLabel
    {
        get
        {
            if (ViewportRange is not { } range)
            {
                return string.Empty;
            }

            var spanMs = StopwatchHelper.TicksToTimeSpan(range.DurationTicks).TotalMilliseconds;
            return spanMs >= 1000.0 ?
                $"Zoom: {(spanMs / 1000.0).ToString("0.00", CultureInfo.InvariantCulture)} s" :
                $"Zoom: {spanMs.ToString("0.0", CultureInfo.InvariantCulture)} ms";
        }
    }

    public IReadOnlyList<TimelineMarker> TimelineMarkers
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    public long TimelineDomainStartTicks
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public long TimelineDomainEndTicks
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public TimelineRange? SelectedTimeRange
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                if (value is not null && IsAutoScrollEnabled)
                {
                    IsAutoScrollEnabled = false;
                }

                _filterVersion++;
                RaisePropertyChanged(nameof(HasTimeRange));
                RaisePropertyChanged(nameof(TimeRangeLabel));
                ZoomToSelectionCommand.RaiseCanExecuteChanged();
                CopySelectionForAiCommand.RaiseCanExecuteChanged();
                if (_filterBatchDepth > 0)
                {
                    _batchNeedsActiveFilterNotify = true;
                    _batchNeedsRefresh = true;
                }
                else
                {
                    RaisePropertyChanged(nameof(HasActiveFilterOptions));
                    RefilterTimeRangeOnly();
                }
            }
        }
    }

    public bool HasTimeRange => SelectedTimeRange is not null;

    public string TimeRangeLabel
    {
        get
        {
            if (SelectedTimeRange is not { } range)
            {
                return string.Empty;
            }

            var origin = TimelineDomainStartTicks;
            var startMs = StopwatchHelper.TicksToTimeSpan(Math.Max(0, range.MinTicks - origin)).TotalMilliseconds;
            var endMs = StopwatchHelper.TicksToTimeSpan(Math.Max(0, range.MaxTicks - origin)).TotalMilliseconds;
            return $"{FormatRangeMs(startMs)} – {FormatRangeMs(endMs)}";
        }
    }

    public object? SelectedTimelineMarkerTag
    {
        get;
        set
        {
            if (!SetProperty(ref field, value) || _isSyncingSelection)
            {
                return;
            }

            _isSyncingSelection = true;
            try
            {
                if (value is RecordedEventEntry entry)
                {
                    var match = FilteredEvents.FirstOrDefault(row => ReferenceEquals(row.Entry, entry));
                    if (match is not null)
                    {
                        SelectedEvent = match;
                    }
                    else
                    {
                        Waterfall.SetEntry(entry);
                    }
                }
            }
            finally
            {
                _isSyncingSelection = false;
            }
        }
    }

    public BulkObservableCollection<RecordedEventRowViewModel> FilteredEvents { get; } = [];

    public RecordedEventRowViewModel? SelectedEvent
    {
        get;
        set
        {
            if (!SetProperty(ref field, value))
            {
                return;
            }

            Waterfall.SetEntry(value?.Entry);
            RaiseRowCommandStates();

            if (!_isSyncingSelection)
            {
                _isSyncingSelection = true;
                try
                {
                    SelectedTimelineMarkerTag = value?.Entry;
                }
                finally
                {
                    _isSyncingSelection = false;
                }
            }
        }
    }

    public bool HasAnyEvents => FilteredEvents.Count > 0;

    public bool IsRecorderEnabled
    {
        get => _session.EventRecorder.IsEnabled;
        set => _session.EventRecorder.IsEnabled = value;
    }

    public bool GroupDuplicates
    {
        get => _session.Settings.EventRecorderGroupDuplicates;
        set => _session.Settings.EventRecorderGroupDuplicates = value;
    }

    public string CaptureFilter
    {
        get => _session.Settings.EventRecorderCaptureFilter;
        set => _session.Settings.EventRecorderCaptureFilter = value;
    }

    public bool IsPaused
    {
        get => _session.EventRecorder.IsPaused;
        set => _session.EventRecorder.IsPaused = value;
    }

    public bool IsActivelyRecording => _session.EventRecorder.IsActivelyRecording;

    public bool IsAutoScrollEnabled
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(AutoScrollToolTip));
            }
        }
    } = true;

    public string AutoScrollToolTip => IsAutoScrollEnabled ? "Auto-scroll enabled (scroll up to pause)" : "Auto-scroll paused (click to follow tail)";

    public string PauseToolTip => IsActivelyRecording ? "Pause recording"
        : !IsRecorderEnabled ? "Enable event capture"
        : "Resume recording";

    public string EmptyStateTitle => !IsRecorderEnabled ? "Event capture is disabled"
        : _totalSnapshotCount == 0 ? "No routed events recorded yet"
        : "No events match current filters";

    public string EmptyStateDescription => !IsRecorderEnabled ?
        "Click the record button or enable Capture routed events in Settings to start capturing routed events." :
        _totalSnapshotCount == 0 ?
            "Interact with the host window to capture routed events, tunnel/bubble routes, and handler attribution." :
            "Adjust category toggles, search text, target pin, or clear the timeline range selection.";

    public bool ShowInput
    {
        get;
        set => SetCategoryOption(ref field, value);
    } = true;

    public bool ShowFocus
    {
        get;
        set => SetCategoryOption(ref field, value);
    } = true;

    public bool ShowControl
    {
        get;
        set => SetCategoryOption(ref field, value);
    } = true;

    public bool ShowLayout
    {
        get;
        set => SetCategoryOption(ref field, value);
    } = true;

    public bool ShowLifecycle
    {
        get;
        set => SetCategoryOption(ref field, value);
    } = true;

    public bool ShowOther
    {
        get;
        set => SetCategoryOption(ref field, value);
    } = true;

    public bool HandledOnly
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                _filterVersion++;
                using (BeginFilterBatch())
                {
                    if (value && UnhandledOnly)
                    {
                        UnhandledOnly = false;
                    }

                    _batchNeedsActiveFilterNotify = true;
                    _batchNeedsRefresh = true;
                }
            }
        }
    }

    public bool UnhandledOnly
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                _filterVersion++;
                using (BeginFilterBatch())
                {
                    if (value && HandledOnly)
                    {
                        HandledOnly = false;
                    }

                    _batchNeedsActiveFilterNotify = true;
                    _batchNeedsRefresh = true;
                }
            }
        }
    }

    public bool SlowOnly
    {
        get;
        set => SetFilterOption(ref field, value);
    }

    public bool HideCoalescedHighFrequency
    {
        get;
        set => SetFilterOption(ref field, value);
    }

    public TrackedElementRef? PinnedTargetFilter
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                _filterVersion++;
                RaisePropertyChanged(nameof(HasPinnedTarget));
                RaisePropertyChanged(nameof(PinnedTargetLabel));
                if (_filterBatchDepth > 0)
                {
                    _batchNeedsActiveFilterNotify = true;
                    _batchNeedsRefresh = true;
                }
                else
                {
                    RaisePropertyChanged(nameof(HasActiveFilterOptions));
                    RefreshNow();
                }
            }
        }
    }

    public bool HasPinnedTarget => PinnedTargetFilter is not null;

    public string PinnedTargetLabel => PinnedTargetFilter?.DisplayNameWithLiveness ?? string.Empty;

    public bool HasActiveFilterOptions =>
        !ShowInput ||
        !ShowFocus ||
        !ShowControl ||
        !ShowLayout ||
        !ShowLifecycle ||
        !ShowOther ||
        HandledOnly ||
        UnhandledOnly ||
        SlowOnly ||
        HideCoalescedHighFrequency ||
        HasTimeRange ||
        HasPinnedTarget ||
        !string.IsNullOrWhiteSpace(CaptureFilter);

    public string TelemetrySummaryText
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    public CopyFeedbackState CopyFeedback { get; } = new("Export", defaultIconKind: DevIconKind.Download);

    public RelayCommand ExportFilteredJsonlCommand { get; }

    public RelayCommand ExportFilteredTsvCommand { get; }

    public RelayCommand SaveFilteredEventsAsCommand { get; }

    public DevToolsSettingsService Settings => _session.Settings;

    public IReadOnlyList<AiCopyMenuAction> AiActions { get; }

    public EventsSortColumn SortColumn
    {
        get;
        private set => SetProperty(ref field, value);
    } = EventsSortColumn.Time;

    public EventsSortDirection SortDirection
    {
        get;
        private set => SetProperty(ref field, value);
    } = EventsSortDirection.Ascending;

    public bool IsDefaultSort => SortColumn == EventsSortColumn.Time && SortDirection == EventsSortDirection.Ascending;

    public bool IsTimeSorted => SortColumn == EventsSortColumn.Time;

    public bool IsEventSorted => SortColumn == EventsSortColumn.Event;

    public bool IsSourceSorted => SortColumn == EventsSortColumn.Source;

    public bool IsHandledBySorted => SortColumn == EventsSortColumn.HandledBy;

    public bool IsDurationSorted => SortColumn == EventsSortColumn.Duration;

    public DevIconKind SortIconKind => SortDirection == EventsSortDirection.Ascending ? DevIconKind.ChevronUp : DevIconKind.ChevronDown;

    public double TimeColumnWidth
    {
        get;
        set => SetColumnWidth(
            ref field,
            value,
            DefaultTimeColumnWidth,
            MinTimeColumnWidth,
            MaxTimeColumnWidth,
            w => _session.Settings.EventTimeColumnWidth = w);
    }

    public double EventColumnWidth
    {
        get;
        set => SetColumnWidth(
            ref field,
            value,
            DefaultEventColumnWidth,
            MinEventColumnWidth,
            MaxEventColumnWidth,
            w => _session.Settings.EventNameColumnWidth = w);
    }

    public double SourceColumnWidth
    {
        get;
        set => SetColumnWidth(
            ref field,
            value,
            DefaultSourceColumnWidth,
            MinSourceColumnWidth,
            MaxSourceColumnWidth,
            w => _session.Settings.EventSourceColumnWidth = w);
    }

    public double HandledByColumnWidth
    {
        get;
        set => SetColumnWidth(
            ref field,
            value,
            DefaultHandledByColumnWidth,
            MinHandledByColumnWidth,
            MaxHandledByColumnWidth,
            w => _session.Settings.EventHandledByColumnWidth = w);
    }

    public double DurationColumnWidth
    {
        get;
        set => SetColumnWidth(
            ref field,
            value,
            DefaultDurationColumnWidth,
            MinDurationColumnWidth,
            MaxDurationColumnWidth,
            w => _session.Settings.EventDurationColumnWidth = w);
    }

    public bool ShowSourceColumn
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    public bool ShowHandledByColumn
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    public bool ShowPayloadColumn
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    public ICommand TogglePauseCommand { get; }

    public ICommand ClearCommand { get; }

    public RelayCommand CopyFilteredForAiCommand { get; }

    public RelayCommand CopySelectionForAiCommand { get; }

    public ICommand ClearTimeRangeCommand { get; }

    public ICommand ClearPinnedTargetCommand { get; }

    public RelayCommand ResetZoomCommand { get; }

    public RelayCommand ZoomToSelectionCommand { get; }

    public ICommand ResetFiltersCommand { get; }

    public RelayCommand LocateRowSourceCommand { get; }

    public RelayCommand LocateRowHandlerCommand { get; }

    public RelayCommand FilterByRowEventCommand { get; }

    public RelayCommand FilterByRowSourceCommand { get; }

    public RelayCommand IgnoreRowEventAtSourceCommand { get; }

    public RelayCommand CopyRowForAiCommand { get; }

    public RelayCommand<EventsSortColumn> ToggleSortCommand { get; }

    public RelayCommand ResetSortCommand { get; }

    public RelayCommand ToggleAutoScrollCommand { get; }

    public ICommand ResetColumnWidthsCommand { get; }

    public void ToggleSort(EventsSortColumn column)
    {
        if (column == EventsSortColumn.Time)
        {
            if (SortColumn == EventsSortColumn.Time)
            {
                var nextDirection = SortDirection == EventsSortDirection.Ascending ? EventsSortDirection.Descending : EventsSortDirection.Ascending;
                ApplySort(EventsSortColumn.Time, nextDirection);
            }
            else
            {
                ApplySort(EventsSortColumn.Time, EventsSortDirection.Ascending);
            }

            return;
        }

        if (column == EventsSortColumn.Duration)
        {
            if (SortColumn != EventsSortColumn.Duration)
            {
                ApplySort(EventsSortColumn.Duration, EventsSortDirection.Descending);
            }
            else if (SortDirection == EventsSortDirection.Descending)
            {
                ApplySort(EventsSortColumn.Duration, EventsSortDirection.Ascending);
            }
            else
            {
                ApplySort(EventsSortColumn.Time, EventsSortDirection.Ascending);
            }

            return;
        }

        if (SortColumn != column)
        {
            ApplySort(column, EventsSortDirection.Ascending);
        }
        else if (SortDirection == EventsSortDirection.Ascending)
        {
            ApplySort(column, EventsSortDirection.Descending);
        }
        else
        {
            ApplySort(EventsSortColumn.Time, EventsSortDirection.Ascending);
        }
    }

    public void ResetSort()
    {
        if (IsDefaultSort)
        {
            return;
        }

        ApplySort(EventsSortColumn.Time, EventsSortDirection.Ascending);
    }

    public void ResetColumnWidth(string columnKey)
    {
        switch (columnKey)
        {
            case "Time":
                TimeColumnWidth = DefaultTimeColumnWidth;
                break;
            case "Event":
                EventColumnWidth = DefaultEventColumnWidth;
                break;
            case "Source":
                SourceColumnWidth = DefaultSourceColumnWidth;
                break;
            case "HandledBy":
                HandledByColumnWidth = DefaultHandledByColumnWidth;
                break;
            case "Duration":
                DurationColumnWidth = DefaultDurationColumnWidth;
                break;
        }
    }

    public void ResetColumnWidths()
    {
        TimeColumnWidth = DefaultTimeColumnWidth;
        EventColumnWidth = DefaultEventColumnWidth;
        SourceColumnWidth = DefaultSourceColumnWidth;
        HandledByColumnWidth = DefaultHandledByColumnWidth;
        DurationColumnWidth = DefaultDurationColumnWidth;
    }

    public void FilterByTarget(object target)
    {
        _session.EventRecorder.SyncRegisteredEvents();
        using (BeginFilterBatch(forceRefresh: true))
        {
            PinnedTargetFilter = TrackedElementRef.GetOrCreate(target);
        }
    }

    public void ToggleLane(string laneKey)
    {
        switch (laneKey)
        {
            case nameof(EventCategory.Input):
                ShowInput = !ShowInput;
                break;
            case nameof(EventCategory.Focus):
                ShowFocus = !ShowFocus;
                break;
            case nameof(EventCategory.Control):
                ShowControl = !ShowControl;
                break;
            case nameof(EventCategory.Layout):
                ShowLayout = !ShowLayout;
                break;
            case nameof(EventCategory.Lifecycle):
                ShowLifecycle = !ShowLifecycle;
                break;
            case nameof(EventCategory.Other):
                ShowOther = !ShowOther;
                break;
        }
    }

    public void SoloLane(string laneKey)
    {
        using (BeginFilterBatch())
        {
            ShowInput = string.Equals(laneKey, nameof(EventCategory.Input), StringComparison.Ordinal);
            ShowFocus = string.Equals(laneKey, nameof(EventCategory.Focus), StringComparison.Ordinal);
            ShowControl = string.Equals(laneKey, nameof(EventCategory.Control), StringComparison.Ordinal);
            ShowLayout = string.Equals(laneKey, nameof(EventCategory.Layout), StringComparison.Ordinal);
            ShowLifecycle = string.Equals(laneKey, nameof(EventCategory.Lifecycle), StringComparison.Ordinal);
            ShowOther = string.Equals(laneKey, nameof(EventCategory.Other), StringComparison.Ordinal);
        }
    }

    public void ShowAllLanes()
    {
        using (BeginFilterBatch())
        {
            ShowInput = true;
            ShowFocus = true;
            ShowControl = true;
            ShowLayout = true;
            ShowLifecycle = true;
            ShowOther = true;
        }
    }

    public void SelectEntry(RecordedEventEntry entry)
    {
        var match = FilteredEvents.FirstOrDefault(row => ReferenceEquals(row.Entry, entry));
        if (match is not null)
        {
            SelectedEvent = match;
        }
        else
        {
            SelectedTimelineMarkerTag = entry;
            Waterfall.SetEntry(entry);
        }
    }

    public void ZoomToSelection()
    {
        if (SelectedTimeRange is not { } selection || TimelineDomainEndTicks <= TimelineDomainStartTicks)
        {
            return;
        }

        ViewportRange = ClampViewportRange(selection);
    }

    public void ZoomAroundEntry(RecordedEventEntry entry, TimeSpan halfWindow)
    {
        if (TimelineDomainEndTicks <= TimelineDomainStartTicks)
        {
            return;
        }

        var halfTicks = StopwatchHelper.TimeSpanToTicks(halfWindow);
        ViewportRange = ClampViewportRange(new TimelineRange(entry.StartStopwatchTicks - halfTicks, entry.EndStopwatchTicks + halfTicks));
    }

    public void LocateEntrySource(RecordedEventEntry entry)
    {
        if (entry.Source?.TryGetTarget() is { } target)
        {
            _locateElementAction(target);
        }
    }

    public void LocateEntryHandler(RecordedEventEntry entry)
    {
        if (entry.HandledBy?.TryGetTarget() is { } target)
        {
            _locateElementAction(target);
        }
    }

    public void FilterByEntryEvent(RecordedEventEntry entry)
    {
        Filter.FilterText = entry.RoutedEvent.Name;
    }

    public void FilterByEntrySource(RecordedEventEntry entry)
    {
        if (entry.Source is { } source)
        {
            PinnedTargetFilter = source;
        }
    }

    public void IgnoreEntryEventAtSource(RecordedEventEntry entry)
    {
        var pattern = $"{entry.RoutedEvent.OwnerType.Name}.{entry.RoutedEvent.Name}";
        CaptureFilter = Common.CaptureFilter.AppendExclude(CaptureFilter, pattern);
    }

    public void CopyEntryForAi(RecordedEventEntry entry)
    {
        if (_clipboardProvider() is not { } clipboard)
        {
            return;
        }

        var result = _session.AiExportService.ExportSingleEvent(entry);
        CopyFeedback.CopyAiResultAsync(clipboard, result, "Failed to copy event trace.").Detach();
    }

    public void ResetFilters()
    {
        using (BeginFilterBatch(forceRefresh: true))
        {
            ShowInput = true;
            ShowFocus = true;
            ShowControl = true;
            ShowLayout = true;
            ShowLifecycle = true;
            ShowOther = true;
            HandledOnly = false;
            UnhandledOnly = false;
            SlowOnly = false;
            HideCoalescedHighFrequency = false;
            Filter.ApplyState(FilterMatcherState.Default, notify: false);
            _filterVersion++;
            SelectedTimeRange = null;
            PinnedTargetFilter = null;
            ViewportRange = null;
        }
    }

    public void RefreshNow()
    {
        _refreshScheduler.CancelPending();
        var snapshot = _session.EventRecorder.GetSnapshot();
        _totalSnapshotCount = snapshot.Count;

        var pinnedTarget = PinnedTargetFilter;
        var pinnedObj = pinnedTarget?.TryGetTarget();
        var activeRange = SelectedTimeRange;

        var timelineEntries = new List<RecordedEventEntry>(snapshot.Count);
        foreach (var entry in snapshot)
        {
            if (!MatchesNonTimeFilters(entry, pinnedTarget, pinnedObj))
            {
                continue;
            }

            timelineEntries.Add(entry);
        }

        long domainStart = 0;
        long domainEnd = 0;
        TimelineMarker[] markers;
        if (timelineEntries.Count > 0)
        {
            domainStart = timelineEntries[0].StartStopwatchTicks;
            var maxEnd = timelineEntries[0].EndStopwatchTicks;
            for (var i = 1; i < timelineEntries.Count; i++)
            {
                var entry = timelineEntries[i];
                if (entry.StartStopwatchTicks < domainStart)
                {
                    domainStart = entry.StartStopwatchTicks;
                }

                if (entry.EndStopwatchTicks > maxEnd)
                {
                    maxEnd = entry.EndStopwatchTicks;
                }
            }

            domainEnd = Math.Max(domainStart + 1, maxEnd);
            markers = new TimelineMarker[timelineEntries.Count];

            for (var i = 0; i < timelineEntries.Count; i++)
            {
                var entry = timelineEntries[i];
                var durationTicks = entry.MaxEventDurationTicks;
                var severity = SlowThresholdTicks > 0 ? Math.Clamp(durationTicks / (SlowThresholdTicks * 3.0), 0.0, 1.0) : 0.0;
                if (durationTicks >= SlowThresholdTicks && severity < 0.35)
                {
                    severity = 0.35;
                }

                var hoverSummary = BuildMarkerHoverSummary(entry);
                markers[i] = new TimelineMarker(
                    EventCategoryPalette.GetLaneIndex(entry.Category),
                    entry.StartStopwatchTicks,
                    entry.EndStopwatchTicks,
                    severity,
                    entry.IsHandled,
                    entry,
                    hoverSummary);
            }
        }
        else
        {
            markers = [];
        }

        long originTicks;
        if (snapshot.Count > 0)
        {
            var minStartTicks = snapshot[0].StartStopwatchTicks;
            for (var i = 1; i < snapshot.Count; i++)
            {
                if (snapshot[i].StartStopwatchTicks < minStartTicks)
                {
                    minStartTicks = snapshot[i].StartStopwatchTicks;
                }
            }

            if (_epochOriginTicks is null || minStartTicks < _epochOriginTicks)
            {
                _epochOriginTicks = minStartTicks;
            }

            originTicks = _epochOriginTicks.Value;
        }
        else
        {
            _epochOriginTicks = null;
            originTicks = _session.EventRecorder.SessionStartStopwatchTicks;
        }

        _cachedTimelineEntries = timelineEntries;
        _cachedTimelineMarkers = markers;

        List<RecordedEventEntry> filteredEntries;
        if (activeRange is { } range)
        {
            filteredEntries = new List<RecordedEventEntry>(timelineEntries.Count);
            foreach (var entry in timelineEntries)
            {
                if (range.Contains(entry.StartStopwatchTicks, entry.EndStopwatchTicks))
                {
                    filteredEntries.Add(entry);
                }
            }
        }
        else
        {
            filteredEntries = timelineEntries;
        }

        SortFilteredEntries(filteredEntries);

        TimelineDomainStartTicks = domainStart;
        TimelineDomainEndTicks = domainEnd;
        if (ViewportRange is { } currentViewport &&
            (domainEnd <= domainStart || ClampViewportRange(currentViewport) is null))
        {
            ViewportRange = null;
        }

        TimelineMarkers = markers;

        SyncFilteredEventsIncremental(filteredEntries, originTicks);

        RaisePropertyChanged(nameof(HasAnyEvents));
        RaisePropertyChanged(nameof(TimeRangeLabel));
        RaisePropertyChanged(nameof(EmptyStateTitle));
        RaisePropertyChanged(nameof(EmptyStateDescription));
        ExportFilteredJsonlCommand.RaiseCanExecuteChanged();
        ExportFilteredTsvCommand.RaiseCanExecuteChanged();
        SaveFilteredEventsAsCommand.RaiseCanExecuteChanged();
        CopyFilteredForAiCommand.RaiseCanExecuteChanged();
        CopySelectionForAiCommand.RaiseCanExecuteChanged();
        RaiseRowCommandStates();
        UpdateTelemetrySummary();
    }

    private void RefilterTimeRangeOnly()
    {
        if (_refreshScheduler.IsPending || _cachedTimelineEntries is not { } timelineEntries || _cachedTimelineMarkers is null)
        {
            RefreshNow();
            return;
        }

        var originTicks = _epochOriginTicks ?? _session.EventRecorder.SessionStartStopwatchTicks;
        var activeRange = SelectedTimeRange;
        List<RecordedEventEntry> filteredEntries;
        if (activeRange is { } range)
        {
            filteredEntries = new List<RecordedEventEntry>(timelineEntries.Count);
            foreach (var entry in timelineEntries)
            {
                if (range.Contains(entry.StartStopwatchTicks, entry.EndStopwatchTicks))
                {
                    filteredEntries.Add(entry);
                }
            }
        }
        else
        {
            filteredEntries = [.. timelineEntries];
        }

        SortFilteredEntries(filteredEntries);
        SyncFilteredEventsIncremental(filteredEntries, originTicks);

        RaisePropertyChanged(nameof(HasAnyEvents));
        RaisePropertyChanged(nameof(TimeRangeLabel));
        RaisePropertyChanged(nameof(EmptyStateTitle));
        RaisePropertyChanged(nameof(EmptyStateDescription));
        ExportFilteredJsonlCommand.RaiseCanExecuteChanged();
        ExportFilteredTsvCommand.RaiseCanExecuteChanged();
        SaveFilteredEventsAsCommand.RaiseCanExecuteChanged();
        CopyFilteredForAiCommand.RaiseCanExecuteChanged();
        CopySelectionForAiCommand.RaiseCanExecuteChanged();
        RaiseRowCommandStates();
        UpdateTelemetrySummary();
    }

    private void SyncFilteredEventsIncremental(List<RecordedEventEntry> filteredEntries, long originTicks)
    {
        var previousSelectedId = SelectedEvent?.SequenceId;
        var forceRebuild = _filterVersion != _lastFilterVersion || _lastOriginTicks != originTicks;
        _lastFilterVersion = _filterVersion;

        if (filteredEntries.Count == 0)
        {
            if (FilteredEvents.Count > 0)
            {
                FilteredEvents.Clear();
            }

            _lastOriginTicks = originTicks;
            ClearSelectionIfNeeded();
            return;
        }

        if (IsDefaultSort && !forceRebuild && FilteredEvents.Count > 0 &&
            TrySyncFilteredEventsIncremental(filteredEntries, originTicks, previousSelectedId))
        {
            return;
        }

        _coalescedSequenceIds.Clear();

        // Full rebuild path (initial load, filter change, origin shift, or large ring jump).
        var rebuilt = new List<RecordedEventRowViewModel>(filteredEntries.Count);
        RecordedEventRowViewModel? restoredSelection = null;
        foreach (var entry in filteredEntries)
        {
            var row = new RecordedEventRowViewModel(entry, originTicks);
            rebuilt.Add(row);
            if (previousSelectedId is { } targetId && entry.SequenceId == targetId)
            {
                restoredSelection = row;
            }
        }

        FilteredEvents.ReplaceAll(rebuilt);

        _lastOriginTicks = originTicks;
        if (!ReferenceEquals(SelectedEvent, restoredSelection))
        {
            _isSyncingSelection = true;
            try
            {
                SelectedEvent = restoredSelection;
                SelectedTimelineMarkerTag = restoredSelection?.Entry;
            }
            finally
            {
                _isSyncingSelection = false;
            }
        }
    }

    private bool TrySyncFilteredEventsIncremental(
        List<RecordedEventEntry> filteredEntries,
        long originTicks,
        long? previousSelectedId)
    {
        const int MaxIncrementalEvictions = 64;

        var firstIncomingId = filteredEntries[0].SequenceId;
        // Causal ordering (StartStopwatchTicks) can place a higher SequenceId before a lower one,
        // so search for an exact match within the head-eviction window rather than comparing IDs monotonically.
        var maxSearch = Math.Min(MaxIncrementalEvictions, FilteredEvents.Count - 1);
        var removeCount = -1;
        for (var i = 0; i <= maxSearch; i++)
        {
            if (FilteredEvents[i].SequenceId == firstIncomingId)
            {
                removeCount = i;
                break;
            }
        }

        if (removeCount < 0)
        {
            return false;
        }

        var remainingCount = FilteredEvents.Count - removeCount;
        if (remainingCount > filteredEntries.Count)
        {
            return false;
        }

        for (var i = 0; i < remainingCount; i++)
        {
            if (FilteredEvents[removeCount + i].SequenceId != filteredEntries[i].SequenceId)
            {
                return false;
            }
        }

        FilteredEvents.RemoveFirst(removeCount);

        var existingCount = FilteredEvents.Count;
        if (existingCount > 0)
        {
            var tailRow = FilteredEvents[existingCount - 1];
            tailRow.RefreshFromEntry();
            if (ReferenceEquals(SelectedEvent, tailRow))
            {
                Waterfall.SetEntry(tailRow.Entry);
            }

            if (_coalescedSequenceIds.Count > 0)
            {
                for (var i = 0; i < existingCount - 1; i++)
                {
                    var row = FilteredEvents[i];
                    if (!_coalescedSequenceIds.Contains(row.SequenceId))
                    {
                        continue;
                    }

                    row.RefreshFromEntry();
                    if (ReferenceEquals(SelectedEvent, row))
                    {
                        Waterfall.SetEntry(row.Entry);
                    }
                }
            }
        }

        _coalescedSequenceIds.Clear();

        var addCount = filteredEntries.Count - existingCount;
        if (addCount > 0)
        {
            var addedRows = new List<RecordedEventRowViewModel>(addCount);
            for (var i = existingCount; i < filteredEntries.Count; i++)
            {
                addedRows.Add(new RecordedEventRowViewModel(filteredEntries[i], originTicks));
            }

            FilteredEvents.AddRange(addedRows);
        }

        _lastOriginTicks = originTicks;
        EnsureSelectionValid(previousSelectedId);
        return true;
    }

    private void ClearSelectionIfNeeded()
    {
        if (SelectedEvent is null && SelectedTimelineMarkerTag is null)
        {
            return;
        }

        _isSyncingSelection = true;
        try
        {
            SelectedEvent = null;
            SelectedTimelineMarkerTag = null;
        }
        finally
        {
            _isSyncingSelection = false;
        }
    }

    private void EnsureSelectionValid(long? previousSelectedId)
    {
        if (previousSelectedId is not { } targetId)
        {
            return;
        }

        if (SelectedEvent is { } current && current.SequenceId == targetId && FilteredEvents.Contains(current))
        {
            return;
        }

        RecordedEventRowViewModel? match = null;
        foreach (var row in FilteredEvents)
        {
            if (row.SequenceId == targetId)
            {
                match = row;
                break;
            }
        }

        _isSyncingSelection = true;
        try
        {
            SelectedEvent = match;
            SelectedTimelineMarkerTag = match?.Entry;
        }
        finally
        {
            _isSyncingSelection = false;
        }
    }

    protected override void OnActivated(CompositeDisposable activeDisposables)
    {
        activeDisposables.Add(Disposable.Create(_refreshScheduler.StopTimer));
        _session.EventRecorder.SyncRegisteredEvents();
        RefreshNow();
    }

    protected override void OnDisposing()
    {
        Waterfall.Dispose();
    }

    private bool MatchesNonTimeFilters(RecordedEventEntry entry, TrackedElementRef? pinnedTarget, object? pinnedObj)
    {
        if (!IsCategoryVisible(entry.Category))
        {
            return false;
        }

        if (HandledOnly && !entry.IsHandled)
        {
            return false;
        }

        if (UnhandledOnly && entry.IsHandled)
        {
            return false;
        }

        if (SlowOnly && entry.Duration.TotalMilliseconds < RecordedEventRowViewModel.SlowThresholdMs)
        {
            return false;
        }

        if (HideCoalescedHighFrequency && entry.IsCoalesced && EventClassification.IsHighFrequency(entry.RoutedEvent))
        {
            return false;
        }

        if (pinnedTarget is not null)
        {
            var matchesPinned = pinnedObj is not null ? entry.InvolvesTarget(pinnedObj) : MatchesPinnedRef(entry, pinnedTarget);
            if (!matchesPinned)
            {
                return false;
            }
        }

        if (Filter.HasActiveFilter)
        {
            var searchText =
                $"{entry.RoutedEvent.OwnerType.Name}.{entry.RoutedEvent.Name} {entry.Source?.LastKnownDescription} {entry.HandledBy?.LastKnownDescription} {entry.PayloadSummary}";
            if (!Filter.Matches(searchText))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsCategoryVisible(EventCategory category)
    {
        return category switch
        {
            EventCategory.Input => ShowInput,
            EventCategory.Focus => ShowFocus,
            EventCategory.Control => ShowControl,
            EventCategory.Layout => ShowLayout,
            EventCategory.Lifecycle => ShowLifecycle,
            _ => ShowOther,
        };
    }

    private static bool MatchesPinnedRef(RecordedEventEntry entry, TrackedElementRef target)
    {
        if (ReferenceEquals(entry.Source, target) || ReferenceEquals(entry.HandledBy, target))
        {
            return true;
        }

        foreach (var hop in entry.Hops)
        {
            if (ReferenceEquals(hop.Target, target))
            {
                return true;
            }
        }

        return false;
    }

    private FilterBatchScope BeginFilterBatch(bool forceRefresh = false)
    {
        _filterBatchDepth++;
        if (forceRefresh)
        {
            _batchNeedsRefresh = true;
        }

        return new FilterBatchScope(this);
    }

    private void EndFilterBatch()
    {
        if (_filterBatchDepth == 0)
        {
            return;
        }

        _filterBatchDepth--;
        if (_filterBatchDepth > 0)
        {
            return;
        }

        var rebuildLanes = _batchNeedsLanesRebuild;
        var notifyActiveFilter = _batchNeedsActiveFilterNotify;
        var refresh = _batchNeedsRefresh;
        _batchNeedsLanesRebuild = false;
        _batchNeedsActiveFilterNotify = false;
        _batchNeedsRefresh = false;

        if (rebuildLanes)
        {
            TimelineLanes = BuildTimelineLanes();
        }

        if (notifyActiveFilter)
        {
            RaisePropertyChanged(nameof(HasActiveFilterOptions));
        }

        if (refresh)
        {
            RefreshNow();
        }
    }

    private readonly struct FilterBatchScope(EventsViewModel owner) : IDisposable
    {
        public void Dispose() => owner.EndFilterBatch();
    }

    private void SetCategoryOption(ref bool backingField, bool value, [CallerMemberName] string? propertyName = null)
    {
        if (SetProperty(ref backingField, value, propertyName))
        {
            _filterVersion++;
            if (_filterBatchDepth > 0)
            {
                _batchNeedsLanesRebuild = true;
                _batchNeedsActiveFilterNotify = true;
                _batchNeedsRefresh = true;
            }
            else
            {
                TimelineLanes = BuildTimelineLanes();
                RaisePropertyChanged(nameof(HasActiveFilterOptions));
                RefreshNow();
            }
        }
    }

    private void SetFilterOption(ref bool backingField, bool value, [CallerMemberName] string? propertyName = null)
    {
        if (SetProperty(ref backingField, value, propertyName))
        {
            _filterVersion++;
            if (_filterBatchDepth > 0)
            {
                _batchNeedsActiveFilterNotify = true;
                _batchNeedsRefresh = true;
            }
            else
            {
                RaisePropertyChanged(nameof(HasActiveFilterOptions));
                RefreshNow();
            }
        }
    }

    private IReadOnlyList<TimelineLaneInfo> BuildTimelineLanes() =>
    [
        CreateLane(EventCategory.Input, ShowInput),
        CreateLane(EventCategory.Focus, ShowFocus),
        CreateLane(EventCategory.Control, ShowControl),
        CreateLane(EventCategory.Layout, ShowLayout),
        CreateLane(EventCategory.Lifecycle, ShowLifecycle),
        CreateLane(EventCategory.Other, ShowOther),
    ];

    private static TimelineLaneInfo CreateLane(EventCategory category, bool isEnabled) =>
        new(
            category.ToString(),
            EventCategoryPalette.GetShortLabel(category),
            EventCategoryPalette.GetColor(category),
            isEnabled,
            EventCategoryPalette.GetToolTip(category));

    private TimelineRange? ClampViewportRange(TimelineRange range)
    {
        var domainStart = TimelineDomainStartTicks;
        var domainEnd = TimelineDomainEndTicks;
        var domainSpan = domainEnd - domainStart;
        if (domainSpan <= 0)
        {
            return null;
        }

        var minZoomTicks = Math.Min(domainSpan, StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(1)));
        var min = Math.Clamp(range.MinTicks, domainStart, domainEnd);
        var max = Math.Clamp(range.MaxTicks, domainStart, domainEnd);
        var span = max - min;
        if (span < minZoomTicks)
        {
            var center = (min + max) / 2;
            min = Math.Max(domainStart, center - minZoomTicks / 2);
            max = Math.Min(domainEnd, min + minZoomTicks);
            min = Math.Max(domainStart, max - minZoomTicks);
            span = max - min;
        }

        return span >= domainSpan * 0.995 ? null : new TimelineRange(min, max);
    }

    private static string BuildMarkerHoverSummary(RecordedEventEntry entry)
    {
        var duration = EventCategoryPalette.FormatDuration(entry.Duration);
        var source = entry.Source?.LastKnownDescription;
        var summary = entry.IsCoalesced ?
            $"{entry.RoutedEvent.Name} ×{entry.RepeatCount}  peak {duration} (span {EventCategoryPalette.FormatDuration(entry.SpanDuration)})" :
            $"{entry.RoutedEvent.Name}  {duration}";
        return string.IsNullOrEmpty(source) ? summary : $"{summary}  {source}";
    }

    private void ApplySort(EventsSortColumn column, EventsSortDirection direction)
    {
        SortColumn = column;
        SortDirection = direction;
        if (!IsDefaultSort && IsAutoScrollEnabled)
        {
            IsAutoScrollEnabled = false;
        }

        _filterVersion++;
        RaisePropertyChanged(nameof(IsDefaultSort));
        RaisePropertyChanged(nameof(IsTimeSorted));
        RaisePropertyChanged(nameof(IsEventSorted));
        RaisePropertyChanged(nameof(IsSourceSorted));
        RaisePropertyChanged(nameof(IsHandledBySorted));
        RaisePropertyChanged(nameof(IsDurationSorted));
        RaisePropertyChanged(nameof(SortIconKind));
        ResetSortCommand.RaiseCanExecuteChanged();
        RefilterTimeRangeOnly();
    }

    private void SortFilteredEntries(List<RecordedEventEntry> entries)
    {
        if (entries.Count <= 1)
        {
            return;
        }

        var sortColumn = SortColumn;
        var isAscending = SortDirection == EventsSortDirection.Ascending;
        entries.Sort((a, b) => CompareEntries(a, b, sortColumn, isAscending));
    }

    private static int CompareEntries(
        RecordedEventEntry a,
        RecordedEventEntry b,
        EventsSortColumn sortColumn,
        bool isAscending)
    {
        int result;
        switch (sortColumn)
        {
            case EventsSortColumn.Time:
                result = a.StartStopwatchTicks.CompareTo(b.StartStopwatchTicks);
                if (result == 0)
                {
                    result = a.SequenceId.CompareTo(b.SequenceId);
                }

                return isAscending ? result : -result;

            case EventsSortColumn.Duration:
                result = a.Duration.Ticks.CompareTo(b.Duration.Ticks);
                if (result != 0)
                {
                    return isAscending ? result : -result;
                }

                result = b.StartStopwatchTicks.CompareTo(a.StartStopwatchTicks);
                return result != 0 ? result : b.SequenceId.CompareTo(a.SequenceId);

            case EventsSortColumn.Event:
                result = StringComparer.OrdinalIgnoreCase.Compare(a.RoutedEvent.Name, b.RoutedEvent.Name);
                if (result != 0)
                {
                    return isAscending ? result : -result;
                }

                return CompareCausalAscending(a, b);

            case EventsSortColumn.Source:
                return CompareOptionalText(
                    a.Source?.LastKnownDescription,
                    b.Source?.LastKnownDescription,
                    a,
                    b,
                    isAscending);

            case EventsSortColumn.HandledBy:
                return CompareOptionalText(
                    a.HandledBy?.LastKnownDescription,
                    b.HandledBy?.LastKnownDescription,
                    a,
                    b,
                    isAscending);

            default:
                return CompareCausalAscending(a, b);
        }
    }

    private static int CompareOptionalText(
        string? textA,
        string? textB,
        RecordedEventEntry a,
        RecordedEventEntry b,
        bool isAscending)
    {
        var hasA = !string.IsNullOrEmpty(textA);
        var hasB = !string.IsNullOrEmpty(textB);
        if (hasA != hasB)
        {
            // Keep non-empty values grouped above empty/unhandled rows regardless of sort direction.
            return hasA ? -1 : 1;
        }

        if (hasA)
        {
            var cmp = StringComparer.OrdinalIgnoreCase.Compare(textA, textB);
            if (cmp != 0)
            {
                return isAscending ? cmp : -cmp;
            }
        }

        return CompareCausalAscending(a, b);
    }

    private static int CompareCausalAscending(RecordedEventEntry a, RecordedEventEntry b)
    {
        var cmp = a.StartStopwatchTicks.CompareTo(b.StartStopwatchTicks);
        return cmp != 0 ? cmp : a.SequenceId.CompareTo(b.SequenceId);
    }

    private void SetColumnWidth(
        ref double backingField,
        double value,
        double defaultValue,
        double min,
        double max,
        Action<double> persistToSettings,
        [CallerMemberName] string? propertyName = null)
    {
        var clamped = value.FiniteClamp(defaultValue, min, max);
        if (Math.Abs(backingField - clamped) < 0.01)
        {
            return;
        }

        backingField = clamped;
        RaisePropertyChanged(propertyName);
        if (!_isSyncingSettings)
        {
            persistToSettings(clamped);
        }
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DevToolsSettingsService.TimelineWheelMode):
                RaisePropertyChanged(nameof(TimelineWheelMode));
                break;

            case nameof(DevToolsSettingsService.EventRecorderGroupDuplicates):
                RaisePropertyChanged(nameof(GroupDuplicates));
                break;

            case nameof(DevToolsSettingsService.EventRecorderCaptureFilter):
                RaisePropertyChanged(nameof(CaptureFilter));
                RaisePropertyChanged(nameof(HasActiveFilterOptions));
                break;

            case nameof(DevToolsSettingsService.EventTimeColumnWidth):
            case nameof(DevToolsSettingsService.EventNameColumnWidth):
            case nameof(DevToolsSettingsService.EventSourceColumnWidth):
            case nameof(DevToolsSettingsService.EventHandledByColumnWidth):
            case nameof(DevToolsSettingsService.EventDurationColumnWidth):
                if (_isSyncingSettings)
                {
                    return;
                }

                _isSyncingSettings = true;
                try
                {
                    TimeColumnWidth = _session.Settings.EventTimeColumnWidth;
                    EventColumnWidth = _session.Settings.EventNameColumnWidth;
                    SourceColumnWidth = _session.Settings.EventSourceColumnWidth;
                    HandledByColumnWidth = _session.Settings.EventHandledByColumnWidth;
                    DurationColumnWidth = _session.Settings.EventDurationColumnWidth;
                }
                finally
                {
                    _isSyncingSettings = false;
                }

                break;
        }
    }

    private void OnFilterChanged(object? sender, EventArgs e)
    {
        _filterVersion++;
        if (_filterBatchDepth > 0)
        {
            _batchNeedsRefresh = true;
        }
        else
        {
            RefreshNow();
        }
    }

    private void OnRecordingChanged(EventRecorderChangeKind kind, RecordedEventEntry? entry)
    {
        if (IsDisposed)
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnRecordingChanged(kind, entry));
            return;
        }

        if (kind == EventRecorderChangeKind.Cleared)
        {
            _epochOriginTicks = null;
            _cachedTimelineEntries = null;
            _cachedTimelineMarkers = null;
            _coalescedSequenceIds.Clear();
            using (BeginFilterBatch(forceRefresh: true))
            {
                SelectedTimeRange = null;
                ViewportRange = null;
            }

            return;
        }

        if (kind == EventRecorderChangeKind.Coalesced && entry is not null && IsViewActive)
        {
            _coalescedSequenceIds.Add(entry.SequenceId);
        }

        if (kind == EventRecorderChangeKind.StateChanged)
        {
            return;
        }

        _refreshScheduler.Request();
    }

    private void OnRecorderPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (IsDisposed ||
            e.PropertyName is not (
                nameof(EventFlightRecorderService.IsEnabled) or
                nameof(EventFlightRecorderService.IsPaused)))
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnRecorderPropertyChanged(sender, e));
            return;
        }

        if (e.PropertyName == nameof(EventFlightRecorderService.IsEnabled))
        {
            RaisePropertyChanged(nameof(IsRecorderEnabled));
            RaisePropertyChanged(nameof(IsActivelyRecording));
            RaisePropertyChanged(nameof(PauseToolTip));
            RaisePropertyChanged(nameof(EmptyStateTitle));
            RaisePropertyChanged(nameof(EmptyStateDescription));
        }
        else if (e.PropertyName == nameof(EventFlightRecorderService.IsPaused))
        {
            RaisePropertyChanged(nameof(IsPaused));
            RaisePropertyChanged(nameof(IsActivelyRecording));
            RaisePropertyChanged(nameof(PauseToolTip));
        }
    }

    private void UpdateTelemetrySummary()
    {
        var total = _session.EventRecorder.Count;
        var filtered = FilteredEvents.Count;
        var memText = Humanizer.HumanizeBytes(_session.EventRecorder.EstimatedBytes);
        TelemetrySummaryText = filtered == total ?
            $"{total.ToString("N0", CultureInfo.InvariantCulture)} events, {memText}" :
            $"{filtered.ToString("N0", CultureInfo.InvariantCulture)} / {total.ToString("N0", CultureInfo.InvariantCulture)} events, {memText}";
    }

    private void RaiseRowCommandStates()
    {
        LocateRowSourceCommand.RaiseCanExecuteChanged();
        LocateRowHandlerCommand.RaiseCanExecuteChanged();
        FilterByRowEventCommand.RaiseCanExecuteChanged();
        FilterByRowSourceCommand.RaiseCanExecuteChanged();
        IgnoreRowEventAtSourceCommand.RaiseCanExecuteChanged();
        CopyRowForAiCommand.RaiseCanExecuteChanged();
    }

    private void LocateRowSource()
    {
        if (SelectedEvent?.Entry.Source?.TryGetTarget() is { } target)
        {
            _locateElementAction(target);
        }
    }

    private void LocateRowHandler()
    {
        if (SelectedEvent?.Entry.HandledBy?.TryGetTarget() is { } target)
        {
            _locateElementAction(target);
        }
    }

    private void FilterByRowEvent()
    {
        if (SelectedEvent is { } row)
        {
            Filter.FilterText = row.EventName;
        }
    }

    private void FilterByRowSource()
    {
        if (SelectedEvent?.Entry.Source is { } source)
        {
            PinnedTargetFilter = source;
        }
    }

    private void IgnoreRowEventAtSource()
    {
        if (SelectedEvent is { } row)
        {
            IgnoreEntryEventAtSource(row.Entry);
        }
    }

    private void CopyRowForAi()
    {
        if (SelectedEvent is { } row)
        {
            CopyEntryForAi(row.Entry);
        }
    }

    private void CopySelectionForAi()
    {
        if (!HasTimeRange)
        {
            return;
        }

        CopyFilteredForAi();
    }

    private void ExportFilteredFile(DiagnosticExportFormat format, bool useFilePicker)
    {
        if (FilteredEvents.Count == 0)
        {
            return;
        }

        var entries = FilteredEvents.Select(static r => r.Entry).ToArray();
        ExportFilteredFileAsync(entries, format, useFilePicker).Detach("Failed to export routed events file.");
    }

    private async Task ExportFilteredFileAsync(
        RecordedEventEntry[] entries,
        DiagnosticExportFormat format,
        bool useFilePicker)
    {
        var result = await _session.AiExportService.ExportEventsFileAsync(entries, format, useFilePicker);
        if (result is null || IsDisposed)
        {
            return;
        }

        await CopyFeedback.CopyFileExportPathAsync(_clipboardProvider(), result, "Failed to copy exported events file path.");
    }

    private void CopyFilteredForAi()
    {
        if (FilteredEvents.Count == 0 || _clipboardProvider() is not { } clipboard)
        {
            return;
        }

        var entries = FilteredEvents.Select(static r => r.Entry).ToArray();
        var result = _session.AiExportService.ExportEventTrace(entries, BuildExportScopeDescription());
        CopyFeedback.CopyAiResultAsync(clipboard, result, "Failed to copy filtered event trace.").Detach();
    }

    private string BuildExportScopeDescription()
    {
        var parts = new List<string>(6);
        if (HasPinnedTarget)
        {
            parts.Add($"Target: {PinnedTargetLabel}");
        }

        if (HasTimeRange)
        {
            parts.Add($"Range: {TimeRangeLabel}");
        }

        var disabledCategories = new List<string>(6);
        if (!ShowInput) disabledCategories.Add("Input");
        if (!ShowFocus) disabledCategories.Add("Focus");
        if (!ShowControl) disabledCategories.Add("Control");
        if (!ShowLayout) disabledCategories.Add("Layout");
        if (!ShowLifecycle) disabledCategories.Add("Lifecycle");
        if (!ShowOther) disabledCategories.Add("Other");
        if (disabledCategories.Count > 0)
        {
            parts.Add($"Hidden: {string.Join(", ", disabledCategories)}");
        }

        if (HandledOnly)
        {
            parts.Add("Handled only");
        }
        else if (UnhandledOnly)
        {
            parts.Add("Unhandled only");
        }

        if (SlowOnly)
        {
            parts.Add("Slow only");
        }

        if (HideCoalescedHighFrequency)
        {
            parts.Add("Hide coalesced");
        }

        if (Filter.HasActiveFilter)
        {
            parts.Add($"Filter: {Filter.FilterText}");
        }

        return parts.Count > 0 ? string.Join("; ", parts) : "Global";
    }

    private static string FormatRangeMs(double ms)
    {
        return Humanizer.HumanizeOffset(TimeSpan.FromMilliseconds(ms), compact: true);
    }
}
