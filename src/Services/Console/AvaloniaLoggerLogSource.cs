using System.Diagnostics.CodeAnalysis;
using Avalonia.Logging;
using Avalonia.LogicalTree;
using OpenDevTools.Avalonia.Internals;

namespace OpenDevTools.Avalonia.Services.Console;

internal sealed class AvaloniaLoggerLogSource(DevToolsLogLevel minLevel = DevToolsLogLevel.Warning, CaptureFilter? captureFilter = null)
    : IDevToolsLogSource
{
    public const string SourceName = "Avalonia";

    private static readonly Lock SinkLock = new();

    private readonly Lock _stateLock = new();
    private TeeLogSink? _teeSink;
    private ILogSink? _previousSink;
    private int _minLevel = (int)minLevel;
    private volatile CaptureFilter _captureFilter = captureFilter ?? CaptureFilter.Empty;
    private bool _isDisposed;

    public string Name => SourceName;

    public string DisplayName => "Avalonia Logger";

    public string Description => "Captures Avalonia binding, layout, rendering, and platform log events.";

    public DevToolsLogLevel MinLevel
    {
        get => (DevToolsLogLevel)Volatile.Read(ref _minLevel);
        set => Volatile.Write(ref _minLevel, (int)value);
    }

    [AllowNull]
    public CaptureFilter CaptureFilter
    {
        get => _captureFilter;
        set => _captureFilter = value ?? CaptureFilter.Empty;
    }

    public bool IsRunning
    {
        get
        {
            lock (_stateLock)
            {
                return _teeSink is not null;
            }
        }
    }

    public void Start(IDevToolsLogCollector collector)
    {
        ArgumentNullException.ThrowIfNull(collector);

        lock (_stateLock)
        {
            if (_isDisposed || _teeSink is not null)
            {
                return;
            }

            lock (SinkLock)
            {
                _previousSink = Logger.Sink;
                _teeSink = new TeeLogSink(this, _previousSink, collector);
                Logger.Sink = _teeSink;
            }
        }
    }

    public void Stop()
    {
        lock (_stateLock)
        {
            var tee = _teeSink;
            var previous = _previousSink;
            _teeSink = null;
            _previousSink = null;
            if (tee is null)
            {
                return;
            }

            tee.Deactivate();
            lock (SinkLock)
            {
                if (ReferenceEquals(Logger.Sink, tee))
                {
                    Logger.Sink = previous;
                }
            }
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

    private static DevToolsLogLevel MapLevel(LogEventLevel level) => level switch
    {
        LogEventLevel.Verbose => DevToolsLogLevel.Verbose,
        LogEventLevel.Debug => DevToolsLogLevel.Debug,
        LogEventLevel.Information => DevToolsLogLevel.Information,
        LogEventLevel.Warning => DevToolsLogLevel.Warning,
        LogEventLevel.Error => DevToolsLogLevel.Error,
        LogEventLevel.Fatal => DevToolsLogLevel.Fatal,
        _ => DevToolsLogLevel.Information,
    };

    private static bool ShouldIgnoreSource(object? source)
    {
        if (source is null)
        {
            return false;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            return AvaloniaInternals.DoesBelongToDevTools(source);
        }

        return AvaloniaInternals.TryGetKnownOwnership(source, out var isDevTools) && isDevTools;
    }

    private static string SafeDescribeSource(object source)
    {
        var typeName = source.GetType().Name;
        if (source is StyledElement { Name: { Length: > 0 } name })
        {
            return $"{typeName}#{name}";
        }

        return typeName;
    }

    private sealed class TeeLogSink(
        AvaloniaLoggerLogSource owner,
        ILogSink? previousSink,
        IDevToolsLogCollector collector
    ) : ILogSink
    {
        [ThreadStatic]
        private static bool s_isWriting;

        private int _isActive = 1;

        public void Deactivate() => Volatile.Write(ref _isActive, 0);

        public bool IsEnabled(LogEventLevel level, string area)
        {
            if (previousSink?.IsEnabled(level, area) == true)
            {
                return true;
            }

            return Volatile.Read(ref _isActive) != 0 &&
                !AvaloniaInternals.IsSuppressingDevToolsLogs &&
                !collector.IsPaused &&
                MapLevel(level) >= owner.MinLevel &&
                owner.CaptureFilter.IsAllowedPair(SourceName, '/', area);
        }

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate)
        {
            if (previousSink?.IsEnabled(level, area) == true)
            {
                previousSink.Log(level, area, source, messageTemplate);
            }

            Capture(level, area, source, messageTemplate, null);
        }

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
        {
            if (previousSink?.IsEnabled(level, area) == true)
            {
                previousSink.Log(level, area, source, messageTemplate, propertyValues);
            }

            Capture(level, area, source, messageTemplate, propertyValues);
        }

        private void Capture(LogEventLevel level, string area, object? source, string messageTemplate, object?[]? propertyValues)
        {
            if (s_isWriting ||
                AvaloniaInternals.IsSuppressingDevToolsLogs ||
                Volatile.Read(ref _isActive) == 0 ||
                collector.IsPaused)
            {
                return;
            }

            var mappedLevel = MapLevel(level);
            if (mappedLevel < owner.MinLevel ||
                !owner.CaptureFilter.IsAllowedPair(SourceName, '/', area) ||
                ShouldIgnoreSource(source))
            {
                return;
            }

            s_isWriting = true;
            try
            {
                var formatted = AvaloniaLogMessageFormatter.Format(messageTemplate, propertyValues);
                List<KeyValuePair<string, object?>>? props = null;
                if (formatted.Properties is not null)
                {
                    props = [.. formatted.Properties];
                }

                if (source is not null)
                {
                    props ??= new List<KeyValuePair<string, object?>>(1);
                    props.Add(new KeyValuePair<string, object?>("SourceObject", SafeDescribeSource(source)));
                }

                var visualSource = source is Visual or ILogical ? new WeakReference<object>(source) : null;

                collector.Write(
                    new DevToolsLogRecord
                    {
                        Timestamp = DateTimeOffset.UtcNow,
                        Level = mappedLevel,
                        Source = SourceName,
                        Category = area,
                        Message = formatted.Message,
                        Exception = formatted.Exception,
                        Properties = props,
                        VisualSource = visualSource,
                        ThreadId = Environment.CurrentManagedThreadId,
                    });
            }
            catch
            {
                // Never break Avalonia logging calls from diagnostic capture errors.
            }
            finally
            {
                s_isWriting = false;
            }
        }
    }
}
