using Avalonia.Interactivity;

namespace ClassicDiagnostics.Avalonia.Services.Events;

internal sealed class RecordedEventEntry
{
    private EventRouteHop[] _hops;
    private long _totalProcessingTicks;
    private long _maxEventDurationTicks;
    private Point? _firstPosition;
    private Point? _lastPosition;
    private Vector? _accumulatedWheelDelta;

    internal RecordedEventEntry(
        long sequenceId,
        DateTimeOffset startTimestamp,
        DateTimeOffset endTimestamp,
        long startStopwatchTicks,
        long endStopwatchTicks,
        RoutedEvent routedEvent,
        EventCategory category,
        TrackedElementRef? source,
        TrackedElementRef? handledBy,
        RoutingStrategies finalRoute,
        RoutingStrategies observedRoutes,
        bool isHandled,
        EventPayloadSnapshot payload,
        EventRouteHop[] hops)
    {
        SequenceId = sequenceId;
        StartTimestamp = startTimestamp;
        EndTimestamp = endTimestamp;
        StartStopwatchTicks = startStopwatchTicks;
        EndStopwatchTicks = endStopwatchTicks;
        RoutedEvent = routedEvent;
        Category = category;
        Source = source;
        HandledBy = handledBy;
        FinalRoute = finalRoute;
        ObservedRoutes = observedRoutes;
        IsHandled = isHandled;
        RepeatCount = 1;
        PayloadSummary = payload.Summary;
        _firstPosition = payload.Position;
        _lastPosition = payload.Position;
        _accumulatedWheelDelta = payload.WheelDelta;
        _hops = hops;
        var singleTicks = Math.Max(0, endStopwatchTicks - startStopwatchTicks);
        _totalProcessingTicks = singleTicks;
        _maxEventDurationTicks = singleTicks;
        EstimatedBytes = EstimateBytes(hops.Length, payload.Summary);
    }

    public long SequenceId { get; }

    public DateTimeOffset StartTimestamp { get; }

    public DateTimeOffset EndTimestamp { get; private set; }

    public long StartStopwatchTicks { get; }

    public long EndStopwatchTicks { get; private set; }

    public long MaxEventDurationTicks => _maxEventDurationTicks;

    public TimeSpan MaxEventDuration => StopwatchHelper.TicksToTimeSpan(_maxEventDurationTicks);

    public TimeSpan TotalProcessingDuration => StopwatchHelper.TicksToTimeSpan(_totalProcessingTicks);

    public TimeSpan AverageEventDuration => RepeatCount > 1
        ? StopwatchHelper.TicksToTimeSpan(_totalProcessingTicks / RepeatCount)
        : MaxEventDuration;

    public TimeSpan SpanDuration => StopwatchHelper.TicksToTimeSpan(Math.Max(0, EndStopwatchTicks - StartStopwatchTicks));

    /// <summary>
    /// Single-event processing duration (peak occurrence when coalesced), matching the scale of uncoalesced entries.
    /// </summary>
    public TimeSpan Duration => MaxEventDuration;

    public RoutedEvent RoutedEvent { get; }

    public EventCategory Category { get; }

    public TrackedElementRef? Source { get; }

    public TrackedElementRef? HandledBy { get; }

    public RoutingStrategies FinalRoute { get; }

    public RoutingStrategies ObservedRoutes { get; }

    public bool IsHandled { get; }

    public int RepeatCount { get; private set; }

    public bool IsCoalesced => RepeatCount > 1;

    public string? PayloadSummary { get; private set; }

    public IReadOnlyList<EventRouteHop> Hops => _hops;

    public int EstimatedBytes { get; private set; }

    public bool InvolvesTarget(object target)
    {
        if (Source?.Matches(target) == true || HandledBy?.Matches(target) == true)
        {
            return true;
        }

        for (var i = 0; i < _hops.Length; i++)
        {
            if (_hops[i].Target.Matches(target))
            {
                return true;
            }
        }

        return false;
    }

    public bool MatchesTargetScope(object target, EventTargetScope scope)
    {
        return scope switch
        {
            EventTargetScope.SourceOnly => Source?.Matches(target) == true,
            EventTargetScope.HandledHere => HandledBy?.Matches(target) == true,
            _ => InvolvesTarget(target),
        };
    }

    internal int Coalesce(
        DateTimeOffset endTimestamp,
        long singleStartStopwatchTicks,
        long endStopwatchTicks,
        EventPayloadSnapshot nextPayload,
        EventRouteHop[] nextHops)
    {
        var singleTicks = Math.Max(0, endStopwatchTicks - singleStartStopwatchTicks);
        EndTimestamp = endTimestamp;
        EndStopwatchTicks = endStopwatchTicks;
        RepeatCount++;
        _totalProcessingTicks += singleTicks;

        if (singleTicks > _maxEventDurationTicks)
        {
            _maxEventDurationTicks = singleTicks;
            _hops = nextHops;
        }

        if (_firstPosition is null && nextPayload.Position is { } first)
        {
            _firstPosition = first;
        }

        if (nextPayload.Position is { } last)
        {
            _lastPosition = last;
        }

        if (nextPayload.WheelDelta is { } delta)
        {
            _accumulatedWheelDelta = _accumulatedWheelDelta is { } existing ? existing + delta : delta;
        }

        var updatedSummary = EventPayloadFormatter.FormatCoalescedSummary(
            RoutedEvent,
            RepeatCount,
            _firstPosition,
            _lastPosition,
            _accumulatedWheelDelta,
            nextPayload.Summary);

        PayloadSummary = updatedSummary;
        var updatedBytes = EstimateBytes(_hops.Length, updatedSummary);
        var byteDelta = updatedBytes - EstimatedBytes;
        EstimatedBytes = updatedBytes;
        return byteDelta;
    }

    public static int EstimateBytes(int hopCount, string? payloadSummary)
    {
        return 224 + hopCount * 40 + (payloadSummary?.Length ?? 0) * 2;
    }
}
