using System.Text;
using System.Text.RegularExpressions;

namespace OpenDevTools.Avalonia.Services.Console;

internal sealed partial class StandardOutputLogSource : IDevToolsLogSource
{
    public const string SourceName = "StdOut";

    private static readonly Lock StdOutLock = new();

    private readonly Lock _stateLock = new();
    private TeeTextWriter? _outWriter;
    private TeeTextWriter? _errWriter;
    private TextWriter? _installedOutWrapper;
    private TextWriter? _installedErrWrapper;
    private TextWriter? _originalOut;
    private TextWriter? _originalErr;
    private bool _isDisposed;

    public string Name => SourceName;

    public string DisplayName => "Console Out / Error";

    public string Description => "Tees Console.Out (stdout) and Console.Error (stderr) without losing terminal output.";

    public bool IsRunning
    {
        get
        {
            lock (_stateLock)
            {
                return _outWriter is not null || _errWriter is not null;
            }
        }
    }

    public void Start(IDevToolsLogCollector collector)
    {
        ArgumentNullException.ThrowIfNull(collector);

        lock (_stateLock)
        {
            if (_isDisposed || _outWriter is not null || _errWriter is not null)
            {
                return;
            }

            lock (StdOutLock)
            {
                _originalOut = global::System.Console.Out;
                _originalErr = global::System.Console.Error;
                _outWriter = new TeeTextWriter(_originalOut, collector, "stdout", DevToolsLogLevel.Information);
                _errWriter = new TeeTextWriter(_originalErr, collector, "stderr", DevToolsLogLevel.Error);
                global::System.Console.SetOut(_outWriter);
                global::System.Console.SetError(_errWriter);
                // Console.SetOut/SetError may wrap writers via TextWriter.Synchronized; capture the exact instance.
                _installedOutWrapper = global::System.Console.Out;
                _installedErrWrapper = global::System.Console.Error;
            }
        }
    }

    public void Stop()
    {
        TeeTextWriter? outWriter;
        TeeTextWriter? errWriter;
        TextWriter? installedOutWrapper;
        TextWriter? installedErrWrapper;
        TextWriter? originalOut;
        TextWriter? originalErr;
        lock (_stateLock)
        {
            outWriter = _outWriter;
            errWriter = _errWriter;
            installedOutWrapper = _installedOutWrapper;
            installedErrWrapper = _installedErrWrapper;
            originalOut = _originalOut;
            originalErr = _originalErr;
            _outWriter = null;
            _errWriter = null;
            _installedOutWrapper = null;
            _installedErrWrapper = null;
            _originalOut = null;
            _originalErr = null;
        }

        outWriter?.FlushBufferedLine();
        outWriter?.Deactivate();
        errWriter?.FlushBufferedLine();
        errWriter?.Deactivate();

        lock (StdOutLock)
        {
            if (installedOutWrapper is not null && originalOut is not null && ReferenceEquals(global::System.Console.Out, installedOutWrapper))
            {
                global::System.Console.SetOut(originalOut);
            }

            if (installedErrWrapper is not null && originalErr is not null && ReferenceEquals(global::System.Console.Error, installedErrWrapper))
            {
                global::System.Console.SetError(originalErr);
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

    [GeneratedRegex(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex AnsiEscapeRegex();

    internal static string StripAnsi(string value)
    {
        if (string.IsNullOrEmpty(value) || value.IndexOf('\x1B') < 0)
        {
            return value;
        }

        try
        {
            return AnsiEscapeRegex().Replace(value, string.Empty);
        }
        catch (RegexMatchTimeoutException)
        {
            return value;
        }
    }

    private sealed class TeeTextWriter(
        TextWriter inner,
        IDevToolsLogCollector collector,
        string category,
        DevToolsLogLevel level
    ) : TextWriter(inner.FormatProvider)
    {
        [ThreadStatic]
        private static int s_reentrancyDepth;

        private readonly LineBufferedSplitter _splitter = new();
        private int _isActive = 1;

        public override Encoding Encoding => inner.Encoding;

        public void Deactivate() => Volatile.Write(ref _isActive, 0);

        public void FlushBufferedLine()
        {
            if (_splitter.FlushPending() is { } pending)
            {
                Emit(pending);
            }
        }

        public override void Write(char value)
        {
            inner.Write(value);
            if (Volatile.Read(ref _isActive) == 0 || s_reentrancyDepth > 0)
            {
                return;
            }

            if (_splitter.AppendChar(value) is { } line)
            {
                Emit(line);
            }
        }

        public override void Write(string? value)
        {
            inner.Write(value);
            if (value is null || Volatile.Read(ref _isActive) == 0 || s_reentrancyDepth > 0)
            {
                return;
            }

            CaptureChars(value.AsSpan(), appendNewline: false);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            inner.Write(buffer, index, count);
            if (count <= 0 || Volatile.Read(ref _isActive) == 0 || s_reentrancyDepth > 0)
            {
                return;
            }

            CaptureChars(buffer.AsSpan(index, count), appendNewline: false);
        }

        public override void WriteLine()
        {
            inner.WriteLine();
            if (Volatile.Read(ref _isActive) == 0 || s_reentrancyDepth > 0)
            {
                return;
            }

            CaptureChars(ReadOnlySpan<char>.Empty, appendNewline: true);
        }

        public override void WriteLine(string? value)
        {
            inner.WriteLine(value);
            if (Volatile.Read(ref _isActive) == 0 || s_reentrancyDepth > 0)
            {
                return;
            }

            CaptureChars(value is null ? ReadOnlySpan<char>.Empty : value.AsSpan(), appendNewline: true);
        }

        public override void Flush()
        {
            inner.Flush();
        }

        private void CaptureChars(ReadOnlySpan<char> chars, bool appendNewline)
        {
            if (_splitter.Append(chars, appendNewline) is not { } completedLines)
            {
                return;
            }

            foreach (var line in completedLines)
            {
                Emit(line);
            }
        }

        private void Emit(string rawLine)
        {
            if (s_reentrancyDepth > 0 || Volatile.Read(ref _isActive) == 0)
            {
                return;
            }

            s_reentrancyDepth++;
            try
            {
                var cleaned = StripAnsi(rawLine);
                collector.Write(
                    new DevToolsLogRecord
                    {
                        Timestamp = DateTimeOffset.UtcNow,
                        Level = level,
                        Source = SourceName,
                        Category = category,
                        Message = cleaned,
                        ThreadId = Environment.CurrentManagedThreadId,
                    });
            }
            catch
            {
                // Never break host stdout/stderr writes from diagnostic capture errors.
            }
            finally
            {
                s_reentrancyDepth--;
            }
        }
    }
}
