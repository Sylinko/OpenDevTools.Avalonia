namespace OpenDevTools.Avalonia;

/// <summary>
/// Thread-safe ingestion target and source registry for the DevTools Console.
/// External logging bridges (for example, Serilog, NLog, OpenTelemetry, or <c>ILogger</c>)
/// can write structured records through this interface from any thread.
/// </summary>
public interface IDevToolsLogCollector
{
    /// <summary>
    /// Gets or sets a value indicating whether incoming log records are temporarily ignored.
    /// </summary>
    bool IsPaused { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of log records retained per severity level.
    /// </summary>
    int MaxCount { get; set; }

    /// <summary>
    /// Gets the total number of log records currently retained across all severity levels.
    /// </summary>
    int Count { get; }

    /// <summary>
    /// Gets a snapshot of all currently registered log sources.
    /// </summary>
    IReadOnlyList<IDevToolsLogSource> Sources { get; }

    /// <summary>
    /// Appends a pre-built <see cref="DevToolsLogRecord"/> to the collector.
    /// Non-scalar property values are snapshotted to immutable text on ingestion,
    /// and oversized property values or counts are bounded.
    /// </summary>
    /// <param name="record">The log record to append.</param>
    void Write(DevToolsLogRecord record);

    /// <summary>
    /// Convenience method that builds and appends a <see cref="DevToolsLogRecord"/>.
    /// </summary>
    /// <param name="level">The severity level.</param>
    /// <param name="message">The message text.</param>
    /// <param name="source">The logical source name.</param>
    /// <param name="category">An optional category or area name.</param>
    /// <param name="exception">An optional exception instance.</param>
    /// <param name="properties">Optional structured key-value properties.</param>
    /// <param name="visualSource">An optional visual or logical element to link weakly.</param>
    void Log(
        DevToolsLogLevel level,
        string message,
        string source = "App",
        string? category = null,
        Exception? exception = null,
        IReadOnlyList<KeyValuePair<string, object?>>? properties = null,
        object? visualSource = null);

    /// <summary>
    /// Registers a pluggable log source and returns a handle that unregisters it when disposed.
    /// Unregistering a custom source or disposing the DevTools session calls <see cref="IDevToolsLogSource.Stop"/>
    /// only; the caller retains ownership of disposing the custom source instance.
    /// </summary>
    /// <param name="source">The log source to register.</param>
    /// <returns>An <see cref="IDisposable"/> handle that removes the source when disposed.</returns>
    IDisposable RegisterSource(IDevToolsLogSource source);

    /// <summary>
    /// Stops and removes a previously registered log source without calling <see cref="IDisposable.Dispose"/>
    /// on the custom source instance.
    /// </summary>
    /// <param name="source">The log source to remove.</param>
    /// <returns><see langword="true"/> if the source was found and removed; otherwise <see langword="false"/>.</returns>
    bool UnregisterSource(IDevToolsLogSource source);

    /// <summary>
    /// Removes all retained log records from the ring buffer.
    /// </summary>
    void Clear();
}
