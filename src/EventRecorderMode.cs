namespace ClassicDiagnostics.Avalonia;

/// <summary>
/// Controls how DevTools records routed events across the application.
/// </summary>
public enum EventRecorderMode
{
    /// <summary>
    /// Event recording is disabled and no routed event subscriptions are active.
    /// </summary>
    Off,

    /// <summary>
    /// Keeps event recording active with high-frequency event coalescing.
    /// </summary>
    Smart,

    /// <summary>
    /// Records every routed event individually without coalescing.
    /// </summary>
    All,
}
