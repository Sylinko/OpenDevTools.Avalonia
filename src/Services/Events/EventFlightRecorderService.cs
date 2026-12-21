using System.Diagnostics;
using Avalonia.Interactivity;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Internals;

namespace OpenDevTools.Avalonia.Services.Events;

internal sealed class EventFlightRecorderService : ObservableObject, IDisposable
{
    private const int StaleInFlightPruneThreshold = 16;
    private static readonly long StaleInFlightMaxTicks = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromSeconds(5));

    private readonly DevToolsSettingsService _settings;
    private readonly EventRecorderOptions _options;
    private readonly DevToolsRootRegistry? _rootRegistry;
    private readonly object _syncLock = new();
    private readonly HashSet<RoutedEvent> _subscribedEvents = [];
    private readonly List<IDisposable> _eventSubscriptions = [];
    private readonly List<InFlightEvent> _inFlight = [];

    private RecordedEventEntry?[] _ring;
    private int _head;
    private int _count;
    private long _nextSequenceId = 1;
    private long _estimatedBytes;
    private long _totalRecordedCount;
    private long _droppedCount;
    private long _lastPruneTicks;
    private bool _isPaused;
    private bool _isDevToolsWindowOpen;
    private bool _isDisposed;
    private bool _isSubscribed;
    private RoutedEventArgs? _lastIgnoredArgs;

    public EventFlightRecorderService(
        DevToolsSettingsService settings,
        EventRecorderOptions options,
        DevToolsRootRegistry? rootRegistry = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _rootRegistry = rootRegistry;

        SessionStartStopwatchTicks = Stopwatch.GetTimestamp();
        _ring = new RecordedEventEntry?[Math.Max(1, _settings.EventRecorderMaxCount)];

        _settings.PropertyChanged += OnSettingsPropertyChanged;
        if (_rootRegistry is not null)
        {
            _rootRegistry.RootsChanged += OnRootsChanged;
        }

        UpdateSubscriptionState();
    }

    public long SessionStartStopwatchTicks { get; }

    public EventRecorderMode Mode
    {
        get => _settings.EventRecorderMode;
        set => _settings.EventRecorderMode = value;
    }

    public bool IsPaused
    {
        get => _isPaused;
        set
        {
            if (SetProperty(ref _isPaused, value))
            {
                RaisePropertyChanged(nameof(IsActivelyRecording));
                RecordingChanged?.Invoke(EventRecorderChangeKind.StateChanged, null);
            }
        }
    }

    public bool IsDevToolsWindowOpen => _isDevToolsWindowOpen;

    public bool ShouldSubscribe => !_isDisposed && Mode != EventRecorderMode.Off && (_options.RecordOnAttach || _isDevToolsWindowOpen);

    public bool IsActivelyRecording => ShouldSubscribe && !IsPaused;

    public int Count
    {
        get
        {
            lock (_syncLock)
            {
                return _count;
            }
        }
    }

    public long EstimatedBytes
    {
        get
        {
            lock (_syncLock)
            {
                return _estimatedBytes;
            }
        }
    }

    public long TotalRecordedCount
    {
        get
        {
            lock (_syncLock)
            {
                return _totalRecordedCount;
            }
        }
    }

    public long DroppedCount
    {
        get
        {
            lock (_syncLock)
            {
                return _droppedCount;
            }
        }
    }

    public int SubscribedEventCount
    {
        get
        {
            lock (_syncLock)
            {
                return _subscribedEvents.Count;
            }
        }
    }

    public event Action<EventRecorderChangeKind, RecordedEventEntry?>? RecordingChanged;

    public void Pause()
    {
        IsPaused = true;
    }

    public void Resume()
    {
        IsPaused = false;
    }

    public void SetDevToolsWindowOpen(bool isOpen)
    {
        if (_isDevToolsWindowOpen == isOpen)
        {
            return;
        }

        _isDevToolsWindowOpen = isOpen;
        UpdateSubscriptionState();
        RaisePropertyChanged(nameof(IsDevToolsWindowOpen));
        RaisePropertyChanged(nameof(ShouldSubscribe));
        RaisePropertyChanged(nameof(IsActivelyRecording));
        RecordingChanged?.Invoke(EventRecorderChangeKind.StateChanged, null);
    }

    public void Clear()
    {
        lock (_syncLock)
        {
            Array.Clear(_ring);
            _head = 0;
            _count = 0;
            _estimatedBytes = 0;
            _droppedCount = 0;
            _inFlight.Clear();
            _lastIgnoredArgs = null;
        }

        RaiseTelemetryChanged();
        RecordingChanged?.Invoke(EventRecorderChangeKind.Cleared, null);
    }

    public void SyncRegisteredEvents()
    {
        if (!ShouldSubscribe)
        {
            return;
        }

        RoutedEvent[] snapshot;
        try
        {
            snapshot = RoutedEventRegistry.Instance.GetAllRegistered().ToArray();
        }
        catch (InvalidOperationException)
        {
            try
            {
                snapshot = RoutedEventRegistry.Instance.GetAllRegistered().ToArray();
            }
            catch (InvalidOperationException)
            {
                return;
            }
        }

        foreach (var evt in snapshot)
        {
            EnsureEventSubscribed(evt);
        }
    }

    public void EnsureEventSubscribed(RoutedEvent routedEvent)
    {
        if (!ShouldSubscribe)
        {
            return;
        }

        lock (_syncLock)
        {
            if (!_isSubscribed || !_subscribedEvents.Add(routedEvent))
            {
                return;
            }

            var raisedSub = routedEvent.Raised.Subscribe(args => OnEventRaised(routedEvent, args.Item1, args.Item2));
            var finishedSub = routedEvent.RouteFinished.Subscribe(e => OnRouteFinished(routedEvent, e));
            _eventSubscriptions.Add(raisedSub);
            _eventSubscriptions.Add(finishedSub);
        }
    }

    public IReadOnlyList<RecordedEventEntry> GetSnapshot()
    {
        lock (_syncLock)
        {
            if (_count == 0)
            {
                return [];
            }

            var result = new RecordedEventEntry[_count];
            var capacity = _ring.Length;
            var oldestIndex = (_head - _count + capacity) % capacity;

            for (var i = 0; i < _count; i++)
            {
                if (_ring[(oldestIndex + i) % capacity] is { } entry)
                {
                    result[i] = entry;
                }
            }

            return result;
        }
    }

    public IReadOnlyList<RecordedEventEntry> GetEntriesForTarget(object target, EventTargetScope scope = EventTargetScope.AllOnRoute)
    {
        lock (_syncLock)
        {
            if (_count == 0)
            {
                return [];
            }

            var result = new List<RecordedEventEntry>();
            var capacity = _ring.Length;
            var oldestIndex = (_head - _count + capacity) % capacity;

            for (var i = 0; i < _count; i++)
            {
                if (_ring[(oldestIndex + i) % capacity] is { } entry && entry.MatchesTargetScope(target, scope))
                {
                    result.Add(entry);
                }
            }

            return result;
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _settings.PropertyChanged -= OnSettingsPropertyChanged;
        if (_rootRegistry is not null)
        {
            _rootRegistry.RootsChanged -= OnRootsChanged;
        }

        UnsubscribeAllEvents();
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DevToolsSettingsService.EventRecorderMode))
        {
            UpdateSubscriptionState();
            RaisePropertyChanged(nameof(Mode));
            RaisePropertyChanged(nameof(ShouldSubscribe));
            RaisePropertyChanged(nameof(IsActivelyRecording));
            RecordingChanged?.Invoke(EventRecorderChangeKind.StateChanged, null);
        }
        else if (e.PropertyName == nameof(DevToolsSettingsService.EventRecorderMaxCount))
        {
            var evicted = ResizeRingBuffer(Math.Max(1, _settings.EventRecorderMaxCount));
            RaiseTelemetryChanged();
            if (evicted)
            {
                RecordingChanged?.Invoke(EventRecorderChangeKind.Appended, null);
            }
        }
        else if (e.PropertyName == nameof(DevToolsSettingsService.EventRecorderMaxMemoryMegabytes))
        {
            bool evicted;
            lock (_syncLock)
            {
                var before = _count;
                EnforceMemoryLimitLocked();
                evicted = _count != before;
            }

            RaiseTelemetryChanged();
            if (evicted)
            {
                RecordingChanged?.Invoke(EventRecorderChangeKind.Appended, null);
            }
        }
    }

    private void OnRootsChanged(object? sender, EventArgs e)
    {
        SyncRegisteredEvents();
    }

    private void UpdateSubscriptionState()
    {
        if (ShouldSubscribe)
        {
            lock (_syncLock)
            {
                _isSubscribed = true;
            }

            SyncRegisteredEvents();
        }
        else
        {
            UnsubscribeAllEvents();
        }
    }

    private void UnsubscribeAllEvents()
    {
        List<IDisposable> toDispose;
        lock (_syncLock)
        {
            _isSubscribed = false;
            _subscribedEvents.Clear();
            _inFlight.Clear();
            _lastIgnoredArgs = null;
            toDispose = [.. _eventSubscriptions];
            _eventSubscriptions.Clear();
        }

        foreach (var dispose in toDispose)
        {
            dispose.Dispose();
        }
    }

    private void OnEventRaised(RoutedEvent routedEvent, object sender, RoutedEventArgs e)
    {
        if (!IsActivelyRecording)
        {
            return;
        }

        var nowTicks = Stopwatch.GetTimestamp();
        object? sourceToExtract = null;
        var needCreate = false;

        lock (_syncLock)
        {
            if (!_isSubscribed || !IsActivelyRecording || ReferenceEquals(e, _lastIgnoredArgs))
            {
                return;
            }

            if (FindInFlightLocked(e) is null)
            {
                var sourceObj = e.Source ?? sender;
                if (!AvaloniaInternals.IsHostEventTarget(sourceObj))
                {
                    _lastIgnoredArgs = e;
                    return;
                }

                if (Mode == EventRecorderMode.Smart &&
                    !_settings.EventRecorderCaptureHighFrequency &&
                    EventClassification.IsHighFrequency(routedEvent))
                {
                    _lastIgnoredArgs = e;
                    return;
                }

                needCreate = true;
                sourceToExtract = sourceObj;
            }
        }

        // Format event payload strictly outside _syncLock to prevent re-entrancy deadlocks
        // when custom RoutedEventArgs formatters touch UI state or raise nested events.
        var extractedPayload = needCreate ? EventPayloadFormatter.Extract(e, sourceToExtract) : default;

        lock (_syncLock)
        {
            if (!_isSubscribed || !IsActivelyRecording || ReferenceEquals(e, _lastIgnoredArgs))
            {
                return;
            }

            var active = FindInFlightLocked(e);
            if (active is null)
            {
                if (_inFlight.Count > 0 &&
                    (_inFlight.Count > StaleInFlightPruneThreshold || nowTicks - _lastPruneTicks > StaleInFlightMaxTicks))
                {
                    PruneStaleInFlightLocked(nowTicks);
                }

                var sourceObj = sourceToExtract ?? e.Source ?? sender;
                active = new InFlightEvent(
                    args: e,
                    routedEvent: routedEvent,
                    startTimestamp: DateTimeOffset.UtcNow,
                    startStopwatchTicks: nowTicks,
                    source: TrackedElementRef.GetOrCreate(sourceObj),
                    payload: extractedPayload);
                _inFlight.Add(active);
            }

            if (active.Hops.Count > 0 && active.LastHopRoute == e.Route)
            {
                var prevIndex = active.Hops.Count - 1;
                var prevDuration = Math.Max(0, nowTicks - active.LastHopStartTicks);
                active.Hops[prevIndex] = active.Hops[prevIndex].WithDurationTicks(prevDuration);
            }

            active.ObservedRoutes |= e.Route;
            var currRef = TrackedElementRef.GetOrCreate(sender);
            var handledBefore = active.HandledBy is not null;
            var handledAfter = e.Handled;
            var didHandle = false;

            if (active.HandledBy is null && e.Handled)
            {
                var isFirstHopOfPhase = active.Hops.Count == 0 || active.LastHopRoute != e.Route;
                if (isFirstHopOfPhase)
                {
                    handledBefore = false;
                    handledAfter = true;
                    didHandle = true;
                    active.HandledBy = currRef;
                    active.HandledRoute = e.Route;
                }
                else
                {
                    var prevTargetHandled = active.LastTarget is Interactive prevInteractive &&
                        AvaloniaInternals.HasInstanceEventHandler(prevInteractive, routedEvent) == true;
                    if (prevTargetHandled)
                    {
                        var prevIndex = active.Hops.Count - 1;
                        var updatedPrev = active.Hops[prevIndex].WithHandledBy();
                        active.Hops[prevIndex] = updatedPrev;
                        active.HandledBy = updatedPrev.Target;
                        active.HandledRoute = updatedPrev.Route;
                        handledBefore = true;
                        handledAfter = true;
                        didHandle = false;
                    }
                    else
                    {
                        handledBefore = false;
                        handledAfter = true;
                        didHandle = true;
                        active.HandledBy = currRef;
                        active.HandledRoute = e.Route;
                    }
                }
            }

            active.Hops.Add(new EventRouteHop(currRef, e.Route, durationTicks: 0, handledBefore, handledAfter, didHandle));
            active.LastHopStartTicks = nowTicks;
            active.LastHopRoute = e.Route;
            active.LastTarget = sender;
        }
    }

    private void OnRouteFinished(RoutedEvent routedEvent, RoutedEventArgs e)
    {
        var isFinalPhase =
            e.Route == RoutingStrategies.Direct ||
            e.Route == RoutingStrategies.Bubble ||
            e.Route == RoutingStrategies.Tunnel && !routedEvent.RoutingStrategies.HasFlag(RoutingStrategies.Bubble);

        var nowTicks = Stopwatch.GetTimestamp();
        RecordedEventEntry? emittedEntry;
        EventRecorderChangeKind changeKind;

        lock (_syncLock)
        {
            if (ReferenceEquals(e, _lastIgnoredArgs))
            {
                if (isFinalPhase)
                {
                    _lastIgnoredArgs = null;
                }

                return;
            }

            var activeIndex = FindInFlightIndexLocked(e);
            if (activeIndex < 0)
            {
                return;
            }

            var active = _inFlight[activeIndex];
            if (active.Hops.Count > 0 && active.LastHopRoute == e.Route)
            {
                var lastIndex = active.Hops.Count - 1;
                var lastDuration = Math.Max(0, nowTicks - active.LastHopStartTicks);
                active.Hops[lastIndex] = active.Hops[lastIndex].WithDurationTicks(lastDuration);
            }

            if (active.HandledBy is null && e.Handled && active.Hops.Count > 0)
            {
                var lastIndex = active.Hops.Count - 1;
                var updatedLast = active.Hops[lastIndex].WithHandledBy();
                active.Hops[lastIndex] = updatedLast;
                active.HandledBy = updatedLast.Target;
                active.HandledRoute = updatedLast.Route;
            }

            if (!isFinalPhase)
            {
                return;
            }

            _inFlight.RemoveAt(activeIndex);
            var endTimestamp = DateTimeOffset.UtcNow;
            var hops = active.Hops.ToArray();

            if (TryCoalesceLocked(active, endTimestamp, nowTicks, hops, out var coalescedEntry))
            {
                emittedEntry = coalescedEntry;
                changeKind = EventRecorderChangeKind.Coalesced;
            }
            else
            {
                var entry = new RecordedEventEntry(
                    sequenceId: _nextSequenceId++,
                    startTimestamp: active.StartTimestamp,
                    endTimestamp: endTimestamp,
                    startStopwatchTicks: active.StartStopwatchTicks,
                    endStopwatchTicks: nowTicks,
                    routedEvent: active.RoutedEvent,
                    category: EventClassification.Classify(active.RoutedEvent),
                    source: active.Source,
                    handledBy: active.HandledBy,
                    finalRoute: active.HandledBy is not null ? active.HandledRoute : e.Route,
                    observedRoutes: active.ObservedRoutes,
                    isHandled: e.Handled || active.HandledBy is not null,
                    payload: active.Payload,
                    hops: hops);

                AppendEntryLocked(entry);
                emittedEntry = entry;
                changeKind = EventRecorderChangeKind.Appended;
            }

            _totalRecordedCount++;
        }

        RaiseTelemetryChanged();
        RecordingChanged?.Invoke(changeKind, emittedEntry);
    }

    private bool TryCoalesceLocked(
        InFlightEvent active,
        DateTimeOffset endTimestamp,
        long endStopwatchTicks,
        EventRouteHop[] hops,
        out RecordedEventEntry? coalescedEntry)
    {
        coalescedEntry = null;
        if (Mode != EventRecorderMode.Smart ||
            !EventClassification.IsHighFrequency(active.RoutedEvent) ||
            _count == 0 ||
            active.HandledBy is not null ||
            active.Args.Handled)
        {
            return false;
        }

        var lastIndex = (_head - 1 + _ring.Length) % _ring.Length;
        if (_ring[lastIndex] is not { } lastEntry)
        {
            return false;
        }

        if (!ReferenceEquals(lastEntry.RoutedEvent, active.RoutedEvent) ||
            !ReferenceEquals(lastEntry.Source, active.Source) ||
            lastEntry.IsHandled)
        {
            return false;
        }

        var coalesceWindowTicks = StopwatchHelper.TimeSpanToTicks(_options.HighFrequencyCoalesceWindow);
        if (coalesceWindowTicks <= 0 || endStopwatchTicks - lastEntry.EndStopwatchTicks > coalesceWindowTicks)
        {
            return false;
        }

        var maxSpanTicks = StopwatchHelper.TimeSpanToTicks(_options.HighFrequencyMaxCoalesceSpan);
        if (maxSpanTicks > 0 && endStopwatchTicks - lastEntry.StartStopwatchTicks > maxSpanTicks)
        {
            return false;
        }

        var byteDelta = lastEntry.Coalesce(endTimestamp, active.StartStopwatchTicks, endStopwatchTicks, active.Payload, hops);
        _estimatedBytes = Math.Max(0, _estimatedBytes + byteDelta);
        EnforceMemoryLimitLocked();
        coalescedEntry = lastEntry;
        return true;
    }

    private void AppendEntryLocked(RecordedEventEntry entry)
    {
        if (_count == _ring.Length)
        {
            EvictOldestLocked();
        }

        _ring[_head] = entry;
        _head = (_head + 1) % _ring.Length;
        _count++;
        _estimatedBytes += entry.EstimatedBytes;

        EnforceMemoryLimitLocked();
    }

    private void EnforceMemoryLimitLocked()
    {
        var maxMegabytes = _settings.EventRecorderMaxMemoryMegabytes;
        if (maxMegabytes <= 0)
        {
            return;
        }

        var maxBytes = maxMegabytes * 1024L * 1024L;
        while (_count > 1 && _estimatedBytes > maxBytes)
        {
            EvictOldestLocked();
        }
    }

    private void EvictOldestLocked()
    {
        if (_count == 0)
        {
            return;
        }

        var capacity = _ring.Length;
        var oldestIndex = (_head - _count + capacity) % capacity;
        if (_ring[oldestIndex] is { } removed)
        {
            _estimatedBytes = Math.Max(0, _estimatedBytes - removed.EstimatedBytes);
            _ring[oldestIndex] = null;
        }

        _count--;
        _droppedCount++;
    }

    private bool ResizeRingBuffer(int newCapacity)
    {
        lock (_syncLock)
        {
            if (newCapacity == _ring.Length)
            {
                return false;
            }

            var beforeCount = _count;
            var retainedCount = Math.Min(_count, newCapacity);
            var dropped = _count - retainedCount;
            var newRing = new RecordedEventEntry?[newCapacity];
            var oldCapacity = _ring.Length;
            var startIndex = (_head - retainedCount + oldCapacity) % oldCapacity;
            long newEstimatedBytes = 0;

            for (var i = 0; i < retainedCount; i++)
            {
                var entry = _ring[(startIndex + i) % oldCapacity];
                newRing[i] = entry;
                if (entry is not null)
                {
                    newEstimatedBytes += entry.EstimatedBytes;
                }
            }

            _ring = newRing;
            _count = retainedCount;
            _head = retainedCount % newCapacity;
            _estimatedBytes = newEstimatedBytes;
            _droppedCount += dropped;
            EnforceMemoryLimitLocked();
            return _count != beforeCount;
        }
    }

    private InFlightEvent? FindInFlightLocked(RoutedEventArgs args)
    {
        var index = FindInFlightIndexLocked(args);
        return index >= 0 ? _inFlight[index] : null;
    }

    private int FindInFlightIndexLocked(RoutedEventArgs args)
    {
        for (var i = _inFlight.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_inFlight[i].Args, args))
            {
                return i;
            }
        }

        return -1;
    }

    private void PruneStaleInFlightLocked(long nowTicks)
    {
        _lastPruneTicks = nowTicks;
        for (var i = _inFlight.Count - 1; i >= 0; i--)
        {
            if (nowTicks - _inFlight[i].LastHopStartTicks > StaleInFlightMaxTicks)
            {
                _inFlight.RemoveAt(i);
            }
        }
    }

    private void RaiseTelemetryChanged()
    {
        RaisePropertyChanged(nameof(Count));
        RaisePropertyChanged(nameof(EstimatedBytes));
        RaisePropertyChanged(nameof(TotalRecordedCount));
        RaisePropertyChanged(nameof(DroppedCount));
    }

    private sealed class InFlightEvent(
        RoutedEventArgs args,
        RoutedEvent routedEvent,
        DateTimeOffset startTimestamp,
        long startStopwatchTicks,
        TrackedElementRef source,
        EventPayloadSnapshot payload
    )
    {
        public RoutedEventArgs Args { get; } = args;

        public RoutedEvent RoutedEvent { get; } = routedEvent;

        public DateTimeOffset StartTimestamp { get; } = startTimestamp;

        public long StartStopwatchTicks { get; } = startStopwatchTicks;

        public TrackedElementRef Source { get; } = source;

        public EventPayloadSnapshot Payload { get; } = payload;

        public List<EventRouteHop> Hops { get; } = new(8);

        public RoutingStrategies ObservedRoutes { get; set; }

        public TrackedElementRef? HandledBy { get; set; }

        public RoutingStrategies HandledRoute { get; set; }

        public long LastHopStartTicks { get; set; } = startStopwatchTicks;

        public RoutingStrategies LastHopRoute { get; set; }

        public object? LastTarget { get; set; }
    }
}