using System.Diagnostics;

namespace OpenDevTools.Avalonia.Services.Console;

internal sealed class SystemTraceLogSource : IDevToolsLogSource
{
    public const string SourceName = "Trace";

    private static readonly Lock ListenerLock = new();

    private readonly Lock _stateLock = new();
    private DevToolsTraceListener? _listener;
    private bool _isDisposed;

    public string Name => SourceName;

    public string DisplayName => "System.Diagnostics.Trace";

    public string Description => "Captures Trace.WriteLine, TraceEvent, TraceSource, and Assert failures.";

    public bool IsRunning
    {
        get
        {
            lock (_stateLock)
            {
                return _listener is not null;
            }
        }
    }

    public void Start(IDevToolsLogCollector collector)
    {
        ArgumentNullException.ThrowIfNull(collector);

        lock (_stateLock)
        {
            if (_isDisposed || _listener is not null)
            {
                return;
            }

            var listener = new DevToolsTraceListener(collector);
            _listener = listener;
            lock (ListenerLock)
            {
                Trace.Listeners.Add(listener);
            }
        }
    }

    public void Stop()
    {
        DevToolsTraceListener? listener;
        lock (_stateLock)
        {
            listener = _listener;
            _listener = null;
        }

        if (listener is null)
        {
            return;
        }

        listener.FlushPending();
        listener.Deactivate();
        lock (ListenerLock)
        {
            Trace.Listeners.Remove(listener);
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

    private sealed class DevToolsTraceListener(IDevToolsLogCollector collector) : TraceListener("OpenDevTools.ConsoleTrace")
    {
        [ThreadStatic]
        private static int s_reentrancyDepth;

        private readonly LineBufferedSplitter _splitter = new();
        private int _isActive = 1;

        public void Deactivate() => Volatile.Write(ref _isActive, 0);

        public void FlushPending()
        {
            if (_splitter.FlushPending() is { } flushed)
            {
                Emit(DevToolsLogLevel.Information, null, flushed, null);
            }
        }

        public override void Write(string? message)
        {
            if (message is null || Volatile.Read(ref _isActive) == 0 || s_reentrancyDepth > 0)
            {
                return;
            }

            EmitLines(_splitter.Append(message.AsSpan()));
        }

        public override void WriteLine(string? message)
        {
            if (Volatile.Read(ref _isActive) == 0 || s_reentrancyDepth > 0)
            {
                return;
            }

            EmitLines(_splitter.Append(message is null ? ReadOnlySpan<char>.Empty : message.AsSpan(), appendNewline: true));
        }

        public override void WriteLine(string? message, string? category)
        {
            if (Volatile.Read(ref _isActive) == 0 || s_reentrancyDepth > 0)
            {
                return;
            }

            Emit(DevToolsLogLevel.Information, category, message ?? string.Empty, null);
        }

        public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message)
        {
            if (Volatile.Read(ref _isActive) == 0 || s_reentrancyDepth > 0)
            {
                return;
            }

            var props = id != 0 ? new[] { new KeyValuePair<string, object?>("EventId", id) } : null;
            Emit(MapTraceEventType(eventType), source, message ?? string.Empty, props);
        }

        public override void TraceEvent(
            TraceEventCache? eventCache,
            string source,
            TraceEventType eventType,
            int id,
            string? format,
            params object?[]? args)
        {
            if (Volatile.Read(ref _isActive) == 0 || s_reentrancyDepth > 0)
            {
                return;
            }

            string text;
            if (string.IsNullOrEmpty(format))
            {
                text = string.Empty;
            }
            else if (args is { Length: > 0 })
            {
                try
                {
                    text = string.Format(CultureInfo.InvariantCulture, format, args);
                }
                catch (FormatException)
                {
                    text = format;
                }
            }
            else
            {
                text = format;
            }

            var props = id != 0 ? new[] { new KeyValuePair<string, object?>("EventId", id) } : null;
            Emit(MapTraceEventType(eventType), source, text, props);
        }

        public override void TraceData(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, object? data)
        {
            if (Volatile.Read(ref _isActive) == 0 || s_reentrancyDepth > 0)
            {
                return;
            }

            var text = AvaloniaLogMessageFormatter.SafeFormatValue(data);
            var props = id != 0 ? new[] { new KeyValuePair<string, object?>("EventId", id) } : null;
            Emit(MapTraceEventType(eventType), source, text, props, data as Exception);
        }

        public override void TraceData(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, params object?[]? data)
        {
            if (Volatile.Read(ref _isActive) == 0 || s_reentrancyDepth > 0)
            {
                return;
            }

            Exception? ex = null;
            string text;
            if (data is null || data.Length == 0)
            {
                text = string.Empty;
            }
            else
            {
                var parts = new string[data.Length];
                for (var i = 0; i < data.Length; i++)
                {
                    if (ex is null && data[i] is Exception candidate)
                    {
                        ex = candidate;
                    }

                    parts[i] = AvaloniaLogMessageFormatter.SafeFormatValue(data[i]);
                }

                text = string.Join(", ", parts);
            }

            var props = id != 0 ? new[] { new KeyValuePair<string, object?>("EventId", id) } : null;
            Emit(MapTraceEventType(eventType), source, text, props, ex);
        }

        public override void Fail(string? message, string? detailMessage)
        {
            if (Volatile.Read(ref _isActive) == 0 || s_reentrancyDepth > 0)
            {
                return;
            }

            var props = !string.IsNullOrEmpty(detailMessage) ? new[] { new KeyValuePair<string, object?>("Detail", detailMessage) } : null;
            Emit(DevToolsLogLevel.Error, "Assert", message ?? "Assertion failed", props);
        }

        private void EmitLines(List<string>? lines)
        {
            if (lines is null)
            {
                return;
            }

            foreach (var line in lines)
            {
                Emit(DevToolsLogLevel.Information, null, line, null);
            }
        }

        private void Emit(
            DevToolsLogLevel level,
            string? category,
            string message,
            IReadOnlyList<KeyValuePair<string, object?>>? properties,
            Exception? exception = null)
        {
            if (s_reentrancyDepth > 0 || Volatile.Read(ref _isActive) == 0)
            {
                return;
            }

            s_reentrancyDepth++;
            try
            {
                collector.Write(
                    new DevToolsLogRecord
                    {
                        Timestamp = DateTimeOffset.UtcNow,
                        Level = level,
                        Source = SourceName,
                        Category = category,
                        Message = message,
                        Exception = exception,
                        Properties = properties,
                        ThreadId = Environment.CurrentManagedThreadId,
                    });
            }
            catch
            {
                // Suppress listener errors to avoid destabilizing host Trace pipelines.
            }
            finally
            {
                s_reentrancyDepth--;
            }
        }

        private static DevToolsLogLevel MapTraceEventType(TraceEventType eventType) => eventType switch
        {
            TraceEventType.Critical => DevToolsLogLevel.Fatal,
            TraceEventType.Error => DevToolsLogLevel.Error,
            TraceEventType.Warning => DevToolsLogLevel.Warning,
            TraceEventType.Information => DevToolsLogLevel.Information,
            TraceEventType.Verbose => DevToolsLogLevel.Verbose,
            _ => DevToolsLogLevel.Debug,
        };
    }
}
