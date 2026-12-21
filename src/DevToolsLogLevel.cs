namespace OpenDevTools.Avalonia;

/// <summary>
/// Specifies the severity level of a log entry displayed in the DevTools Console.
/// </summary>
public enum DevToolsLogLevel
{
    /// <summary>
    /// Extremely detailed diagnostic messages.
    /// </summary>
    Verbose = 0,

    /// <summary>
    /// Internal debugging information useful during development.
    /// </summary>
    Debug = 1,

    /// <summary>
    /// General informational events highlighting application flow.
    /// </summary>
    Information = 2,

    /// <summary>
    /// Unexpected or potentially harmful events that do not stop execution.
    /// </summary>
    Warning = 3,

    /// <summary>
    /// Errors and exceptions representing failed operations.
    /// </summary>
    Error = 4,

    /// <summary>
    /// Critical failures causing application or subsystem termination.
    /// </summary>
    Fatal = 5,
}
