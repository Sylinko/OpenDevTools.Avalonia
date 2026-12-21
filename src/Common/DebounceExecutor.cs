using System.Diagnostics;
using Avalonia.Threading;

#if NET9_0_OR_GREATER
using SyncLock = System.Threading.Lock;
#else
using SyncLock = object;
#endif

namespace OpenDevTools.Avalonia.Common;

internal interface IDebounceTimer : IDisposable
{
    TimeSpan Interval { get; set; }

    event Action? Callback;

    void Start();

    void Stop();
}

internal sealed class DispatcherDebounceTimer : IDebounceTimer
{
    private readonly DispatcherTimer _timer = new();
    private bool _isDisposed;

    public DispatcherDebounceTimer()
    {
        _timer.Tick += OnTick;
    }

    public TimeSpan Interval
    {
        get => _timer.Interval;
        set => _timer.Interval = value;
    }

    public event Action? Callback;

    public void Start()
    {
        if (!_isDisposed)
        {
            _timer.Start();
        }
    }

    public void Stop()
    {
        _timer.Stop();
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _timer.Stop();
        _timer.Tick -= OnTick;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        _timer.Stop();
        Callback?.Invoke();
    }
}

internal sealed class ThreadPoolDebounceTimer : IDebounceTimer
{
    private readonly SyncLock _lock = new();
    private Timer? _timer;
    private bool _isDisposed;

    public TimeSpan Interval { get; set; }

    public event Action? Callback;

    public void Start()
    {
        lock (_lock)
        {
            if (_isDisposed)
            {
                return;
            }

            if (_timer is null)
            {
                _timer = new Timer(OnTick, null, Interval, Timeout.InfiniteTimeSpan);
            }
            else
            {
                _timer.Change(Interval, Timeout.InfiniteTimeSpan);
            }
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            _timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }

    private void OnTick(object? state)
    {
        lock (_lock)
        {
            if (_isDisposed)
            {
                return;
            }
        }

        Callback?.Invoke();
    }
}

/// <summary>
/// A lightweight debounced executor with an optional <see cref="MaximumDelay"/> cap
/// so continuous streams cannot starve UI updates indefinitely.
/// </summary>
internal sealed class DebounceExecutor<TTimer> : IDisposable where TTimer : class, IDebounceTimer, new()
{
    private readonly TTimer _timer;
    private readonly Action _action;
    private readonly SyncLock _stateLock = new();
    private bool _isDisposed;
    private bool _hasPendingExecution;
    private long _firstTriggerTimestamp;
    private TimeSpan _dueElapsed;

    public DebounceExecutor(Action action, TimeSpan delay, TimeSpan? maximumDelay = null)
    {
        _action = action ?? throw new ArgumentNullException(nameof(action));
        Delay = delay;
        MaximumDelay = maximumDelay;
        _timer = new TTimer();
        _timer.Callback += OnTimerCallback;
    }

    public TimeSpan Delay { get; set; }

    public TimeSpan? MaximumDelay { get; set; }

    public void Trigger()
    {
        lock (_stateLock)
        {
            if (_isDisposed)
            {
                return;
            }

            var now = Stopwatch.GetTimestamp();
            if (!_hasPendingExecution)
            {
                _hasPendingExecution = true;
                _firstTriggerTimestamp = now;
            }

            var elapsed = Stopwatch.GetElapsedTime(_firstTriggerTimestamp, now);
            var interval = Delay;
            if (MaximumDelay is { } maximumDelay)
            {
                var remaining = maximumDelay - elapsed;
                if (remaining < interval)
                {
                    interval = remaining;
                }
            }

            if (interval < TimeSpan.Zero)
            {
                interval = TimeSpan.Zero;
            }

            _dueElapsed = elapsed + interval;
            _timer.Interval = interval;
            _timer.Start();
        }
    }

    public void Cancel()
    {
        lock (_stateLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _hasPendingExecution = false;
            _timer.Stop();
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
            _hasPendingExecution = false;
            _timer.Callback -= OnTimerCallback;
            _timer.Dispose();
        }
    }

    private void OnTimerCallback()
    {
        lock (_stateLock)
        {
            if (_isDisposed || !_hasPendingExecution)
            {
                return;
            }

            var now = Stopwatch.GetTimestamp();
            var elapsed = Stopwatch.GetElapsedTime(_firstTriggerTimestamp, now);
            if (elapsed < _dueElapsed)
            {
                _timer.Interval = _dueElapsed - elapsed;
                _timer.Start();
                return;
            }

            _hasPendingExecution = false;
        }

        _action();
    }
}
