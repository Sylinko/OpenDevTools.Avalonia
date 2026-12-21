namespace OpenDevTools.Avalonia;

/// <summary>
/// Specifies the top-level diagnostic views available in DevTools.
/// </summary>
public enum DevToolsViewKind
{
    /// <summary>
    /// Elements tree, properties, and styles inspector.
    /// </summary>
    Elements,

    /// <summary>
    /// Recorded runtime edits, source preview, and export view.
    /// </summary>
    Changes,

    /// <summary>
    /// Routed events tracer view.
    /// </summary>
    Events,

    /// <summary>
    /// Runtime console and structured log viewer.
    /// </summary>
    Console,

    /// <summary>
    /// Configured keyboard shortcuts reference view.
    /// </summary>
    HotKeys,

    /// <summary>
    /// DevTools preferences and overlay toggles view.
    /// </summary>
    Settings,
}