namespace ClassicDiagnostics.Avalonia;

/// <summary>
/// Configures the routed event flight recorder attached to a DevTools session.
/// </summary>
public sealed class EventRecorderOptions
{
    /// <summary>
    /// Gets or sets the initial recording mode used when no persisted user preference exists.
    /// Defaults to <see cref="EventRecorderMode.Smart"/>.
    /// </summary>
    public EventRecorderMode InitialMode { get; set; } = EventRecorderMode.Smart;

    /// <summary>
    /// Gets or sets a value indicating whether event recording begins immediately on attach
    /// or only while the DevTools window is open. Defaults to <c>true</c>.
    /// </summary>
    public bool RecordOnAttach { get; set; } = true;

    /// <summary>
    /// Gets or sets the default maximum number of events retained in the ring buffer.
    /// Defaults to <c>10,000</c>.
    /// </summary>
    public int MaxEventCount { get; set; } = 10_000;

    /// <summary>
    /// Gets or sets the default soft memory budget (in megabytes) for retained events.
    /// A value of <c>0</c> disables the memory budget limit. Defaults to <c>16</c>.
    /// </summary>
    public int MaxMemoryMegabytes { get; set; } = 16;

    /// <summary>
    /// Gets or sets the time window used to coalesce consecutive high-frequency events
    /// in <see cref="EventRecorderMode.Smart"/> mode. Defaults to 150 ms.
    /// </summary>
    public TimeSpan HighFrequencyCoalesceWindow { get; set; } = TimeSpan.FromMilliseconds(150);

    /// <summary>
    /// Gets or sets the maximum wall-clock span of a single coalesced high-frequency burst
    /// in <see cref="EventRecorderMode.Smart"/> mode. Defaults to 500 ms.
    /// </summary>
    public TimeSpan HighFrequencyMaxCoalesceSpan { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Gets or sets a value indicating whether high-frequency pointer events are captured
    /// (and coalesced) in <see cref="EventRecorderMode.Smart"/> mode when no persisted preference exists.
    /// Defaults to <c>true</c>.
    /// </summary>
    public bool CaptureHighFrequencyInSmartMode { get; set; } = true;
}
