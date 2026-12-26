namespace OpenDevTools.Avalonia.Services.Console;

internal sealed class UnobservedTaskExceptionLogSource : IDevToolsLogSource
{
    public const string SourceName = "TaskScheduler";

    private readonly Lock _stateLock = new();
    private IDevToolsLogCollector? _collector;
    private bool _isRunning;
    private bool _isDisposed;

    public string Name => SourceName;

    public string DisplayName => "Unobserved Task Exceptions";

    public string Description => "Passively logs TaskScheduler.UnobservedTaskException without calling SetObserved().";

    public bool IsRunning
    {
        get
        {
            lock (_stateLock)
            {
                return _isRunning;
            }
        }
    }

    public void Start(IDevToolsLogCollector collector)
    {
        ArgumentNullException.ThrowIfNull(collector);

        lock (_stateLock)
        {
            if (_isDisposed || _isRunning)
            {
                return;
            }

            _collector = collector;
            _isRunning = true;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        }
    }

    public void Stop()
    {
        lock (_stateLock)
        {
            if (!_isRunning)
            {
                return;
            }

            _isRunning = false;
            _collector = null;
            TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        }
    }

    public void Dispose()
    {
        lock (_stateLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
        }

        Stop();
    }

    // Intentionally passive: never calls e.SetObserved().
    internal void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        IDevToolsLogCollector? collector;
        lock (_stateLock)
        {
            if (!_isRunning)
            {
                return;
            }

            collector = _collector;
        }

        if (collector is null)
        {
            return;
        }

        try
        {
            var aggregate = e.Exception;
            var flattened = aggregate.Flatten();
            var primary = flattened.InnerExceptions.Count == 1 ? flattened.InnerExceptions[0] : aggregate;

            var properties = new KeyValuePair<string, object?>[]
            {
                new("ExceptionType", primary.GetType().FullName ?? primary.GetType().Name),
                new("InnerCount", flattened.InnerExceptions.Count),
            };

            collector.Write(
                new DevToolsLogRecord
                {
                    Timestamp = DateTimeOffset.UtcNow,
                    Level = DevToolsLogLevel.Error,
                    Source = SourceName,
                    Category = "UnobservedTaskException",
                    Message = primary.Message,
                    Exception = aggregate,
                    Properties = properties,
                    ThreadId = Environment.CurrentManagedThreadId,
                });
        }
        catch
        {
            // Never allow diagnostic capture errors to crash the GC finalizer thread.
        }
    }
}
