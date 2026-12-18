using Avalonia.Animation;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Internals;
using ClassicDiagnostics.Avalonia.Services;

namespace ClassicDiagnostics.Avalonia.Tests.Services;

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