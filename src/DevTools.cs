using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using OpenDevTools.Avalonia.Services;

namespace OpenDevTools.Avalonia;

/// <summary>
/// Provides entry points for attaching OpenDevTools to an Avalonia application.
/// </summary>
public static class DevTools
{
    private static readonly ConditionalWeakTable<Application, DevToolsSession> AttachedSessions = new();

    /// <summary>
    /// Attaches singleton DevTools to an <see cref="Application"/>, to be opened with the configured gesture.
    /// If DevTools is already attached to the same application, the previous session is disposed and replaced.
    /// </summary>
    /// <param name="application">The Avalonia application instance.</param>
    /// <param name="options">Optional DevTools configuration.</param>
    /// <returns>An <see cref="IDisposable"/> handle that detaches DevTools when disposed.</returns>
    [RequiresUnreferencedCode("OpenDevTools.Avalonia relies on reflection and internal Avalonia APIs for live inspection. Guard AttachDevTools with #if DEBUG when publishing trimmed or NativeAOT applications.")]
    public static IDisposable AttachDevTools(this Application application, DevToolsOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(application);

        if (Design.IsDesignMode)
        {
            return Disposable.Empty;
        }

        Dispatcher.UIThread.VerifyAccess();

        if (AttachedSessions.TryGetValue(application, out var existing))
        {
            AttachedSessions.Remove(application);
            existing.Dispose();
        }

        var session = new DevToolsSession(
            application,
            options ?? new DevToolsOptions(),
            onDisposed: disposedSession =>
            {
                if (AttachedSessions.TryGetValue(application, out var current) && ReferenceEquals(current, disposedSession))
                {
                    AttachedSessions.Remove(application);
                }
            });
        AttachedSessions.Add(application, session);

        return new SessionHandle(session);
    }

    private sealed class SessionHandle(DevToolsSession session) : IDisposable
    {
        private bool _isDisposed;

        public void Dispose()
        {
            Dispatcher.UIThread.VerifyAccess();

            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            session.Dispose();
        }
    }

    /// <summary>
    /// Opens or activates the attached DevTools window for the specified <see cref="Application"/>.
    /// </summary>
    /// <param name="application">The Avalonia application instance.</param>
    /// <param name="initialView">An optional diagnostic view to select when opening or activating DevTools.</param>
    /// <returns><see langword="true"/> if a DevTools session was attached and activated; otherwise <see langword="false"/>.</returns>
    public static bool OpenDevTools(this Application application, DevToolsViewKind? initialView = null)
    {
        ArgumentNullException.ThrowIfNull(application);
        Dispatcher.UIThread.VerifyAccess();

        if (!AttachedSessions.TryGetValue(application, out var session))
        {
            return false;
        }

        return session.ShowOrActivate(initialView);
    }

    /// <summary>
    /// Gets the thread-safe <see cref="IDevToolsLogCollector"/> attached to the specified <see cref="Application"/>,
    /// or <see langword="null"/> if DevTools is not currently attached.
    /// </summary>
    /// <param name="application">The Avalonia application instance.</param>
    /// <returns>The active log collector, or <see langword="null"/> when detached.</returns>
    public static IDevToolsLogCollector? GetDevToolsLogCollector(this Application application)
    {
        ArgumentNullException.ThrowIfNull(application);
        return AttachedSessions.TryGetValue(application, out var session) ? session.LogCollector : null;
    }
}