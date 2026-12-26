using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.Console;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Tests.Services;

[TestFixture]
public class CoreLifecycleHardeningTests
{
    [Test]
    public void UnobservedTaskExceptionLogSource_SwallowsCollectorExceptionsOnFinalizerPath()
    {
        using var source = new UnobservedTaskExceptionLogSource();
        var throwingCollector = new ThrowingLogCollector();
        source.Start(throwingCollector);

        var args = new UnobservedTaskExceptionEventArgs(new AggregateException(new InvalidOperationException("boom")));
        Assert.DoesNotThrow(() => source.OnUnobservedTaskException(null, args));
        Assert.That(args.Observed, Is.False);
    }

    [Test]
    public void PopupFreezeService_ReleasesFrozenPopupWhenOwnerWindowCloses()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            using var registry = new DevToolsRootRegistry(app);
            using var freezeService = new PopupFreezeService(registry);

            var popup = new Popup { Child = new TextBlock { Text = "Popup Body" } };
            var window = new Window { Content = popup };
            window.Show();

            popup.Open();
            freezeService.IsFrozen = true;
            Assert.That(freezeService.FrozenPopupCount, Is.EqualTo(1));

            window.Close();

            Assert.That(freezeService.FrozenPopupCount, Is.EqualTo(0));
        });
    }

    [Test]
    public void DevToolsRootRegistry_TracksSingleViewTopLevelAfterDelayedVisualAttachment()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var mainView = new Border { Width = 120, Height = 80 };
            var singleViewLifetime = DispatchProxy.Create<ISingleViewApplicationLifetime, SingleViewLifetimeProxy>();
            singleViewLifetime.MainView = mainView;
            var testApp = new Application { ApplicationLifetime = singleViewLifetime };

            Window? hostWindow = null;
            try
            {
                using var registry = new DevToolsRootRegistry(testApp);
                Assert.That(registry.HostTopLevels, Is.Empty);

                var rootsChangedCount = 0;
                registry.RootsChanged += (_, _) => rootsChangedCount++;

                hostWindow = new Window { Width = 200, Height = 200, Content = mainView };
                hostWindow.Show();

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(registry.HostTopLevels, Contains.Item(hostWindow));
                    Assert.That(rootsChangedCount, Is.GreaterThanOrEqualTo(1));
                }
            }
            finally
            {
                hostWindow?.Close();
            }
        });
    }

    [Test]
    public void DevToolsSession_ToleratesNullNestedOptionsInvalidViewKindAndClearsToastsOnWindowClose()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var options = new DevToolsOptions
            {
                PersistSettings = false,
                ScreenshotHandler = null!,
                HotKeys = null!,
                EventRecorder = null!,
                Console = null!,
                AiExport = null!,
            };

            using var session = new DevToolsSession(app, options);
            session.ToastService.Show("Pending undo", DevToolsToastSeverity.Info, TimeSpan.FromSeconds(30));
            Assert.That(session.ToastService.Toasts, Has.Count.EqualTo(1));

            Assert.That(session.ShowOrActivate((DevToolsViewKind)999), Is.True);
            var activeWindow = session.ActiveWindow;
            Assert.That(activeWindow, Is.Not.Null);
            if (activeWindow is null)
            {
                return;
            }

            activeWindow.WindowState = WindowState.Minimized;
            Assert.That(session.ShowOrActivate(), Is.True);
            Assert.That(activeWindow.WindowState, Is.EqualTo(WindowState.Normal));

            activeWindow.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.That(session.ToastService.Toasts, Is.Empty);
        });
    }

    [Test]
    public void DevToolsToastService_OffUiThreadDispose_DoesNotThrowAndStopsAcceptingToasts()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var toast = new DevToolsToastService();
            toast.Show("Hello", DevToolsToastSeverity.Info, TimeSpan.FromSeconds(10));
            Assert.That(toast.Toasts, Has.Count.EqualTo(1));

            Task.Run(() => toast.Dispose()).GetAwaiter().GetResult();
            Dispatcher.UIThread.RunJobs();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(toast.Toasts, Is.Empty);
                Assert.That(toast.Show("After dispose"), Is.Null);
            }
        });
    }

    [Test]
    public void ElementPickerService_SuppressesOrphanedAltKeyUpAfterAltPick()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            var inputManager = AvaloniaInternals.GetInputManager();
            Assert.That(app, Is.Not.Null);
            Assert.That(inputManager, Is.Not.Null);
            if (app is null || inputManager is null)
            {
                return;
            }

            var overlay = new Border { Width = 200, Height = 200, Background = Brushes.Transparent, IsHitTestVisible = false };
            var window = new Window { Width = 200, Height = 200, Content = overlay };
            window.Show();
            window.UpdateLayout();

            var altKeyUpHandledStates = new List<bool>();
            using var postSub = inputManager.PostProcess.Subscribe(new RawInputObserver(args =>
            {
                if (args is RawKeyEventArgs { Type: RawKeyEventType.KeyUp, Key: Key.LeftAlt })
                {
                    altKeyUpHandledStates.Add(args.Handled);
                }
            }));

            try
            {
                using var clock = new ControllableClockService(new StubGlobalClock(), registerAsGlobal: false);
                using var registry = new DevToolsRootRegistry(app);
                using var freeze = new PopupFreezeService(registry);
                using var picker = new ElementPickerService(registry, clock, freeze, new XamlSourceInfoLocator(), new HotKeyConfiguration());

                picker.IsPicking = true;
                var pt = new Point(40, 40);
                window.MouseMove(pt);
                window.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, string.Empty);
                window.MouseDown(pt, MouseButton.Left, RawInputModifiers.Alt);
                window.MouseUp(pt, MouseButton.Left, RawInputModifiers.Alt);
                window.KeyRelease(Key.LeftAlt, RawInputModifiers.None, PhysicalKey.AltLeft, string.Empty);

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(picker.IsPicking, Is.False);
                    Assert.That(picker.SelectedVisual, Is.EqualTo(overlay));
                    Assert.That(altKeyUpHandledStates, Is.EqualTo(new[] { true }));
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void ControllableClockService_CachedSnapshotHandlesReentrantUnsubscribe()
    {
        var realClock = new ManualGlobalClock();
        using var clock = new ControllableClockService(realClock, registerAsGlobal: false);

        var secondTicks = 0;
        IDisposable? secondSub = null;
        using var firstSub = clock.Subscribe(new CallbackObserver(_ => secondSub?.Dispose()));
        secondSub = clock.Subscribe(new CallbackObserver(_ => secondTicks++));

        realClock.Pulse(TimeSpan.FromMilliseconds(10));
        realClock.Pulse(TimeSpan.FromMilliseconds(30));

        Assert.That(secondTicks, Is.EqualTo(0));
    }

    [Test]
    public void AvaloniaInternals_AndConsoleFilterChip_HardeningEdgeCases()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            // Host control whose DataContext is a public DevToolsOptions instance must NOT be classified as DevTools-owned.
            var hostControl = new Border { DataContext = new DevToolsOptions() };
            Assert.That(AvaloniaInternals.DoesBelongToDevTools(hostControl), Is.False);

            // ClearValueAndDetachLocalBindings must safely no-op on read-only AvaloniaProperty.
            Assert.DoesNotThrow(() =>
                AvaloniaInternals.ClearValueAndDetachLocalBindings(hostControl, Visual.BoundsProperty));

            // Console filter chips for Source and Category must match exact values rather than substrings.
            var excludeAppChip = new ConsoleFilterChip(ConsoleFilterChipKind.Source, string.Empty, "App", IsExclude: true);
            var query = ConsoleLogQueryParser.Parse(null, useCaseSensitive: false, useWholeWord: false, useRegex: false, [excludeAppChip]);
            var exactApp = new DevToolsLogRecord { Source = "App", Message = "a" };
            var myApp = new DevToolsLogRecord { Source = "MyApp", Message = "b" };

            using (Assert.EnterMultipleScope())
            {
                Assert.That(query.Matches(exactApp), Is.False);
                Assert.That(query.Matches(myApp), Is.True);
            }

            // Disposable.Create<TState> clears state reference on Dispose while the disposable itself stays alive.
            var (disposable, weakRef) = CreateAndDisposeStateDisposable();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.That(weakRef.TryGetTarget(out _), Is.False);
            GC.KeepAlive(disposable);
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (IDisposable Disposable, WeakReference<object> StateRef) CreateAndDisposeStateDisposable()
    {
        var state = new object();
        var weak = new WeakReference<object>(state);
        object? captured = null;
        var disposable = Disposable.Create(state, s => captured = s);
        disposable.Dispose();
        Assert.That(captured, Is.SameAs(state));
        captured = null;
        return (disposable, weak);
    }

    private sealed class ThrowingLogCollector : IDevToolsLogCollector
    {
        public bool IsPaused { get; set; }

        public int MaxCount { get; set; } = 100;

        public int Count => 0;

        public IReadOnlyList<IDevToolsLogSource> Sources => [];

        public void Write(DevToolsLogRecord record) => throw new InvalidOperationException("Subscriber failure");

        public void Log(
            DevToolsLogLevel level,
            string message,
            string source = "App",
            string? category = null,
            Exception? exception = null,
            IReadOnlyList<KeyValuePair<string, object?>>? properties = null,
            object? visualSource = null) => throw new InvalidOperationException("Subscriber failure");

        public IDisposable RegisterSource(IDevToolsLogSource source) => Disposable.Empty;

        public bool UnregisterSource(IDevToolsLogSource source) => false;

        public void Clear()
        {
        }
    }

    public class SingleViewLifetimeProxy : DispatchProxy
    {
        public Control? MainView { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            return targetMethod?.Name switch
            {
                "get_MainView" => MainView,
                "set_MainView" => SetMainView(args),
                _ => null,
            };
        }

        private object? SetMainView(object?[]? args)
        {
            if (args is { Length: > 0 })
            {
                MainView = args[0] as Control;
            }

            return null;
        }
    }

    private sealed class RawInputObserver(Action<RawInputEventArgs> onNext) : IObserver<RawInputEventArgs>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(RawInputEventArgs value) => onNext(value);
    }

    private sealed class StubGlobalClock : IGlobalClock
    {
        public PlayState PlayState { get; set; } = PlayState.Run;

        public IDisposable Subscribe(IObserver<TimeSpan> observer) => Disposable.Empty;
    }

    private sealed class ManualGlobalClock : IGlobalClock
    {
        private readonly List<IObserver<TimeSpan>> _observers = [];

        public PlayState PlayState { get; set; } = PlayState.Run;

        public IDisposable Subscribe(IObserver<TimeSpan> observer)
        {
            _observers.Add(observer);
            return Disposable.Create(() => _observers.Remove(observer));
        }

        public void Pulse(TimeSpan time)
        {
            foreach (var observer in _observers.ToArray())
            {
                observer.OnNext(time);
            }
        }
    }

    private sealed class CallbackObserver(Action<TimeSpan> onNext) : IObserver<TimeSpan>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(TimeSpan value) => onNext(value);
    }
}
