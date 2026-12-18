namespace ClassicDiagnostics.Avalonia.Common;

internal sealed class ActionDisposable(Action onDispose) : IDisposable
{
    public static IDisposable Empty { get; } = new EmptyDisposable();

    private Action? _onDispose = onDispose;

    public void Dispose()
    {
        var action = Interlocked.Exchange(ref _onDispose, null);
        action?.Invoke();
    }

    private sealed class EmptyDisposable : IDisposable
    {
        public void Dispose()
        {
        }
    }
}