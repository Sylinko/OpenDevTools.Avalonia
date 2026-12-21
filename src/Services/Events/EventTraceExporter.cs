using System.Globalization;
using System.Text;
using Avalonia.Interactivity;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Services.Events;

internal static class EventTraceExporter
{
    public static string ExportTraceForAi(
        IReadOnlyList<RecordedEventEntry> entries,
        ISourceLocator? sourceLocator = null,
        string? scopeDescription = null)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# Avalonia Routed Event Trace");
        builder.AppendLine();
        builder.AppendLine("Recorded by OpenDevTools.Avalonia during runtime inspection.");
        if (!string.IsNullOrWhiteSpace(scopeDescription))
        {
            builder.Append("Scope: ");
            builder.AppendLine(scopeDescription.Trim());
        }

        builder.Append("Events: ");
        builder.AppendLine(entries.Count.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine();

        if (entries.Count == 0)
        {
            builder.AppendLine("_No events recorded._");
            return builder.ToString();
        }

        var originTicks = entries[0].StartStopwatchTicks;
        for (var i = 1; i < entries.Count; i++)
        {
            if (entries[i].StartStopwatchTicks < originTicks)
            {
                originTicks = entries[i].StartStopwatchTicks;
            }
        }
        foreach (var entry in entries)
        {
            var relativeMs = StopwatchHelper.TicksToTimeSpan(entry.StartStopwatchTicks - originTicks).TotalMilliseconds;
            builder.Append("- `+");
            builder.Append(relativeMs.ToString("0.0", CultureInfo.InvariantCulture));
            builder.Append(" ms` **");
            builder.Append(entry.RoutedEvent.OwnerType.Name);
            builder.Append('.');
            builder.Append(entry.RoutedEvent.Name);
            builder.Append("** [");
            builder.Append(entry.Category);
            builder.Append("] ");
            builder.Append("routes=");
            builder.Append(FormatRoutes(entry.ObservedRoutes));
            builder.Append(", duration=");
            builder.Append(FormatDuration(entry.Duration));

            if (entry.IsCoalesced)
            {
                builder.Append(" (peak; avg=");
                builder.Append(FormatDuration(entry.AverageEventDuration));
                builder.Append(", total=");
                builder.Append(FormatDuration(entry.TotalProcessingDuration));
                builder.Append(", span=");
                builder.Append(FormatDuration(entry.SpanDuration));
                builder.Append("), repeat=×");
                builder.Append(entry.RepeatCount.ToString(CultureInfo.InvariantCulture));
            }

            if (entry.Source is { } source)
            {
                builder.Append(", source=");
                builder.Append(FormatTarget(source, sourceLocator));
            }

            if (entry.HandledBy is { } handledBy)
            {
                builder.Append(", handledBy=");
                builder.Append(FormatTarget(handledBy, sourceLocator));
            }
            else if (entry.IsHandled)
            {
                builder.Append(", handled=true");
            }

            if (!string.IsNullOrEmpty(entry.PayloadSummary))
            {
                builder.Append(" — `");
                builder.Append(entry.PayloadSummary);
                builder.Append('`');
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    public static string ExportSingleEventForAi(RecordedEventEntry entry, ISourceLocator? sourceLocator = null)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# Avalonia Routed Event Trace");
        builder.AppendLine();
        builder.AppendLine("Recorded by OpenDevTools.Avalonia during runtime inspection.");
        builder.AppendLine();
        builder.Append("- Event: `");
        builder.Append(entry.RoutedEvent.OwnerType.Name);
        builder.Append('.');
        builder.Append(entry.RoutedEvent.Name);
        builder.AppendLine("`");
        builder.Append("- Category: ");
        builder.AppendLine(entry.Category.ToString());
        builder.Append("- Timestamp: ");
        builder.AppendLine(entry.StartTimestamp.ToString("O", CultureInfo.InvariantCulture));
        builder.Append("- Duration: ");
        builder.AppendLine(FormatDuration(entry.Duration));
        builder.Append("- Observed routes: ");
        builder.AppendLine(FormatRoutes(entry.ObservedRoutes));
        builder.Append("- Handled: ");
        builder.AppendLine(entry.IsHandled ? "true" : "false");

        if (entry.IsCoalesced)
        {
            builder.Append("- Repeat count: ");
            builder.AppendLine(entry.RepeatCount.ToString(CultureInfo.InvariantCulture));
            builder.Append("- Peak event duration: ");
            builder.AppendLine(FormatDuration(entry.MaxEventDuration));
            builder.Append("- Average event duration: ");
            builder.AppendLine(FormatDuration(entry.AverageEventDuration));
            builder.Append("- Total processing duration: ");
            builder.AppendLine(FormatDuration(entry.TotalProcessingDuration));
            builder.Append("- Burst wall-clock span: ");
            builder.AppendLine(FormatDuration(entry.SpanDuration));
        }

        if (entry.Source is { } source)
        {
            builder.Append("- Source: ");
            builder.AppendLine(FormatTarget(source, sourceLocator));
        }

        if (entry.HandledBy is { } handledBy)
        {
            builder.Append("- Handled by: ");
            builder.AppendLine(FormatTarget(handledBy, sourceLocator));
        }

        if (!string.IsNullOrEmpty(entry.PayloadSummary))
        {
            builder.Append("- Payload: `");
            builder.Append(entry.PayloadSummary);
            builder.AppendLine("`");
        }

        builder.AppendLine();
        builder.AppendLine(entry.IsCoalesced ? "## Route Waterfall (Slowest Sample)" : "## Route Waterfall");
        builder.AppendLine();

        for (var i = 0; i < entry.Hops.Count; i++)
        {
            var hop = entry.Hops[i];
            var phase = hop.Route switch
            {
                RoutingStrategies.Tunnel => "Tunnel ↓",
                RoutingStrategies.Bubble => "Bubble ↑",
                _ => "Direct",
            };

            builder.Append(i + 1);
            builder.Append(". [");
            builder.Append(phase);
            builder.Append("] ");
            builder.Append(FormatTarget(hop.Target, sourceLocator));
            builder.Append(" (");
            builder.Append(FormatDuration(hop.Duration));
            builder.Append(')');
            if (hop.DidHandle)
            {
                builder.Append(" **[HANDLED]**");
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    private static string FormatTarget(TrackedElementRef target, ISourceLocator? sourceLocator)
    {
        var location = target.ResolveSourceLocation(sourceLocator);
        return location is not null
            ? $"`{target.DisplayNameWithLiveness}` ({location.DisplayText})"
            : $"`{target.DisplayNameWithLiveness}`";
    }

    private static string FormatRoutes(RoutingStrategies routes)
    {
        if (routes == 0)
        {
            return "None";
        }

        var parts = new List<string>(3);
        if (routes.HasFlag(RoutingStrategies.Tunnel))
        {
            parts.Add("Tunnel");
        }

        if (routes.HasFlag(RoutingStrategies.Direct))
        {
            parts.Add("Direct");
        }

        if (routes.HasFlag(RoutingStrategies.Bubble))
        {
            parts.Add("Bubble");
        }

        return string.Join(" → ", parts);
    }

    private static string FormatDuration(TimeSpan duration)
    {
        var totalMs = duration.TotalMilliseconds;
        if (totalMs >= 1.0)
        {
            return $"{totalMs.ToString("0.00", CultureInfo.InvariantCulture)} ms";
        }

        var totalUs = duration.TotalMicroseconds;
        return $"{totalUs.ToString("0.#", CultureInfo.InvariantCulture)} μs";
    }
}
