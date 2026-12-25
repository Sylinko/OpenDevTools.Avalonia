using Avalonia.Input.Platform;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.AiExport;
using OpenDevTools.Avalonia.Services.Events;
using OpenDevTools.Avalonia.Views.Events;

namespace OpenDevTools.Avalonia.Views.Elements;

internal sealed record ElementEventsFilterState(
    EventTargetScope Scope,
    FilterMatcherState TextFilter
)
{
    public static ElementEventsFilterState Default { get; } = new(
        EventTargetScope.AllOnRoute,
        FilterMatcherState.Default);
}

internal sealed class ElementEventsViewModel : ActivatableViewModel
{
    private static readonly TimeSpan RefreshThrottleInterval = TimeSpan.FromMilliseconds(80);

    private readonly object _target;
    private readonly DevToolsSession _session;
    private readonly Func<IClipboard?> _clipboardProvider;
    private readonly LiveRefreshScheduler _refreshScheduler;

    private EventTargetScope _scope;
    private long? _epochOriginTicks;
    private long _lastOriginTicks;
    private int _lastFilterVersion;
    private int _filterVersion;

    public ElementEventsViewModel(
        object target,
        DevToolsSession session,
        Func<IClipboard?> clipboardProvider,
        Action<object> locateElementAction,
        Action<object>? openInGlobalEventsAction,
        ElementEventsFilterState? initialFilterState = null,
        bool isInitiallyActive = true)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _clipboardProvider = clipboardProvider ?? throw new ArgumentNullException(nameof(clipboardProvider));

        var state = initialFilterState ?? ElementEventsFilterState.Default;
        _scope = state.Scope;

        Filter = new FilterMatcher();
        Filter.ApplyState(state.TextFilter, notify: false);
        Filter.FilterChanged += OnFilterChanged;
        LifetimeDisposables.Add(Disposable.Create(() => Filter.FilterChanged -= OnFilterChanged));

        Waterfall = new EventWaterfallViewModel(
            _session.SourceLocator,
            _session.SourceNavigationService,
            _clipboardProvider,
            locateElementAction,
            _session.AiExportService);

        _refreshScheduler = new LiveRefreshScheduler(
            RefreshNow,
            _session.RefreshHold,
            RefreshThrottleInterval,
            priority: DispatcherPriority.Background,
            canRefresh: () => IsViewActive && !IsDisposed);
        LifetimeDisposables.Add(_refreshScheduler);

        LifetimeDisposables.Add(CopyFeedback);

        OpenInGlobalEventsCommand = new RelayCommand(
            () => openInGlobalEventsAction?.Invoke(_target),
            () => openInGlobalEventsAction is not null);
        ExportFilteredJsonlCommand = new RelayCommand(() => ExportFilteredFile(DiagnosticExportFormat.Jsonl), () => Events.Count > 0);
        ExportFilteredTsvCommand = new RelayCommand(() => ExportFilteredFile(DiagnosticExportFormat.Tsv), () => Events.Count > 0);
        CopyFilteredForAiCommand = new RelayCommand(CopyFilteredForAi, () => Events.Count > 0);
        AiActions =
        [
            new AiCopyMenuAction("Export TSV & Copy Path", DevIconKind.Download, () => ExportFilteredFile(DiagnosticExportFormat.Tsv), () => Events.Count > 0, Hint: "TSV"),
            new AiCopyMenuAction("Copy Summary (Markdown)", DevIconKind.Copy, CopyFilteredForAi, () => Events.Count > 0, IsSeparatorBefore: true, Hint: "MD"),
        ];
        ToggleAutoScrollCommand = new RelayCommand(() => IsAutoScrollEnabled = !IsAutoScrollEnabled);

        _session.EventRecorder.RecordingChanged += OnRecordingChanged;
        LifetimeDisposables.Add(Disposable.Create(() => _session.EventRecorder.RecordingChanged -= OnRecordingChanged));

