using System.Diagnostics;

namespace OpenDevTools.Avalonia.Services;

/// <summary>
/// Coordinates throttled, frame-coalesced, or immediate live UI refreshes while deferring
/// updates during temporary <see cref="LiveRefreshHoldService"/> pauses and flushing on release.
/// </summary>
internal sealed class LiveRefreshScheduler : IDisposable
{
    private readonly Action _refreshAction;
    private readonly LiveRefreshHoldService? _refreshHold;
    private readonly Func<bool>? _canRefresh;
    private readonly DispatcherTimer? _throttleTimer;
    private readonly TimeSpan _throttleInterval;
    private readonly bool _leadingEdge;
    private readonly bool _postToDispatcher;
    private readonly DispatcherPriority _priority;
    private long _lastExecutedTimestamp;
    private bool _isPending;
    private bool _isPostQueued;
    private volatile bool _isDisposed;

    public LiveRefreshScheduler(
        Action refreshAction,
        LiveRefreshHoldService? refreshHold = null,
        TimeSpan? throttleInterval = null,
        bool postToDispatcher = false,
        DispatcherPriority priority = default,
        Func<bool>? canRefresh = null,
        bool leadingEdge = false)
    {
        _refreshAction = refreshAction ?? throw new ArgumentNullException(nameof(refreshAction));
        _refreshHold = refreshHold;
        _canRefresh = canRefresh;
        _throttleInterval = throttleInterval ?? TimeSpan.Zero;
        _leadingEdge = throttleInterval is not null && leadingEdge;
        _postToDispatcher = throttleInterval is null && postToDispatcher;
        _priority = priority;

        if (throttleInterval is { } interval)
        {
            _throttleTimer = new DispatcherTimer(priority) { Interval = interval };
            _throttleTimer.Tick += OnThrottleTimerTick;
        }

        if (_refreshHold is not null)
        {
            _refreshHold.HoldChanged += OnRefreshHoldChanged;
        }
    }

    public bool IsPending => _isPending;

    public bool IsHeld => _refreshHold?.IsHeld == true;

    public void Request()
    {
        if (_isDisposed)
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(Request, _priority);
            return;
        }

        _isPending = true;
        if (IsHeld || !CanExecute())
        {
            return;
        }

        if (_throttleTimer is not null)
        {
            if (_leadingEdge)
            {
                var elapsed = _lastExecutedTimestamp == 0
                    ? _throttleInterval
                    : Stopwatch.GetElapsedTime(_lastExecutedTimestamp);
                if (elapsed >= _throttleInterval)
                {
                    StopTimer();
                    if (!_isPostQueued)
                    {
                        _isPostQueued = true;
                        Dispatcher.UIThread.Post(OnPostedRefresh, _priority);
                    }

                    return;
                }

                if (!_throttleTimer.IsEnabled && !_isPostQueued)
                {
                    var remaining = _throttleInterval - elapsed;
                    _throttleTimer.Interval = remaining <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : remaining;
                    _throttleTimer.Start();
                }

                return;
            }

            if (!_throttleTimer.IsEnabled)
            {
                _throttleTimer.Start();
            }

            return;
        }

        if (_postToDispatcher)
        {
            if (!_isPostQueued)
            {
                _isPostQueued = true;
                Dispatcher.UIThread.Post(OnPostedRefresh, _priority);
            }

            return;
        }

        ExecuteNow();
    }

    public void FlushIfPending()
    {
        if (_isDisposed || !_isPending || IsHeld || !CanExecute())
        {
            return;
        }

        StopTimer();
        ExecuteNow();
    }

    public void CancelPending()
    {
        _isPending = false;
        StopTimer();
    }

    public void StopTimer()
    {
        _throttleTimer?.Stop();
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _isPending = false;

        if (_throttleTimer is not null)
        {
            _throttleTimer.Stop();
            _throttleTimer.Tick -= OnThrottleTimerTick;
        }

        if (_refreshHold is not null)
        {
            _refreshHold.HoldChanged -= OnRefreshHoldChanged;
        }
    }

    private bool CanExecute() => _canRefresh?.Invoke() ?? true;

    private void OnThrottleTimerTick(object? sender, EventArgs e)
    {
        _throttleTimer?.Stop();
        FlushIfPending();
    }

    private void OnPostedRefresh()
    {
        _isPostQueued = false;
        FlushIfPending();
    }

    private void OnRefreshHoldChanged(object? sender, EventArgs e)
    {
        if (!IsHeld)
        {
            FlushIfPending();
        }
    }

    private void ExecuteNow()
    {
        _isPending = false;
        _lastExecutedTimestamp = Stopwatch.GetTimestamp();
        _refreshAction();
    }
}
