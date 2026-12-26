using System.Runtime.InteropServices;

namespace OpenDevTools.Avalonia.Common;

/// <summary>
/// Provides a set of static methods for creating <see cref="IDisposable"/> objects.
/// </summary>
internal static class Disposable
{
    /// <summary>
    /// A disposable that invokes a specified action when disposed.
    /// </summary>
    private sealed class AnonymousDisposable(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;

        public void Dispose()
        {
            var dispose = Interlocked.Exchange(ref _dispose, null);
            dispose?.Invoke();
        }
    }

    /// <summary>
    /// A disposable that invokes a specified action when disposed, with a state parameter.
    /// </summary>
    /// <param name="state"></param>
    /// <param name="dispose"></param>
    /// <typeparam name="TState"></typeparam>
    private sealed class AnonymousDisposable<TState>(TState state, Action<TState> dispose) : IDisposable
    {
        private TState _state = state;
        private Action<TState>? _dispose = dispose;

        public void Dispose()
        {
            var dispose = Interlocked.Exchange(ref _dispose, null);
            if (dispose is null)
            {
                return;
            }

            var state = _state;
            MemoryMarshal.CreateSpan(ref _state, 1).Clear();
            dispose(state);
        }
    }

    /// <summary>
    /// Represents a disposable that does nothing on disposal.
    /// </summary>
    private sealed class EmptyDisposable : IDisposable
    {
        /// <summary>
        /// Singleton default disposable.
        /// </summary>
        public static readonly EmptyDisposable Instance = new();

        private EmptyDisposable()
        {
        }

        /// <summary>
        /// Does nothing.
        /// </summary>
        public void Dispose()
        {
            // no op
        }
    }

    /// <summary>
    /// Gets the disposable that does nothing when disposed.
    /// </summary>
    public static IDisposable Empty => EmptyDisposable.Instance;

    /// <summary>
    /// Creates a disposable object that invokes the specified action when disposed.
    /// </summary>
    /// <param name="dispose">Action to run during the first call to <see cref="IDisposable.Dispose"/>. The action is guaranteed to be run at most once.</param>
    /// <returns>The disposable object that runs the given action upon disposal.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dispose"/> is <c>null</c>.</exception>
    public static IDisposable Create(Action dispose)
    {
        ArgumentNullException.ThrowIfNull(dispose);
        return new AnonymousDisposable(dispose);
    }

    /// <summary>
    /// Creates a disposable object that invokes the specified action when disposed.
    /// </summary>
    /// <param name="state">The state to be passed to the action.</param>
    /// <param name="dispose">Action to run during the first call to <see cref="IDisposable.Dispose"/>. The action is guaranteed to be run at most once.</param>
    /// <returns>The disposable object that runs the given action upon disposal.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dispose"/> is <c>null</c>.</exception>
    public static IDisposable Create<TState>(TState state, Action<TState> dispose)
    {
        ArgumentNullException.ThrowIfNull(dispose);
        return new AnonymousDisposable<TState>(state, dispose);
    }
}