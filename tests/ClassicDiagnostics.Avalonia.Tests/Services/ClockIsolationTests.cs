using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Internals;
using ClassicDiagnostics.Avalonia.Services;

namespace ClassicDiagnostics.Avalonia.Tests.Services;

[TestFixture]
public class ClockIsolationTests
{
    [Test]
    public void InheritedClock_WhenDevToolsWindowPinnedToRealClock_IgnoresFrozenGlobalClock()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var originalGlobal = AvaloniaInternals.GetGlobalClock();
            Assert.That(originalGlobal, Is.Not.Null);
            if (originalGlobal is null)
            {
                return;
            }

            var manualRealClock = new ManualGlobalClock();

            try
            {
                using var controllableClock = new ControllableClockService(manualRealClock, registerAsGlobal: true);
                controllableClock.IsFrozen = true;

                var hostBorder = new Border
                {
                    Opacity = 0,
                    Transitions =
                    [
                        new DoubleTransition
                        {
                            Property = Visual.OpacityProperty,
                            Duration = TimeSpan.FromMilliseconds(100),
                        },
                    ],
                };
                var hostWindow = new Window { Content = hostBorder };

                var devToolsBorder = new Border
                {
                    Opacity = 0,
                    Transitions =
                    [
                        new DoubleTransition
                        {
                            Property = Visual.OpacityProperty,
                            Duration = TimeSpan.FromMilliseconds(100),
                        },
                    ],
                };
                var devToolsWindow = new Window { Content = devToolsBorder };
                AvaloniaInternals.SetAnimatableClock(devToolsWindow, controllableClock.RealClock);

                hostWindow.Show();
                devToolsWindow.Show();

                try
                {
                    hostBorder.Opacity = 1.0;
                    devToolsBorder.Opacity = 1.0;

                    manualRealClock.Pulse(TimeSpan.FromMilliseconds(10));
                    manualRealClock.Pulse(TimeSpan.FromMilliseconds(200));

                    Assert.That(devToolsBorder.Opacity, Is.EqualTo(1.0).Within(0.01));
                    Assert.That(hostBorder.Opacity, Is.LessThan(0.1));
                }
                finally
                {
                    hostWindow.Close();
                    devToolsWindow.Close();
                }
            }
            finally
            {
                AvaloniaInternals.SetGlobalClock(originalGlobal);
            }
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
}