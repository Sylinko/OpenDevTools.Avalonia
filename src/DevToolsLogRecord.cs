namespace OpenDevTools.Avalonia;

/// <summary>
/// Represents an immutable structured log record captured by the DevTools Console.
/// </summary>
public sealed record DevToolsLogRecord
{
    /// <summary>
    /// Gets the monotonically increasing sequence identifier assigned by the collector.
    /// </summary>
    public long SequenceId { get; init; }

    /// <summary>
    /// Gets the UTC timestamp when the log record was emitted.
    /// </summary>
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Gets the severity level of the log record.
    /// </summary>
    public DevToolsLogLevel Level { get; init; } = DevToolsLogLevel.Information;

    /// <summary>
    /// Gets the logical origin name (for example, <c>"Avalonia"</c>, <c>"Trace"</c>, or <c>"App"</c>).
    /// </summary>
    public string Source { get; init; } = "App";

    /// <summary>
    /// Gets an optional category, area, or logger name associated with the record.
    /// </summary>
    public string? Category { get; init; }

    /// <summary>
    /// Gets the formatted log message text.
    /// </summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>
    /// Gets an optional exception associated with the log record.
    /// </summary>
    public Exception? Exception { get; init; }

    /// <summary>
    /// Gets optional structured key-value properties attached to the log record.
    /// When ingested by the collector, non-scalar values are snapshotted to immutable text
    /// and oversized property values or counts are bounded.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, object?>>? Properties { get; init; }

    /// <summary>
    /// Gets an optional weak reference to a visual or logical element associated with the log record.
    /// </summary>
    public WeakReference<object>? VisualSource { get; init; }

    /// <summary>
    /// Gets the managed thread ID on which the log record was emitted.
    /// </summary>
    public int ThreadId { get; init; } = Environment.CurrentManagedThreadId;

    /// <summary>
    /// Gets the number of consecutive identical records represented by this entry.
    /// Defaults to <c>1</c>.
    /// </summary>
    public int RepeatCount { get; init; } = 1;

    /// <summary>
    /// Gets the UTC timestamp of the most recent coalesced occurrence, or <see langword="null"/>
    /// when <see cref="RepeatCount"/> is <c>1</c>.
    /// </summary>
    public DateTimeOffset? LastTimestamp { get; init; }
}
