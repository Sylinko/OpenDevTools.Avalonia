using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Services;

namespace ClassicDiagnostics.Avalonia;

/// <summary>
/// Provides entry points for attaching ClassicDiagnostics DevTools to an Avalonia application.
/// </summary>
public static class DevTools
{
    /// <summary>
    /// Attaches singleton DevTools to an <see cref="Application"/>, to be opened with the configured gesture.
    /// </summary>
    /// <param name="application">The Avalonia application instance.</param>
    /// <param name="options">Optional DevTools configuration.</param>
    /// <returns>An <see cref="IDisposable"/> handle that detaches DevTools when disposed.</returns>
    public static IDisposable AttachDevTools(this Application application, DevToolsOptions? options = null)
    {
        return Design.IsDesignMode
            ? ActionDisposable.Empty
            : new DevToolsSession(application, options ?? new DevToolsOptions());
    }
}