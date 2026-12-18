using System.Collections.Specialized;
using Avalonia.Animation;
using Avalonia.Collections;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using ClassicDiagnostics.Avalonia.Common;

namespace ClassicDiagnostics.Avalonia.Internals;

/// <summary>
/// Single isolation boundary for all Avalonia internal APIs and 12.x compatibility helpers.
/// All IgnoresAccessChecksTo-dependent calls must live in this class.
/// </summary>
internal static class AvaloniaInternals
{
    public static IInputManager? GetInputManager()
    {
        return AvaloniaLocator.Current.GetService<IInputManager>();
    }

    public static KeyboardDevice? GetKeyboardDevice()
    {
        return AvaloniaLocator.Current.GetService<IKeyboardDevice>() as KeyboardDevice;
    }

    public static IGlobalClock? GetGlobalClock()
    {
        return AvaloniaLocator.Current.GetService<IGlobalClock>();
    }

    public static void SetGlobalClock(IGlobalClock clock)
    {
        AvaloniaLocator.CurrentMutable.Bind<IGlobalClock>().ToConstant(clock);
    }

    public static IClock? GetAnimatableClock(Animatable target)
    {
        return target.GetValue(Animatable.ClockProperty);
    }

    public static void SetAnimatableClock(Animatable target, IClock? clock)
    {
        target.SetValue(Animatable.ClockProperty, clock);
    }

    public static IInputElement? GetPointerOverElement(IInputRoot? inputRoot)
    {
        return inputRoot?.PointerOverElement;
    }

    public static TopLevel? TryGetTopLevel(IInputRoot? inputRoot)
    {
        return inputRoot?.FocusRoot switch
        {
            TopLevel topLevel => topLevel,
            Visual visual => TopLevel.GetTopLevel(visual),
            _ => null,
        };
    }

    public static bool TryPointToScreen(Visual visual, Point clientPoint, out PixelPoint screenPoint)
    {
        if (visual.GetVisualRoot() is null)
        {
            screenPoint = default;
            return false;
        }

        screenPoint = visual.PointToScreen(clientPoint);
        return true;
    }

    public static bool TryPointToClient(Visual visual, PixelPoint screenPoint, out Point clientPoint)
    {
        if (visual.GetVisualRoot() is null)
        {
            clientPoint = default;
            return false;
        }

        clientPoint = visual.PointToClient(screenPoint);
        return true;
    }

    public static void AttachPopupClosing(Popup popup, EventHandler<CancelEventArgs> handler)
    {
        popup.Closing += handler;
    }

    public static void DetachPopupClosing(Popup popup, EventHandler<CancelEventArgs> handler)
    {
        popup.Closing -= handler;
    }

    public static IPopupHost? GetPopupHost(Popup popup)
    {
        return popup.Host;
    }

    public static TopLevel GetPopupParentTopLevel(PopupRoot popupRoot)
    {
        return popupRoot.ParentTopLevel;
    }

    public static TopLevel? GetSingleViewTopLevel(ISingleViewApplicationLifetime lifetime)
    {
        return lifetime switch
        {
            ISingleTopLevelApplicationLifetime { TopLevel: { } topLevel } => topLevel,
            { MainView: { } mainView } => TopLevel.GetTopLevel(mainView),
            _ => null,
        };
    }

    public static IAvaloniaReadOnlyList<Visual> GetVisualChildren(Visual visual)
    {
        return visual.VisualChildren;
    }

    public static IReadOnlyList<IValueFrameDiagnostic> GetStyleValueFrames(StyledElement element)
    {
        return element.GetValueStoreDiagnostic().AppliedFrames;
    }

    public static IDisposable SubscribeClassesChanged(Classes classes, Action onChanged)
    {
        var listener = new ClassesChangedAdapter(onChanged);
        classes.AddListener(listener);
        return new ActionDisposable(() => classes.RemoveListener(listener));
    }

    public static IDisposable SubscribeCollectionChanged(
        INotifyCollectionChanged source,
        NotifyCollectionChangedEventHandler handler)
    {
        source.CollectionChanged += handler;
        return new ActionDisposable(() => source.CollectionChanged -= handler);
    }

    public static bool DoesBelongToDevTools(object? obj)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var current = obj;

        while (current is not null && visited.Add(current))
        {
            switch (current)
            {
                case IDevToolsRoot:
                    return true;
                case PopupRoot popupRoot:
                    current = popupRoot.Parent ?? GetPopupParentTopLevel(popupRoot);
                    continue;
                case Visual visual:
                    if (TopLevel.GetTopLevel(visual) is { } topLevel && !ReferenceEquals(topLevel, visual))
                    {
                        if (topLevel is IDevToolsRoot)
                        {
                            return true;
                        }

                        current = topLevel;
                        continue;
                    }

                    current = visual.GetVisualParent() ?? visual.Parent;
                    continue;
                case StyledElement styledElement:
                    current = styledElement.Parent;
                    continue;
                default:
                    return false;
            }
        }

        return false;
    }

    public static KeyModifiers ToKeyModifiers(RawInputModifiers modifiers)
    {
        return (KeyModifiers)(modifiers & RawInputModifiers.KeyboardMask);
    }

    public static KeyModifiers MergeModifierKey(Key key, KeyModifiers modifiers)
    {
        return key switch
        {
            Key.LeftCtrl or Key.RightCtrl => modifiers | KeyModifiers.Control,
            Key.LeftShift or Key.RightShift => modifiers | KeyModifiers.Shift,
            Key.LeftAlt or Key.RightAlt => modifiers | KeyModifiers.Alt,
            Key.LWin or Key.RWin => modifiers | KeyModifiers.Meta,
            _ => modifiers,
        };
    }

    public static bool MatchesKeyGesture(KeyGesture gesture, Key key, RawInputModifiers rawModifiers)
    {
        var modifiers = ToKeyModifiers(rawModifiers);
        if (gesture.Key == Key.None)
        {
            var merged = MergeModifierKey(key, modifiers);
            return merged != KeyModifiers.None && (merged & gesture.KeyModifiers) == gesture.KeyModifiers;
        }

        return gesture.Key == key && modifiers == gesture.KeyModifiers;
    }

    private sealed class ClassesChangedAdapter(Action onChanged) : IClassesChangedListener
    {
        public void Changed()
        {
            onChanged();
        }
    }
}