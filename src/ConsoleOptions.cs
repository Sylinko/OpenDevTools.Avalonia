namespace OpenDevTools.Avalonia;

/// <summary>
/// Configures the Console structured log collector and its built-in sources for a DevTools session.
/// </summary>
public sealed class ConsoleOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether log capture begins immediately on attach
    /// or only while the DevTools window is open. Defaults to <c>true</c>.
    /// </summary>
    public bool CaptureOnAttach { get; set; } = true;

    /// <summary>
    /// Gets or sets the default maximum number of log records retained per severity level.
    /// Persisted and runtime values are clamped to <c>100</c>–<c>200,000</c> per level.
    /// Defaults to <c>10,000</c> per level.
    /// </summary>
    public int MaxLogCount { get; set; } = 10_000;

    /// <summary>
    /// Gets or sets a value indicating whether the built-in Avalonia <c>Logger.Sink</c> source is enabled
    /// when no persisted user preference exists. Defaults to <c>true</c>.
    /// </summary>
    public bool CaptureAvaloniaLogger { get; set; } = true;

    /// <summary>
    /// Gets or sets the default minimum level captured by the built-in Avalonia logger source
    /// when no persisted user preference exists. Defaults to <see cref="DevToolsLogLevel.Warning"/>.
    /// </summary>
    public DevToolsLogLevel AvaloniaLoggerMinLevel { get; set; } = DevToolsLogLevel.Warning;

    /// <summary>
    /// Gets or sets a value indicating whether the built-in <c>System.Diagnostics.Trace</c> source is enabled
    /// when no persisted user preference exists. Defaults to <c>true</c>.
    /// </summary>
    public bool CaptureSystemTrace { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the built-in standard output/error tee source is enabled
    /// when no persisted user preference exists. Defaults to <c>false</c>.
    /// </summary>
    public bool CaptureStandardOutput { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the built-in <c>TaskScheduler.UnobservedTaskException</c>
    /// passive observer source is enabled when no persisted user preference exists. Defaults to <c>true</c>.
    /// </summary>
    public bool CaptureUnobservedTaskExceptions { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether consecutive identical log records are coalesced into a single
    /// entry with a repeat counter when no persisted user preference exists. Defaults to <c>true</c>.
    /// </summary>
    public bool GroupConsecutiveDuplicates { get; set; } = true;

    /// <summary>
    /// Gets or sets the default glob capture filter applied before formatting in the built-in Avalonia logger
    /// source and before buffering for all sources when no persisted user preference exists. Rules may be separated
    /// by newlines, commas, or semicolons; prefix a rule with <c>-</c> or <c>!</c> to exclude it and use <c>#</c>
    /// for full-line or inline comments (e.g. <c>-Avalonia/Visual</c>). Wildcards <c>*</c> and <c>?</c> match
    /// case-insensitively against <c>Source/Category</c>, <c>Source</c>, and <c>Category</c>. If any include rule
    /// is present, only entries matching an include rule (and no exclude rule) are captured.
    /// Defaults to <see cref="string.Empty"/> (capture all enabled sources).
    /// </summary>
    public string CaptureFilter { get; set; } = string.Empty;

    /// <summary>
    /// Gets the collection of additional custom log sources to register when DevTools attaches.
    /// Any <see langword="null"/> entries are ignored.
    /// </summary>
    public IList<IDevToolsLogSource> Sources { get; } = [];
}
