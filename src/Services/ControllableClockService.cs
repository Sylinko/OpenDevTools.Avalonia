using Avalonia.Animation;
using OpenDevTools.Avalonia.Internals;

namespace OpenDevTools.Avalonia.Services;

internal sealed class ControllableClockService : ObservableObject, IGlobalClock, IDisposable
{
    public const double MinSpeedScale = 0.0;
    public const double MaxSpeedScale = 10.0;

    private readonly List<IObserver<TimeSpan>> _observers = [];
    private IObserver<TimeSpan>[] _observersSnapshot = [];
    private int _observersVersion;
    private readonly RealClockObserver _realObserver;
    private readonly bool _isRegisteredAsGlobal;
    private IDisposable? _realSubscription;
    private TimeSpan? _lastRealTime;
    private TimeSpan _virtualTime;
    private bool _isFrozen;
    private double _speedScale = 1.0;
    private PlayState _playState = PlayState.Run;
    private bool _isSubscribingToRealClock;
    private bool _isDisposed;

    public ControllableClockService(IGlobalClock realClock, bool registerAsGlobal = true)
    {
        RealClock = realClock ?? throw new ArgumentNullException(nameof(realClock));
        _isRegisteredAsGlobal = registerAsGlobal;
        _realObserver = new RealClockObserver(this);

        if (_isRegisteredAsGlobal)
        {
            AvaloniaInternals.SetGlobalClock(this);
        }
    }

    public IGlobalClock RealClock { get; }

    public bool IsFrozen
    {
        get => _isFrozen;
        set
        {
            if (SetProperty(ref _isFrozen, value))
            {
                RaisePropertyChanged(nameof(EffectiveScale));
                RaisePropertyChanged(nameof(IsModified));
                RaisePropertyChanged(nameof(StatusLabel));
            }
        }
    }

    public double SpeedScale
    {
        get => _speedScale;
        set
        {
            if (!double.IsFinite(value))
            {
                return;
            }

            var clamped = Math.Clamp(value, MinSpeedScale, MaxSpeedScale);
            if (SetProperty(ref _speedScale, clamped))
            {
                RaisePropertyChanged(nameof(EffectiveScale));
                RaisePropertyChanged(nameof(IsModified));
                RaisePropertyChanged(nameof(StatusLabel));
            }
        }
    }

    public double EffectiveScale => _isFrozen ? 0.0 : _speedScale;

    public bool IsModified => _isFrozen || Math.Abs(_speedScale - 1.0) > 0.001;

    public TimeSpan VirtualTime => _virtualTime;

    public string StatusLabel => _isFrozen ? "Frozen" : $"{_speedScale:0.##}x";

    PlayState IClock.PlayState
    {
        get => _playState;
        set => _playState = value;
    }

    public void ToggleFreeze()
    {
        IsFrozen = !IsFrozen;
    }

    public void SetSpeedScale(double scale)
    {
        SpeedScale = scale;
    }

    public void Step(TimeSpan delta)
    {
        if (_isDisposed || delta <= TimeSpan.Zero)
        {
            return;
        }

        _virtualTime += delta;
        PublishVirtualTime();
    }

    public void Reset()
    {
        IsFrozen = false;
        SpeedScale = 1.0;
    }

    public IDisposable Subscribe(IObserver<TimeSpan> observer)
    {
        ArgumentNullException.ThrowIfNull(observer);

        if (_isDisposed)
        {
            return Disposable.Empty;
        }

        _observers.Add(observer);
        _observersSnapshot = _observers.ToArray();
        _observersVersion++;
        EnsureSubscribedToRealClock();

        return Disposable.Create(() =>
        {
            if (_observers.Remove(observer))
            {
                _observersSnapshot = _observers.Count == 0 ? [] : _observers.ToArray();
                _observersVersion++;
                if (_observers.Count == 0)
                {
                    DetachFromRealClock();
                }
            }
        });
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        var observersSnapshot = _observersSnapshot;
        DetachFromRealClock();
        _observers.Clear();
        _observersSnapshot = [];
        _observersVersion++;

        if (_isRegisteredAsGlobal && ReferenceEquals(AvaloniaInternals.GetGlobalClock(), this))
        {
            AvaloniaInternals.SetGlobalClock(RealClock);
        }

        foreach (var observer in observersSnapshot)
        {
            try
            {
                observer.OnCompleted();
            }
            catch
            {
                // Keep completing remaining observers during teardown.
            }
        }
    }

    private void EnsureSubscribedToRealClock()
    {
        if (_realSubscription is not null || _isSubscribingToRealClock || _isDisposed)
        {
            return;
        }

        _isSubscribingToRealClock = true;
        try
        {
            _lastRealTime = null;
            var subscription = RealClock.Subscribe(_realObserver);
            if (_isDisposed || _observers.Count == 0)
            {
                subscription.Dispose();
                return;
            }

            _realSubscription = subscription;
        }
        finally
        {
            _isSubscribingToRealClock = false;
        }
    }

    private void DetachFromRealClock()
    {
        _realSubscription?.Dispose();
        _realSubscription = null;
        _lastRealTime = null;
    }

    private void OnRealTick(TimeSpan realTime)
    {
        if (_isDisposed || _observers.Count == 0)
        {
            return;
        }

        if (_lastRealTime is null)
        {
            _lastRealTime = realTime;
            if (!IsFrozen && _playState == PlayState.Run)
            {
                PublishVirtualTime();
            }

            return;
        }

        var realDelta = realTime - _lastRealTime.Value;
        _lastRealTime = realTime;

        if (_playState != PlayState.Run || IsFrozen || EffectiveScale <= 0.0 || realDelta <= TimeSpan.Zero)
        {
            return;
        }

        var scaledTicks = (long)Math.Round(realDelta.Ticks * EffectiveScale);
        if (scaledTicks <= 0)
        {
            return;
        }

        _virtualTime += TimeSpan.FromTicks(scaledTicks);
        PublishVirtualTime();
    }

    private void PublishVirtualTime()
    {
        var snapshot = _observersSnapshot;
        if (snapshot.Length == 0)
        {
            return;
        }

        var versionAtStart = _observersVersion;
        for (var i = 0; i < snapshot.Length; i++)
        {
            var observer = snapshot[i];
            if (_observersVersion != versionAtStart && !_observers.Contains(observer))
            {
                continue;
            }

            try
            {
                observer.OnNext(_virtualTime);
            }
            catch
            {
                // Isolate faulty animation observers so remaining clocks continue ticking.
            }
        }
    }

    private sealed class RealClockObserver(ControllableClockService owner) : IObserver<TimeSpan>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(TimeSpan value)
        {
            owner.OnRealTick(value);
        }
    }
}