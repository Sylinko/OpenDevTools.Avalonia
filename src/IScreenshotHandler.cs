namespace ClassicDiagnostics.Avalonia;

/// <summary>
/// Defines a handler for capturing a screenshot of an inspected control.
/// </summary>
public interface IScreenshotHandler
{
    /// <summary>
    /// Captures a screenshot of the specified control.
    /// </summary>
    /// <param name="control">The control to capture.</param>
    /// <returns>A task representing the asynchronous capture operation.</returns>
    Task Take(Control control);
}