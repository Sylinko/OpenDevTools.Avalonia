namespace OpenDevTools.Avalonia;

/// <summary>
/// Represents a pluggable log source that feeds records into an <see cref="IDevToolsLogCollector"/>.
/// For custom sources registered via <see cref="ConsoleOptions.Sources"/> or
/// <see cref="IDevToolsLogCollector.RegisterSource"/>, the collector calls <see cref="Stop"/> on unregister
/// or session teardown and leaves calling <see cref="IDisposable.Dispose"/> to the caller.
/// </summary>
public interface IDevToolsLogSource : IDisposable
{
    /// <summary>
    /// Gets the stable machine identifier for this source (for example, <c>"Avalonia"</c> or <c>"Serilog"</c>).
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Gets the human-readable display name shown in the DevTools UI.
    /// </summary>
    string DisplayName { get; }

    /// <summary>
    /// Gets an optional description of what this source captures.
    /// </summary>
    string? Description { get; }

    /// <summary>
    /// Gets a value indicating whether the source is currently capturing and forwarding logs.
    /// </summary>
    bool IsRunning { get; }

    /// <summary>
    /// Starts capturing logs and writing them to the specified <paramref name="collector"/>.
    /// </summary>
    /// <param name="collector">The collector that receives emitted log records.</param>
    void Start(IDevToolsLogCollector collector);

    /// <summary>
    /// Stops capturing logs and releases any active hooks while remaining safe to restart later.
    /// </summary>
    void Stop();
}