        if (isInitiallyActive)
        {
            IsViewActive = true;
        }
    }

    public FilterMatcher Filter { get; }

    public EventWaterfallViewModel Waterfall { get; }

    public EventTargetScope Scope
    {
        get => _scope;
        set
        {
            if (SetProperty(ref _scope, value))
            {
                _epochOriginTicks = null;
                _filterVersion++;
                RefreshNow();
            }
        }
    }

    public BulkObservableCollection<RecordedEventRowViewModel> Events { get; } = [];

    public RecordedEventRowViewModel? SelectedEvent
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                Waterfall.SetEntry(value?.Entry);
            }
        }
    }

    public bool HasEvents => Events.Count > 0;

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

    public string SummaryText
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    public string EmptyHintText => !_session.EventRecorder.IsEnabled ?
        "Event capture is disabled. Enable capture in the Events toolbar or Settings to record events." :
        Scope switch
        {
            EventTargetScope.SourceOnly => "No events originated directly on this element yet.",
            EventTargetScope.HandledHere => "No events were marked handled by this element yet.",
            _ => "No recorded events have routed through this element yet.",
        };

    public CopyFeedbackState CopyFeedback { get; } = new("Export", defaultIconKind: DevIconKind.Download);

    public RelayCommand ExportFilteredJsonlCommand { get; }

    public RelayCommand ExportFilteredTsvCommand { get; }

    public DevToolsSettingsService Settings => _session.Settings;

    public IReadOnlyList<AiCopyMenuAction> AiActions { get; }

    public RelayCommand OpenInGlobalEventsCommand { get; }

    public RelayCommand CopyFilteredForAiCommand { get; }

    public RelayCommand ToggleAutoScrollCommand { get; }

    public ElementEventsFilterState CaptureFilterState()
    {
        return new ElementEventsFilterState(Scope, Filter.CaptureState());
    }

    public void RefreshNow()
    {
        _refreshScheduler.CancelPending();
        var entries = _session.EventRecorder.GetEntriesForTarget(_target, Scope);
        long originTicks;
        if (entries.Count > 0)
        {
            var minStartTicks = entries[0].StartStopwatchTicks;
            for (var i = 1; i < entries.Count; i++)
            {
                if (entries[i].StartStopwatchTicks < minStartTicks)
                {
                    minStartTicks = entries[i].StartStopwatchTicks;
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

        var filteredEntries = new List<RecordedEventEntry>(entries.Count);
        foreach (var entry in entries)
        {
            if (Filter.HasActiveFilter)
            {
                var searchText =
                    $"{entry.RoutedEvent.OwnerType.Name}.{entry.RoutedEvent.Name} {entry.Source?.LastKnownDescription} {entry.HandledBy?.LastKnownDescription} {entry.PayloadSummary}";
                if (!Filter.Matches(searchText))
                {
                    continue;
                }
            }

            filteredEntries.Add(entry);
        }

        SyncEventsIncremental(filteredEntries, originTicks);
        SummaryText = $"{Events.Count.ToString("N0", CultureInfo.InvariantCulture)} events";

        RaisePropertyChanged(nameof(HasEvents));
        RaisePropertyChanged(nameof(EmptyHintText));
        ExportFilteredJsonlCommand.RaiseCanExecuteChanged();
        ExportFilteredTsvCommand.RaiseCanExecuteChanged();
        CopyFilteredForAiCommand.RaiseCanExecuteChanged();
    }

    private void SyncEventsIncremental(List<RecordedEventEntry> filteredEntries, long originTicks)
    {
        var previousSelectedId = SelectedEvent?.SequenceId;
        var forceRebuild = _filterVersion != _lastFilterVersion || _lastOriginTicks != originTicks;
        _lastFilterVersion = _filterVersion;

        if (filteredEntries.Count == 0)
        {
            if (Events.Count > 0)
            {
                Events.Clear();
            }

            _lastOriginTicks = originTicks;
            if (SelectedEvent is not null)
            {
                SelectedEvent = null;
            }

            return;
        }

        if (!forceRebuild && Events.Count > 0 &&
            TrySyncEventsIncremental(filteredEntries, originTicks, previousSelectedId))
        {
            return;
        }

        var rebuilt = new List<RecordedEventRowViewModel>(filteredEntries.Count);
        RecordedEventRowViewModel? restoredSelection = null;
        foreach (var entry in filteredEntries)
        {
            var row = CreateRow(entry, originTicks);
            rebuilt.Add(row);
            if (previousSelectedId is { } targetId && entry.SequenceId == targetId)
            {
                restoredSelection = row;
            }
        }

        Events.ReplaceAll(rebuilt);

        _lastOriginTicks = originTicks;
        if (!ReferenceEquals(SelectedEvent, restoredSelection))
        {
            SelectedEvent = restoredSelection;
        }
    }

    private bool TrySyncEventsIncremental(
        List<RecordedEventEntry> filteredEntries,
        long originTicks,
        long? previousSelectedId)
    {
        const int MaxIncrementalEvictions = 64;

        var firstIncomingId = filteredEntries[0].SequenceId;
        var removeCount = 0;
        while (removeCount < Events.Count && Events[removeCount].SequenceId < firstIncomingId)
        {
            removeCount++;
        }

        if (removeCount > MaxIncrementalEvictions ||
            removeCount < Events.Count && Events[removeCount].SequenceId != firstIncomingId)
        {
            return false;
        }

        var remainingCount = Events.Count - removeCount;
        if (remainingCount > filteredEntries.Count)
        {
            return false;
        }

        for (var i = 0; i < remainingCount; i++)
        {
            if (Events[removeCount + i].SequenceId != filteredEntries[i].SequenceId)
            {
                return false;
            }
        }

        Events.RemoveFirst(removeCount);

        var existingCount = Events.Count;
        if (existingCount > 0)
        {
            var tailRow = Events[existingCount - 1];
            tailRow.RefreshFromEntry();
            if (ReferenceEquals(SelectedEvent, tailRow))
            {
                Waterfall.SetEntry(tailRow.Entry);
            }
        }

        var addCount = filteredEntries.Count - existingCount;
        if (addCount > 0)
        {
            var addedRows = new List<RecordedEventRowViewModel>(addCount);
            for (var i = existingCount; i < filteredEntries.Count; i++)
            {
                addedRows.Add(CreateRow(filteredEntries[i], originTicks));
            }

            Events.AddRange(addedRows);
        }

        _lastOriginTicks = originTicks;
        if (previousSelectedId is { } id && (SelectedEvent is null || !Events.Contains(SelectedEvent)))
        {
            SelectedEvent = Events.FirstOrDefault(r => r.SequenceId == id);
        }

        return true;
    }

    private RecordedEventRowViewModel CreateRow(RecordedEventEntry entry, long originTicks)
    {
        var role = entry.HandledBy?.Matches(_target) == true ? "Handled"
            : entry.Source?.Matches(_target) == true ? "Source"
            : "Route";
        return new RecordedEventRowViewModel(entry, originTicks, role);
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

    private void OnFilterChanged(object? sender, EventArgs e)
    {
        _filterVersion++;
        RefreshNow();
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
            RefreshNow();
            return;
        }

        if (kind == EventRecorderChangeKind.StateChanged)
        {
            RaisePropertyChanged(nameof(EmptyHintText));
            return;
        }

        _refreshScheduler.Request();
    }

    private void ExportFilteredFile(DiagnosticExportFormat format)
    {
        if (Events.Count == 0)
        {
            return;
        }

        var entries = Events.Select(static r => r.Entry).ToArray();
        ExportFilteredFileAsync(entries, format).Detach("Failed to export element events file.");
    }

    private async Task ExportFilteredFileAsync(RecordedEventEntry[] entries, DiagnosticExportFormat format)
    {
        var result = await _session.AiExportService.ExportEventsFileAsync(entries, format);
        if (result is null || IsDisposed)
        {
            return;
        }

        await CopyFeedback.CopyFileExportPathAsync(_clipboardProvider(), result, "Failed to copy exported element events path.");
    }

    private void CopyFilteredForAi()
    {
        if (Events.Count == 0 || _clipboardProvider() is not { } clipboard)
        {
            return;
        }

        var tracked = TrackedElementRef.GetOrCreate(_target);
        var entries = Events.Select(static r => r.Entry).ToArray();
        var scope = Filter.HasActiveFilter
            ? $"{tracked.DisplayNameWithLiveness} ({Scope}; Filter: {Filter.FilterText})"
            : $"{tracked.DisplayNameWithLiveness} ({Scope})";
        var result = _session.AiExportService.ExportEventTrace(entries, scope);
        CopyFeedback.CopyAiResultAsync(clipboard, result, "Failed to copy element events trace.").Detach();
    }
}
