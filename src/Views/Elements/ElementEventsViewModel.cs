using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.Events;
using OpenDevTools.Avalonia.Views.Events;

namespace OpenDevTools.Avalonia.Views.Elements;

internal sealed record ElementEventsFilterState(
    EventTargetScope Scope,
    FilterMatcherState TextFilter)
{
    public static ElementEventsFilterState Default { get; } = new(
        EventTargetScope.AllOnRoute,
        FilterMatcherState.Default);
}

internal sealed class ElementEventsViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan RefreshThrottleInterval = TimeSpan.FromMilliseconds(80);

    private readonly object _target;
    private readonly DevToolsSession _session;
    private readonly Func<IClipboard?> _clipboardProvider;
    private readonly Action<object>? _openInGlobalEventsAction;
    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _copiedResetTimer;
    private readonly CompositeDisposable _subscriptions = new();

    private EventTargetScope _scope = EventTargetScope.AllOnRoute;
    private bool _isTabActive;
    private bool _isRefreshPending;
    private bool _isDisposed;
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
        _openInGlobalEventsAction = openInGlobalEventsAction;

        var state = initialFilterState ?? ElementEventsFilterState.Default;
        _scope = state.Scope;

        Filter = new FilterMatcher();
        Filter.ApplyState(state.TextFilter, notify: false);
        Filter.FilterChanged += OnFilterChanged;
        _subscriptions.Add(new ActionDisposable(() => Filter.FilterChanged -= OnFilterChanged));

        Waterfall = new EventWaterfallViewModel(
            _session.SourceLocator,
            _session.SourceNavigationService,
            _clipboardProvider,
            locateElementAction);

        _refreshTimer = new DispatcherTimer { Interval = RefreshThrottleInterval };
        _refreshTimer.Tick += (_, _) =>
        {
            _refreshTimer.Stop();
            if (_isRefreshPending && _isTabActive && !_isDisposed)
            {
                RefreshNow();
            }
        };

        _copiedResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _copiedResetTimer.Tick += (_, _) =>
        {
            _copiedResetTimer.Stop();
            IsCopied = false;
        };

        OpenInGlobalEventsCommand = new RelayCommand(
            () => _openInGlobalEventsAction?.Invoke(_target),
            () => _openInGlobalEventsAction is not null);
        CopyFilteredForAiCommand = new RelayCommand(CopyFilteredForAi, () => Events.Count > 0);
        ClearAllEventsCommand = new RelayCommand(() => _session.EventRecorder.Clear());

        _session.EventRecorder.RecordingChanged += OnRecordingChanged;
        _subscriptions.Add(new ActionDisposable(() => _session.EventRecorder.RecordingChanged -= OnRecordingChanged));

        _isTabActive = isInitiallyActive;
        if (isInitiallyActive)
        {
            RefreshNow();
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
                _filterVersion++;
                RefreshNow();
            }
        }
    }

    public bool IsTabActive
    {
        get => _isTabActive;
        set
        {
            if (SetProperty(ref _isTabActive, value) && value)
            {
                _session.EventRecorder.SyncRegisteredEvents();
                RefreshNow();
            }
            else if (!value)
            {
                _refreshTimer.Stop();
            }
        }
    }

    public ObservableCollection<RecordedEventRowViewModel> Events { get; } = [];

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

    public string SummaryText
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    public string EmptyHintText => _session.EventRecorder.Mode == EventRecorderMode.Off
        ? "Event recorder is Off. Enable Smart or All mode in the Events tab or Settings to record events."
        : Scope switch
        {
            EventTargetScope.SourceOnly => "No events originated directly on this element yet.",
            EventTargetScope.HandledHere => "No events were marked handled by this element yet.",
            _ => "No recorded events have routed through this element yet.",
        };

    public bool IsCopied
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(CopyButtonLabel));
                RaisePropertyChanged(nameof(CopyButtonIconKind));
            }
        }
    }

    public string CopyButtonLabel => IsCopied ? "Copied" : "Copy";

    public DevIconKind CopyButtonIconKind => IsCopied ? DevIconKind.Check : DevIconKind.Copy;

    public RelayCommand OpenInGlobalEventsCommand { get; }

    public RelayCommand CopyFilteredForAiCommand { get; }

    public ICommand ClearAllEventsCommand { get; }

    public ElementEventsFilterState CaptureFilterState()
    {
        return new ElementEventsFilterState(Scope, Filter.CaptureState());
    }

    public void RefreshNow()
    {
        _isRefreshPending = false;
        var entries = _session.EventRecorder.GetEntriesForTarget(_target, Scope);
        long originTicks;
        if (entries.Count > 0)
        {
            if (_epochOriginTicks is { } lockedOrigin)
            {
                originTicks = lockedOrigin;
            }
            else
            {
                originTicks = entries[0].StartStopwatchTicks;
                _epochOriginTicks = originTicks;
            }
        }
        else
        {
            _epochOriginTicks = null;
            originTicks = _session.EventRecorder.SessionStartStopwatchTicks;
        }

        var filteredEntries = new List<RecordedEventEntry>(entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (Filter.HasActiveFilter)
            {
                var searchText = $"{entry.RoutedEvent.OwnerType.Name}.{entry.RoutedEvent.Name} {entry.Source?.LastKnownDescription} {entry.HandledBy?.LastKnownDescription} {entry.PayloadSummary}";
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
        CopyFilteredForAiCommand.RaiseCanExecuteChanged();
    }

    private void SyncEventsIncremental(IReadOnlyList<RecordedEventEntry> filteredEntries, long originTicks)
    {
        const int MaxIncrementalEvictions = 64;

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

        var canSyncIncrementally = !forceRebuild && Events.Count > 0;
        if (canSyncIncrementally)
        {
            var firstIncomingId = filteredEntries[0].SequenceId;
            var removeCount = 0;
            while (removeCount < Events.Count && Events[removeCount].SequenceId < firstIncomingId)
            {
                removeCount++;
            }

            if (removeCount > MaxIncrementalEvictions ||
                (removeCount < Events.Count && Events[removeCount].SequenceId != firstIncomingId))
            {
                canSyncIncrementally = false;
            }
            else
            {
                for (var i = 0; i < removeCount; i++)
                {
                    Events.RemoveAt(0);
                }

                if (Events.Count > filteredEntries.Count)
                {
                    canSyncIncrementally = false;
                }
                else
                {
                    var existingCount = Events.Count;
                    for (var i = 0; i < existingCount; i++)
                    {
                        if (Events[i].SequenceId != filteredEntries[i].SequenceId)
                        {
                            canSyncIncrementally = false;
                            break;
                        }
                    }

                    if (canSyncIncrementally)
                    {
                        if ((removeCount & 1) == 1)
                        {
                            for (var i = 0; i < existingCount; i++)
                            {
                                Events[i].IsAlternateRow = (i & 1) == 1;
                            }
                        }

                        if (existingCount > 0)
                        {
                            var tailRow = Events[existingCount - 1];
                            tailRow.RefreshFromEntry();
                            if (ReferenceEquals(SelectedEvent, tailRow))
                            {
                                Waterfall.SetEntry(tailRow.Entry);
                            }
                        }

                        for (var i = existingCount; i < filteredEntries.Count; i++)
                        {
                            var row = CreateRow(filteredEntries[i], originTicks);
                            row.IsAlternateRow = (i & 1) == 1;
                            Events.Add(row);
                        }

                        _lastOriginTicks = originTicks;
                        if (previousSelectedId is { } id && (SelectedEvent is null || !Events.Contains(SelectedEvent)))
                        {
                            SelectedEvent = Events.FirstOrDefault(r => r.SequenceId == id);
                        }

                        return;
                    }
                }
            }
        }

        Events.Clear();
        RecordedEventRowViewModel? restoredSelection = null;
        for (var i = 0; i < filteredEntries.Count; i++)
        {
            var entry = filteredEntries[i];
            var row = CreateRow(entry, originTicks);
            row.IsAlternateRow = (i & 1) == 1;
            Events.Add(row);
            if (previousSelectedId is { } targetId && entry.SequenceId == targetId)
            {
                restoredSelection = row;
            }
        }

        _lastOriginTicks = originTicks;
        if (!ReferenceEquals(SelectedEvent, restoredSelection))
        {
            SelectedEvent = restoredSelection;
        }
    }

    private RecordedEventRowViewModel CreateRow(RecordedEventEntry entry, long originTicks)
    {
        var role = entry.HandledBy?.Matches(_target) == true
            ? "Handled"
            : entry.Source?.Matches(_target) == true
                ? "Source"
                : "Route";
        return new RecordedEventRowViewModel(entry, originTicks, role);
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _refreshTimer.Stop();
        _copiedResetTimer.Stop();
        Waterfall.Dispose();
        _subscriptions.Dispose();
    }

    private void OnFilterChanged(object? sender, EventArgs e)
    {
        _filterVersion++;
        RefreshNow();
    }

    private void OnRecordingChanged(EventRecorderChangeKind kind, RecordedEventEntry? entry)
    {
        if (_isDisposed)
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

        _isRefreshPending = true;
        if (_isTabActive && !_refreshTimer.IsEnabled)
        {
            _refreshTimer.Start();
        }
    }

    private void CopyFilteredForAi()
    {
        if (Events.Count == 0 || _clipboardProvider() is not { } clipboard)
        {
            return;
        }

        var tracked = TrackedElementRef.GetOrCreate(_target);
        var entries = Events.Select(static r => r.Entry).ToArray();
        var markdown = EventTraceExporter.ExportTraceForAi(
            entries,
            _session.SourceLocator,
            $"{tracked.DisplayNameWithLiveness} ({Scope})");
        clipboard.SetTextAsync(markdown).Detach("Failed to copy element events trace.");

        IsCopied = true;
        _copiedResetTimer.Stop();
        _copiedResetTimer.Start();
    }
}
