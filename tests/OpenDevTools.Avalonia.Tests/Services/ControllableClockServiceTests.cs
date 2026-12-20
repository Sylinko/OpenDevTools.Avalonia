using Avalonia.Animation;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;

namespace OpenDevTools.Avalonia.Tests.Services;

[TestFixture]
public class ControllableClockServiceTests
{
    [Test]
    public void Pulse_WhenNormalSpeed_ForwardsDeltaOneToOne()
    {
        var realClock = new ManualGlobalClock();
        using var service = new ControllableClockService(realClock, registerAsGlobal: false);
        var received = new List<TimeSpan>();
        using var subscription = service.Subscribe(new RecordingObserver(received.Add));

        realClock.Pulse(TimeSpan.FromMilliseconds(100));
        realClock.Pulse(TimeSpan.FromMilliseconds(150));

        Assert.That(received, Has.Count.EqualTo(2));
        Assert.That(received[0], Is.EqualTo(TimeSpan.Zero));
        Assert.That(received[1], Is.EqualTo(TimeSpan.FromMilliseconds(50)));
    }

    [Test]
    public void Pulse_WhenFrozen_DoesNotAdvanceVirtualTime()
    {
        var realClock = new ManualGlobalClock();
        using var service = new ControllableClockService(realClock, registerAsGlobal: false);
        var received = new List<TimeSpan>();
        using var subscription = service.Subscribe(new RecordingObserver(received.Add));

        realClock.Pulse(TimeSpan.FromMilliseconds(100));
        realClock.Pulse(TimeSpan.FromMilliseconds(120));
        service.IsFrozen = true;
        realClock.Pulse(TimeSpan.FromMilliseconds(220));
        realClock.Pulse(TimeSpan.FromMilliseconds(320));

        Assert.That(received, Has.Count.EqualTo(2));
        Assert.That(service.VirtualTime, Is.EqualTo(TimeSpan.FromMilliseconds(20)));
    }

    [Test]
    public void Step_WhenFrozen_AdvancesVirtualTimeByExactDelta()
    {
        var realClock = new ManualGlobalClock();
        using var service = new ControllableClockService(realClock, registerAsGlobal: false);
        var received = new List<TimeSpan>();
        using var subscription = service.Subscribe(new RecordingObserver(received.Add));

        service.IsFrozen = true;
        service.Step(TimeSpan.FromMilliseconds(16));
        service.Step(TimeSpan.FromMilliseconds(17));

        Assert.That(received, Is.EqualTo([TimeSpan.FromMilliseconds(16), TimeSpan.FromMilliseconds(33)]));
        Assert.That(service.VirtualTime, Is.EqualTo(TimeSpan.FromMilliseconds(33)));
    }

    [Test]
    public void Pulse_WhenScaled_MultipliesDeltaBySpeedScale()
    {
        var realClock = new ManualGlobalClock();
        using var service = new ControllableClockService(realClock, registerAsGlobal: false);
        var received = new List<TimeSpan>();
        using var subscription = service.Subscribe(new RecordingObserver(received.Add));

        service.SetSpeedScale(0.5);
        realClock.Pulse(TimeSpan.FromMilliseconds(100));
        realClock.Pulse(TimeSpan.FromMilliseconds(200));

        service.SetSpeedScale(2.0);
        realClock.Pulse(TimeSpan.FromMilliseconds(250));

        Assert.That(received, Is.EqualTo(
        [
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(50),
            TimeSpan.FromMilliseconds(150),
        ]));
    }

    [Test]
    public void Dispose_RestoresOriginalGlobalClock()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var original = AvaloniaInternals.GetGlobalClock();
            Assert.That(original, Is.Not.Null);
            if (original is null)
            {
                return;
            }

            var service = new ControllableClockService(original, registerAsGlobal: true);
            Assert.That(AvaloniaInternals.GetGlobalClock(), Is.SameAs(service));

            service.Dispose();
            Assert.That(AvaloniaInternals.GetGlobalClock(), Is.SameAs(original));
        });
    }

    [Test]
    public void IgnoresNonFiniteSpeedAndCompletesObserversOnDispose()
    {
        var realClock = new ManualGlobalClock();
        var clock = new ControllableClockService(realClock, registerAsGlobal: false);
        var observer = new CompletionTrackingObserver();
        using var sub = clock.Subscribe(observer);

        clock.SpeedScale = 2.0;
        clock.SpeedScale = double.NaN;
        clock.SpeedScale = double.PositiveInfinity;
        clock.SpeedScale = double.NegativeInfinity;
        Assert.That(clock.SpeedScale, Is.EqualTo(2.0));

        clock.Dispose();
        Assert.That(observer.Completed, Is.True);
    }

    [Test]
    public void Subscribe_WhenRealClockEmitsSynchronouslyAndTriggersReentrantSubscribe_SubscribesOnce()
    {
        var realClock = new ReentrantGlobalClock();
        using var clock = new ControllableClockService(realClock, registerAsGlobal: false);
        var ticks = 0;

        realClock.OnSubscribe = () =>
        {
            if (realClock.SubscribeCount == 1)
            {
                clock.Subscribe(new RecordingObserver(_ => ticks++));
            }
        };

        using var outer = clock.Subscribe(new RecordingObserver(_ => { }));
        Assert.That(realClock.SubscribeCount, Is.EqualTo(1));
    }

    private sealed class ReentrantGlobalClock : IGlobalClock
    {
        public PlayState PlayState { get; set; } = PlayState.Run;

        public int SubscribeCount { get; private set; }

        public Action? OnSubscribe { get; set; }

        public IDisposable Subscribe(IObserver<TimeSpan> observer)
        {
            SubscribeCount++;
            OnSubscribe?.Invoke();
            return new ActionDisposable(() => { });
        }
    }

    private sealed class CompletionTrackingObserver : IObserver<TimeSpan>
    {
        public bool Completed { get; private set; }

        public void OnCompleted() => Completed = true;

        public void OnError(Exception error)
        {
        }

        public void OnNext(TimeSpan value)
        {
        }
    }

    private sealed class ManualGlobalClock : IGlobalClock
    {
        private readonly List<IObserver<TimeSpan>> _observers = [];

        public PlayState PlayState { get; set; } = PlayState.Run;

        public IDisposable Subscribe(IObserver<TimeSpan> observer)
        {
            _observers.Add(observer);
            return new ActionDisposable(() => _observers.Remove(observer));
        }

        public void Pulse(TimeSpan time)
        {
            foreach (var observer in _observers.ToArray())
            {
                observer.OnNext(time);
            }
        }
    }

    private sealed class RecordingObserver(Action<TimeSpan> onNext) : IObserver<TimeSpan>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(TimeSpan value)
        {
            onNext(value);
        }
    }
}