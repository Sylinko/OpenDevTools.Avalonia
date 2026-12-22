namespace OpenDevTools.Avalonia;

/// <summary>
/// Configures the routed event flight recorder attached to a DevTools session.
/// </summary>
public sealed class EventRecorderOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether routed event capture is enabled when no persisted
    /// user preference exists. Defaults to <c>true</c>.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether event recording begins immediately on attach
    /// or only while the DevTools window is open. Defaults to <c>true</c>.
    /// </summary>
    public bool RecordOnAttach { get; set; } = true;

    /// <summary>
    /// Gets or sets the default maximum number of events retained in the ring buffer.
    /// Persisted and runtime values are clamped to <c>100</c>–<c>200,000</c>. Defaults to <c>10,000</c>.
    /// </summary>
    public int MaxEventCount { get; set; } = 10_000;

    /// <summary>
    /// Gets or sets the default soft memory budget (in megabytes) for retained events.
    /// Persisted and runtime values are clamped to <c>0</c>–<c>512</c>.
    /// A value of <c>0</c> disables the memory budget limit. Defaults to <c>16</c>.
    /// </summary>
    public int MaxMemoryMegabytes { get; set; } = 16;

    /// <summary>
    /// Gets or sets the time window used to coalesce consecutive high-frequency events when
    /// <see cref="GroupDuplicates"/> is enabled. Values less than or equal to <see cref="TimeSpan.Zero"/>
    /// disable coalescing. Defaults to 150 ms.
    /// </summary>
    public TimeSpan HighFrequencyCoalesceWindow { get; set; } = TimeSpan.FromMilliseconds(150);

    /// <summary>
    /// Gets or sets the maximum wall-clock span of a single coalesced high-frequency burst when
    /// <see cref="GroupDuplicates"/> is enabled. Values less than or equal to <see cref="TimeSpan.Zero"/>
    /// allow an unlimited burst span. Defaults to 500 ms.
    /// </summary>
    public TimeSpan HighFrequencyMaxCoalesceSpan { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Gets or sets a value indicating whether consecutive identical high-frequency routed events
    /// are coalesced into a single entry with a repeat counter when no persisted preference exists.
    /// Defaults to <c>true</c>.
    /// </summary>
    public bool GroupDuplicates { get; set; } = true;

    /// <summary>
    /// Gets or sets the default glob capture filter applied before routed event subscriptions are created
    /// when no persisted user preference exists. Rules may be separated by newlines, commas, or semicolons;
    /// prefix a rule with <c>-</c> or <c>!</c> to exclude it and use <c>#</c> for full-line or inline comments
    /// (e.g. <c>-InputElement.PointerMoved</c>). Wildcards <c>*</c> and <c>?</c> match case-insensitively against
    /// <c>OwnerType.Name.EventName</c>, <c>EventName</c>, and <c>OwnerType.Name</c>. If any include rule is present,
    /// only events matching an include rule (and no exclude rule) are subscribed.
    /// Defaults to <see cref="string.Empty"/> (capture all registered events).
    /// </summary>
    public string CaptureFilter { get; set; } = string.Empty;
}
