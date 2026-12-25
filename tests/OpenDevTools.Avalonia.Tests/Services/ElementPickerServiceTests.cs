using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Layout;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Tests.Services;

[TestFixture]
public class ElementPickerServiceTests
{
    private static readonly bool[] ExpectedSuppressedUpStates = [true];
    [Test]
    public void GlobalHotKey_WhenDevToolsWindowInactive_DoesNotTriggerFreeze()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var application = Application.Current;
            Assert.That(application, Is.Not.Null);
            if (application is null)
            {
                return;
            }

            var window = new Window { Width = 200, Height = 200 };
            window.Show();

            try
            {
                using var clockService = new ControllableClockService(new StubGlobalClock(), registerAsGlobal: false);
                using var rootRegistry = new DevToolsRootRegistry(application);
                using var popupFreezeService = new PopupFreezeService(rootRegistry);
                using var pickerService = new ElementPickerService(
                    rootRegistry,
                    clockService,
                    popupFreezeService,
                    new XamlSourceInfoLocator(),
                    new HotKeyConfiguration());

                window.KeyPress(
                    Key.Space,
                    RawInputModifiers.Control | RawInputModifiers.Alt,
                    PhysicalKey.Space,
                    " ");

                Assert.That(pickerService.IsHotKeysActive, Is.False);
                Assert.That(clockService.IsFrozen, Is.False);

                pickerService.IsHotKeysActive = true;

                window.KeyPress(
                    Key.Space,
                    RawInputModifiers.Control | RawInputModifiers.Alt,
                    PhysicalKey.Space,
                    " ");

                Assert.That(clockService.IsFrozen, Is.True);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void PickClick_SuppressesFollowingLeftButtonUpEvenAfterPickingEnds()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var application = Application.Current;
            var inputManager = AvaloniaInternals.GetInputManager();
            Assert.That(application, Is.Not.Null);
            Assert.That(inputManager, Is.Not.Null);
            if (application is null || inputManager is null)
            {
                return;
            }

            var pointerReleasedCount = 0;
            var buttonClickCount = 0;
            var targetButton = new Button
            {
                Width = 120,
                Height = 40,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Content = "Pick Target",
            };
            targetButton.Click += (_, _) => buttonClickCount++;

            var window = new Window
            {
                Width = 200,
                Height = 200,
                Content = targetButton,
            };
            window.AddHandler(InputElement.PointerReleasedEvent, (_, _) => pointerReleasedCount++);

            window.Show();

            var rawLeftButtonUpHandledStates = new List<bool>();
            using var postProcessSubscription = inputManager.PostProcess.Subscribe(
                new RawInputObserver(args =>
                {
                    if (args is RawPointerEventArgs { Type: RawPointerEventType.LeftButtonUp })
                    {
                        rawLeftButtonUpHandledStates.Add(args.Handled);
                    }
                }));

            try
            {
                using var clockService = new ControllableClockService(new StubGlobalClock(), registerAsGlobal: false);
                using var rootRegistry = new DevToolsRootRegistry(application);
                using var popupFreezeService = new PopupFreezeService(rootRegistry);
                using var pickerService = new ElementPickerService(
                    rootRegistry,
                    clockService,
                    popupFreezeService,
                    new XamlSourceInfoLocator(),
                    new HotKeyConfiguration());

                var hitPoint = new Point(20, 20);

                pickerService.IsPicking = true;

                window.MouseMove(hitPoint);
                Assert.That(pickerService.HoveredVisual, Is.Not.Null);

                window.MouseDown(hitPoint, MouseButton.Left);
                Assert.That(pickerService.IsPicking, Is.False);
                Assert.That(pickerService.SelectedVisual, Is.Not.Null);

                window.MouseUp(hitPoint, MouseButton.Left);

                Assert.That(rawLeftButtonUpHandledStates, Is.EqualTo(ExpectedSuppressedUpStates));
                Assert.That(pointerReleasedCount, Is.Zero);
                Assert.That(buttonClickCount, Is.Zero);

                // Subsequent normal clicks after pick completion should reach the button normally.
                window.MouseDown(hitPoint, MouseButton.Left);
                window.MouseUp(hitPoint, MouseButton.Left);

                Assert.That(buttonClickCount, Is.EqualTo(1));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void RightClickCancelAndHostWindowClose_SuppressRightButtonUpAndClearTrackedRefs()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var application = Application.Current;
            var inputManager = AvaloniaInternals.GetInputManager();
            Assert.That(application, Is.Not.Null);
            Assert.That(inputManager, Is.Not.Null);
            if (application is null || inputManager is null)
            {
                return;
            }

            var targetButton = new Button
            {
                Width = 120,
                Height = 40,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Content = "Target",
            };
            var window = new Window { Width = 200, Height = 200, Content = targetButton };

            var rightUpHandled = new List<bool>();
            using var postSub = inputManager.PostProcess.Subscribe(
                new RawInputObserver(args =>
                {
                    if (args is RawPointerEventArgs { Type: RawPointerEventType.RightButtonUp })
                    {
                        rightUpHandled.Add(args.Handled);
                    }
                }));

            using var clockService = new ControllableClockService(new StubGlobalClock(), registerAsGlobal: false);
            using var rootRegistry = new DevToolsRootRegistry(application);
            using var popupFreezeService = new PopupFreezeService(rootRegistry);
            using var pickerService = new ElementPickerService(
                rootRegistry,
                clockService,
                popupFreezeService,
                new XamlSourceInfoLocator(),
                new HotKeyConfiguration());

            window.Show();

            try
            {
                var hitPoint = new Point(20, 20);
                pickerService.IsPicking = true;
                window.MouseMove(hitPoint);
                Assert.That(pickerService.HoveredVisual, Is.Not.Null);

                window.MouseDown(hitPoint, MouseButton.Right);
                window.MouseUp(hitPoint, MouseButton.Right);

                Assert.Multiple(() =>
                {
                    Assert.That(pickerService.IsPicking, Is.False);
                    Assert.That(rightUpHandled, Is.EqualTo(ExpectedSuppressedUpStates));
                });

                pickerService.IsPicking = true;
                window.MouseMove(hitPoint);
                pickerService.SelectVisual(targetButton);
            }
            finally
            {
                window.Close();
            }

            Assert.Multiple(() =>
            {
                Assert.That(pickerService.HoveredVisual, Is.Null);
                Assert.That(pickerService.SelectedVisual, Is.Null);
            });
        });
    }

    [Test]
    public void ModifierOnlyInspectHotKey_IgnoresChordWithOtherKey_AndTriggersOnCleanRelease()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var application = Application.Current;
            Assert.That(application, Is.Not.Null);
            if (application is null)
            {
                return;
            }

            var targetButton = new Button
            {
                Width = 120,
                Height = 40,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Content = "Inspect Target",
            };
            var window = new Window
            {
                Width = 200,
                Height = 200,
                Content = targetButton,
            };
            window.Show();
            try
            {
                using var clockService = new ControllableClockService(new StubGlobalClock(), registerAsGlobal: false);
                using var rootRegistry = new DevToolsRootRegistry(application);
                using var popupFreezeService = new PopupFreezeService(rootRegistry);
                using var pickerService = new ElementPickerService(
                    rootRegistry,
                    clockService,
                    popupFreezeService,
                    new XamlSourceInfoLocator(),
                    new HotKeyConfiguration());
                pickerService.IsHotKeysActive = true;

                window.MouseMove(new Point(20, 20));

                // Ctrl+Shift+V must NOT trigger inspect.
                window.KeyPress(Key.LeftCtrl, RawInputModifiers.Control, PhysicalKey.ControlLeft, string.Empty);
                window.KeyPress(Key.LeftShift, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.ShiftLeft, string.Empty);
                window.KeyPress(Key.V, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.V, string.Empty);
                window.KeyRelease(Key.V, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.V, string.Empty);
                window.KeyRelease(Key.LeftShift, RawInputModifiers.Control, PhysicalKey.ShiftLeft, string.Empty);
                window.KeyRelease(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, string.Empty);

                Assert.That(pickerService.SelectedVisual, Is.Null);

                // Clean Ctrl+Shift press and release over host DOES trigger inspect.
                window.KeyPress(Key.LeftCtrl, RawInputModifiers.Control, PhysicalKey.ControlLeft, string.Empty);
                window.KeyPress(Key.LeftShift, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.ShiftLeft, string.Empty);
                window.KeyRelease(Key.LeftShift, RawInputModifiers.Control, PhysicalKey.ShiftLeft, string.Empty);
                window.KeyRelease(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, string.Empty);

                Assert.That(pickerService.SelectedVisual, Is.Not.Null);

                pickerService.ResetOnWindowClosed();
                using (Assert.EnterMultipleScope())
                {
                    Assert.That(pickerService.IsPicking, Is.False);
                    Assert.That(pickerService.IsHotKeysActive, Is.False);
                    Assert.That(pickerService.SelectedVisual, Is.Null);
                    Assert.That(pickerService.FocusedElement, Is.Null);
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    private sealed class RawInputObserver(Action<RawInputEventArgs> onNext) : IObserver<RawInputEventArgs>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(RawInputEventArgs value)
        {
            onNext(value);
        }
    }

    private sealed class StubGlobalClock : IGlobalClock
    {
        public PlayState PlayState { get; set; } = PlayState.Run;

        public IDisposable Subscribe(IObserver<TimeSpan> observer)
        {
            return new EmptyDisposable();
        }

        private sealed class EmptyDisposable : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }
}
