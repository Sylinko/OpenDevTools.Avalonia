using System.Diagnostics;
using OpenDevTools.Avalonia.Internals;

namespace OpenDevTools.Avalonia.Services.Events;

internal sealed class EventFlightRecorderService : ObservableObject, IDisposable
{
    private const int StaleInFlightPruneThreshold = 16;
    private static readonly long StaleInFlightMaxTicks = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromSeconds(5));

    private readonly DevToolsSettingsService _settings;
    private readonly EventRecorderOptions _options;
    private readonly DevToolsRootRegistry? _rootRegistry;
    private readonly Lock _syncLock = new();
    private readonly HashSet<Type> _seenSourceTypes = [];
    private readonly Dictionary<RoutedEvent, (IDisposable Raised, IDisposable RouteFinished)> _eventSubscriptions = [];
    private readonly List<InFlightEvent> _inFlight = [];

    private RecordedEventEntry?[] _ring;
    private int _head;
    private int _count;
    private long _nextSequenceId = 1;
    private long _estimatedBytes;
    private long _totalRecordedCount;
    private long _droppedCount;
    private long _lastPruneTicks;
    private volatile bool _isEnabled;
    private volatile bool _groupDuplicates;
    private int _maxMemoryMegabytes;
    private volatile bool _isPaused;
    private volatile bool _isDisposed;
    private volatile bool _isDevToolsWindowOpen;
    private volatile CaptureFilter _captureFilter;
    private int _deferredSyncScheduled;
    private int _telemetryNotifyScheduled;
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
        _isEnabled = _settings.EventRecorderEnabled;
        _groupDuplicates = _settings.EventRecorderGroupDuplicates;
        _maxMemoryMegabytes = _settings.EventRecorderMaxMemoryMegabytes;
        _ring = new RecordedEventEntry?[Math.Max(1, _settings.EventRecorderMaxCount)];
        _captureFilter = CaptureFilter.Parse(_settings.EventRecorderCaptureFilter);

        _settings.PropertyChanged += OnSettingsPropertyChanged;
        if (_rootRegistry is not null)
        {
            _rootRegistry.RootsChanged += OnRootsChanged;
        }

        UpdateSubscriptionState();
    }

    public long SessionStartStopwatchTicks { get; }

    public bool IsEnabled
    {
        get => _isEnabled;
        set => _settings.EventRecorderEnabled = value;
    }

    public bool IsPaused
    {
        get => _isPaused;
        set
        {
            var changed = false;
            lock (_syncLock)
            {
                if (_isPaused != value)
                {
                    _isPaused = value;
                    changed = true;
                }
            }

            if (changed)
            {
                UpdateSubscriptionState();
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(IsActivelyRecording));
                RecordingChanged?.Invoke(EventRecorderChangeKind.StateChanged, null);
            }
        }
    }

    public bool IsActivelyRecording => !_isDisposed && _isEnabled && !_isPaused && (_options.RecordOnAttach || _isDevToolsWindowOpen);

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
                return _eventSubscriptions.Count;
            }
        }
    }

    public event Action<EventRecorderChangeKind, RecordedEventEntry?>? RecordingChanged;

    public void SetDevToolsWindowOpen(bool isOpen)
    {
        if (_isDevToolsWindowOpen == isOpen)
        {
            return;
        }

        _isDevToolsWindowOpen = isOpen;
        UpdateSubscriptionState();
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
        if (!IsActivelyRecording)
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            ScheduleDeferredSync();
            return;
        }

        if (!TrySnapshotRegisteredEvents(out var snapshot))
        {
            ScheduleDeferredSync();
            return;
        }

        var filter = _captureFilter;
        List<IDisposable>? toDispose = null;
        lock (_syncLock)
        {
            if (!IsActivelyRecording)
            {
                return;
            }

            List<RoutedEvent>? toRemove = null;
            foreach (var pair in _eventSubscriptions)
            {
                if (!IsEventAllowed(filter, pair.Key))
                {
                    toRemove ??= [];
                    toRemove.Add(pair.Key);
                }
            }

            if (toRemove is not null)
            {
                toDispose = new List<IDisposable>(toRemove.Count * 2);
                foreach (var evt in toRemove)
                {
                    var subs = _eventSubscriptions[evt];
                    toDispose.Add(subs.Raised);
                    toDispose.Add(subs.RouteFinished);
                    _eventSubscriptions.Remove(evt);
                }
            }

            for (var i = _inFlight.Count - 1; i >= 0; i--)
            {
                if (!IsEventAllowed(filter, _inFlight[i].RoutedEvent))
                {
                    _inFlight.RemoveAt(i);
                }
            }
        }

        if (toDispose is not null)
        {
            foreach (var sub in toDispose)
            {
                sub.Dispose();
            }
        }

        foreach (var evt in snapshot)
        {
            EnsureEventSubscribed(evt);
        }
    }

    public void EnsureEventSubscribed(RoutedEvent routedEvent)
    {
        if (!IsActivelyRecording || !IsEventAllowed(_captureFilter, routedEvent))
        {
            return;
        }

        lock (_syncLock)
        {
            if (!IsActivelyRecording ||
                !IsEventAllowed(_captureFilter, routedEvent) ||
                _eventSubscriptions.ContainsKey(routedEvent))
            {
                return;
            }
        }

        var raisedSub = routedEvent.Raised.Subscribe(args => OnEventRaised(routedEvent, args.Item1, args.Item2));
        var finishedSub = routedEvent.RouteFinished.Subscribe(e => OnRouteFinished(routedEvent, e));

        var committed = false;
        lock (_syncLock)
        {
            if (IsActivelyRecording &&
                IsEventAllowed(_captureFilter, routedEvent) &&
                !_eventSubscriptions.ContainsKey(routedEvent))
            {
                _eventSubscriptions[routedEvent] = (raisedSub, finishedSub);
                committed = true;
            }
        }

        if (!committed)
        {
            raisedSub.Dispose();
            finishedSub.Dispose();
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
        lock (_syncLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _seenSourceTypes.Clear();
        }

        _settings.PropertyChanged -= OnSettingsPropertyChanged;
        if (_rootRegistry is not null)
        {
            _rootRegistry.RootsChanged -= OnRootsChanged;
        }

        UnsubscribeAllEvents();
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DevToolsSettingsService.EventRecorderEnabled))
        {
            _isEnabled = _settings.EventRecorderEnabled;
            UpdateSubscriptionState();
            RaisePropertyChanged(nameof(IsEnabled));
            RaisePropertyChanged(nameof(IsActivelyRecording));
            RecordingChanged?.Invoke(EventRecorderChangeKind.StateChanged, null);
        }
        else if (e.PropertyName == nameof(DevToolsSettingsService.EventRecorderCaptureFilter))
        {
            var nextFilter = CaptureFilter.Parse(_settings.EventRecorderCaptureFilter);
            if (!nextFilter.RulesEqual(_captureFilter))
            {
                _captureFilter = nextFilter;
                UpdateSubscriptionState();
            }
        }
        else if (e.PropertyName == nameof(DevToolsSettingsService.EventRecorderGroupDuplicates))
        {
            _groupDuplicates = _settings.EventRecorderGroupDuplicates;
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
            Volatile.Write(ref _maxMemoryMegabytes, _settings.EventRecorderMaxMemoryMegabytes);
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
        if (IsActivelyRecording)
        {
            SyncRegisteredEvents();
        }
        else
        {
            UnsubscribeAllEvents();
        }
    }

    private void UnsubscribeAllEvents()
    {
        List<IDisposable>? toDispose = null;
        lock (_syncLock)
        {
            _inFlight.Clear();
            _lastIgnoredArgs = null;
            if (_eventSubscriptions.Count > 0)
            {
                toDispose = new List<IDisposable>(_eventSubscriptions.Count * 2);
                foreach (var pair in _eventSubscriptions)
                {
                    toDispose.Add(pair.Value.Raised);
                    toDispose.Add(pair.Value.RouteFinished);
                }

                _eventSubscriptions.Clear();
            }
        }

        if (toDispose is not null)
        {
            foreach (var dispose in toDispose)
            {
                dispose.Dispose();
            }
        }
    }

    private void ScheduleDeferredSync()
    {
        if (_isDisposed || Interlocked.Exchange(ref _deferredSyncScheduled, 1) != 0)
        {
            return;
        }

        try
        {
            Dispatcher.UIThread.Post(
                () =>
                {
                    Volatile.Write(ref _deferredSyncScheduled, 0);
                    if (IsActivelyRecording)
                    {
                        SyncRegisteredEvents();
                    }
                },
                DispatcherPriority.Background);
        }
        catch
        {
            Volatile.Write(ref _deferredSyncScheduled, 0);
        }
    }

    private static bool IsEventAllowed(CaptureFilter filter, RoutedEvent routedEvent) =>
        filter.IsAllowedPair(routedEvent.OwnerType.Name, '.', routedEvent.Name);

    private static bool TrySnapshotRegisteredEvents(out RoutedEvent[] snapshot)
    {
        // Avalonia's RoutedEventRegistry stores registered events in an unsynchronized
        // Dictionary<Type, List<RoutedEvent>>, so concurrent control static constructors
        // on background threads can invalidate enumeration or bucket reads during resize.
        // Retry up to 3 times before deferring back to the UI dispatcher queue.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                snapshot = RoutedEventRegistry.Instance.GetAllRegistered().ToArray();
                return true;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IndexOutOfRangeException or NullReferenceException or
                                           KeyNotFoundException or ArgumentException)
            {
                // Retry on the next attempt before deferring to the UI dispatcher queue.
            }
        }

        snapshot = [];
        return false;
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
        var scheduleDeferredSync = false;

        lock (_syncLock)
        {
            if (!IsActivelyRecording || ReferenceEquals(e, _lastIgnoredArgs))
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

                // Auto-discover routed events registered lazily when new host control types appear.
                if (_seenSourceTypes.Add(sourceObj.GetType()))
                {
                    scheduleDeferredSync = true;
                }

                needCreate = true;
                sourceToExtract = sourceObj;
            }
        }

        if (scheduleDeferredSync)
        {
            ScheduleDeferredSync();
        }

        // Format event payload strictly outside _syncLock to prevent re-entrancy deadlocks
        // when custom RoutedEventArgs formatters touch UI state or raise nested events.
        var extractedPayload = needCreate ? EventPayloadFormatter.Extract(e, sourceToExtract) : default;

        lock (_syncLock)
        {
            if (!IsActivelyRecording || ReferenceEquals(e, _lastIgnoredArgs))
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
        if (!IsActivelyRecording)
        {
            return;
        }

        var isFinalPhase =
            e.Route == RoutingStrategies.Direct ||
            e.Route == RoutingStrategies.Bubble ||
            e.Route == RoutingStrategies.Tunnel && !routedEvent.RoutingStrategies.HasFlag(RoutingStrategies.Bubble);

        var nowTicks = Stopwatch.GetTimestamp();
        RecordedEventEntry? emittedEntry;
        EventRecorderChangeKind changeKind;

        lock (_syncLock)
        {
            if (!IsActivelyRecording)
            {
                return;
            }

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

        ScheduleTelemetryChanged();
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
        if (!_groupDuplicates ||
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
        var maxMegabytes = Volatile.Read(ref _maxMemoryMegabytes);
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

    private void ScheduleTelemetryChanged()
    {
        if (_isDisposed || Interlocked.Exchange(ref _telemetryNotifyScheduled, 1) != 0)
        {
            return;
        }

        try
        {
            Dispatcher.UIThread.Post(
                () =>
                {
                    Volatile.Write(ref _telemetryNotifyScheduled, 0);
                    if (!_isDisposed)
                    {
                        RaiseTelemetryChanged();
                    }
                },
                DispatcherPriority.Background);
        }
        catch
        {
            Volatile.Write(ref _telemetryNotifyScheduled, 0);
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
