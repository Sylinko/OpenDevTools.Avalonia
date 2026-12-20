namespace ClassicDiagnostics.Avalonia;

/// <summary>
/// Controls how mouse wheel gestures interact with the DevTools timeline strip.
/// </summary>
public enum TimelineWheelMode
{
    /// <summary>
    /// Scrolling the wheel zooms around the pointer; Shift+wheel or middle-drag pans.
    /// </summary>
    Zoom,

    /// <summary>
    /// Scrolling the wheel pans horizontally; Ctrl+wheel zooms around the pointer.
    /// </summary>
    Pan,
}
