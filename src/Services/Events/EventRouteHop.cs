using System.Diagnostics;
using Avalonia.Interactivity;

namespace ClassicDiagnostics.Avalonia.Services.Events;

internal readonly struct EventRouteHop(
    TrackedElementRef target,
    RoutingStrategies route,
    long durationTicks,
    bool handledBefore,
    bool handledAfter,
    bool didHandle)
{
    public TrackedElementRef Target { get; } = target;

    public RoutingStrategies Route { get; } = route;

    public long DurationTicks { get; } = durationTicks;

    public bool HandledBefore { get; } = handledBefore;

    public bool HandledAfter { get; } = handledAfter;

    public bool DidHandle { get; } = didHandle;

    public TimeSpan Duration => StopwatchHelper.TicksToTimeSpan(DurationTicks);

    public EventRouteHop WithDurationTicks(long durationTicks)
    {
        return new EventRouteHop(Target, Route, durationTicks, HandledBefore, HandledAfter, DidHandle);
    }

    public EventRouteHop WithHandledBy()
    {
        return new EventRouteHop(Target, Route, DurationTicks, HandledBefore, handledAfter: true, didHandle: true);
    }
}

internal static class StopwatchHelper
{
    private static readonly double TicksPerStopwatchTick = (double)TimeSpan.TicksPerSecond / Stopwatch.Frequency;
    private static readonly double StopwatchTicksPerTimeSpanTick = (double)Stopwatch.Frequency / TimeSpan.TicksPerSecond;

    public static TimeSpan TicksToTimeSpan(long stopwatchTicks)
    {
        if (stopwatchTicks <= 0)
        {
            return TimeSpan.Zero;
        }

        return TimeSpan.FromTicks((long)(stopwatchTicks * TicksPerStopwatchTick));
    }

    public static long TimeSpanToTicks(TimeSpan span)
    {
        if (span <= TimeSpan.Zero)
        {
            return 0;
        }

        return (long)(span.Ticks * StopwatchTicksPerTimeSpanTick);
    }
}
