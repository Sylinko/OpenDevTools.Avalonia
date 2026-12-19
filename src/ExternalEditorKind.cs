namespace ClassicDiagnostics.Avalonia;

/// <summary>
/// Identifies the external editor used by DevTools when navigating to a source file location.
/// </summary>
public enum ExternalEditorKind
{
    /// <summary>
    /// Automatically detects the hosting IDE from environment variables and ancestor processes.
    /// </summary>
    AutoDetect,

    /// <summary>
    /// JetBrains Rider (<c>--line</c> / <c>--column</c>).
    /// </summary>
    Rider,

    /// <summary>
    /// Visual Studio Code (<c>-g</c> or <c>vscode://</c> URI fallback).
    /// </summary>
    VisualStudioCode,

    /// <summary>
    /// Cursor editor (<c>-g</c> or <c>cursor://</c> URI fallback).
    /// </summary>
    Cursor,

    /// <summary>
    /// Microsoft Visual Studio (<c>/Edit</c> and <c>Edit.GoTo</c>).
    /// </summary>
    VisualStudio,

    /// <summary>
    /// Opens the file with the operating system default handler.
    /// </summary>
    SystemDefault,

    /// <summary>
    /// Launches a user-configured executable and argument template.
    /// </summary>
    Custom,

    /// <summary>
    /// Opens a user-configured URL protocol template (for example <c>vscode://file/{file}:{line}:{column}</c>)
    /// via the operating system protocol handler.
    /// </summary>
    CustomUrl,
}
