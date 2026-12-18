namespace ClassicDiagnostics.Avalonia;

/// <summary>
/// Defines keyboard shortcuts recognized by DevTools across host windows.
/// </summary>
public class HotKeyConfiguration
{
    /// <summary>
    /// Freezes refreshing the Value Frames inspector for the selected control.
    /// </summary>
    public KeyGesture ValueFramesFreeze { get; init; } = new(Key.S, KeyModifiers.Alt);

    /// <summary>
    /// Resumes refreshing the Value Frames inspector for the selected control.
    /// </summary>
    public KeyGesture ValueFramesUnfreeze { get; init; } = new(Key.D, KeyModifiers.Alt);

    /// <summary>
    /// Inspects the hovered control under the pointer in the Elements view.
    /// </summary>
    public KeyGesture InspectHoveredControl { get; init; } = new(Key.None, KeyModifiers.Shift | KeyModifiers.Control);

    /// <summary>
    /// Toggles popup freezing, preventing host popups from closing on light-dismiss or deactivation.
    /// </summary>
    public KeyGesture TogglePopupFreeze { get; init; } = new(Key.F, KeyModifiers.Alt | KeyModifiers.Control);

    /// <summary>
    /// Toggles freezing the global animation clock while keeping DevTools responsive.
    /// </summary>
    public KeyGesture ToggleTimeFreeze { get; init; } = new(Key.Space, KeyModifiers.Alt | KeyModifiers.Control);

    /// <summary>
    /// Captures a screenshot of the currently selected control.
    /// </summary>
    public KeyGesture ScreenshotSelectedControl { get; init; } = new(Key.F8);
}