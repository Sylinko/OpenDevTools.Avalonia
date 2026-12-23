using System.Collections;
using System.Collections.Specialized;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia.Animation;
using Avalonia.Collections;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;

namespace OpenDevTools.Avalonia.Internals;

/// <summary>
/// Single isolation boundary for all Avalonia internal APIs and 12.x compatibility helpers.
/// All IgnoresAccessChecksTo-dependent calls must live in this class.
/// </summary>
internal static partial class AvaloniaInternals
{
    private const int DevToolsWalkFastPathLimit = 16;

    private static readonly ConditionalWeakTable<object, object> ObjectOwnershipCache = new();
    private static readonly object HostMarker = new();
    private static readonly object DevToolsMarker = new();

    [ThreadStatic]
    private static Stack<Visual>? s_markStack;

    [ThreadStatic]
    private static int s_devToolsLogSuppressionDepth;

    // Cannot use [UnsafeAccessor]: field type is Dictionary<RoutedEvent, List<Interactive.EventSubscription>>,
    // and Interactive.EventSubscription is a private nested type that cannot be referenced directly.
    private static readonly FieldInfo? InteractiveEventHandlersField =
        typeof(Interactive).GetField("_eventHandlers", BindingFlags.Instance | BindingFlags.NonPublic);

    public static bool IsSuppressingDevToolsLogs => s_devToolsLogSuppressionDepth > 0;

    public static DevToolsLogSuppressionScope SuppressDevToolsLogs()
    {
        s_devToolsLogSuppressionDepth++;
        return new DevToolsLogSuppressionScope(true);
    }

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

    public static bool IsOwnedByTopLevel(TopLevel? candidate, TopLevel owner)
    {
        if (candidate is null)
        {
            return false;
        }

        var current = candidate;
        for (var i = 0; i < DevToolsWalkFastPathLimit; i++)
        {
            if (ReferenceEquals(current, owner))
            {
                return true;
            }

            if (current is PopupRoot popupRoot)
            {
                current = GetPopupParentTopLevel(popupRoot);
                continue;
            }

            return false;
        }

        return false;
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
        return Disposable.Create(() => classes.RemoveListener(listener));
    }

    public static IDisposable SubscribeCollectionChanged(
        INotifyCollectionChanged source,
        NotifyCollectionChangedEventHandler handler)
    {
        source.CollectionChanged += handler;
        return Disposable.Create(() => source.CollectionChanged -= handler);
    }

    public static bool? HasInstanceEventHandler(Interactive target, RoutedEvent routedEvent)
    {
        if (InteractiveEventHandlersField is null)
        {
            return null;
        }

        try
        {
            return InteractiveEventHandlersField.GetValue(target) switch
            {
                null => false,
                IDictionary dict => dict.Contains(routedEvent),
                _ => null,
            };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="obj"/> currently belongs to a host (non-DevTools) top-level,
    /// or previously did before detaching (e.g. during <c>Control.Unloaded</c> or post-detach events).
    /// DevTools controls and never-attached objects always return <c>false</c>.
    /// </summary>
    public static bool IsHostEventTarget(object? obj)
    {
        if (obj is null)
        {
            return false;
        }

        if (TryGetKnownOwnership(obj, out var isDevTools))
        {
            return !isDevTools;
        }

        return TryResolveOwnership(obj, out isDevTools) && !isDevTools;
    }

    public static void MarkDevToolsSubtree(Visual? root)
    {
        if (root is null)
        {
            return;
        }

        var stack = s_markStack ??= new Stack<Visual>();
        try
        {
            stack.Push(root);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                if (!ObjectOwnershipCache.TryGetValue(current, out var existing) ||
                    !ReferenceEquals(existing, DevToolsMarker))
                {
                    ObjectOwnershipCache.AddOrUpdate(current, DevToolsMarker);
                }

                var children = current.VisualChildren;
                foreach (var child in children)
                {
                    stack.Push(child);
                }
            }
        }
        finally
        {
            stack.Clear();
        }
    }

    public static bool TryGetKnownOwnership(object? obj, out bool isDevTools)
    {
        if (obj is null)
        {
            isDevTools = false;
            return false;
        }

        if (obj is IDevToolsRoot || IsDevToolsAssemblyType(obj.GetType()))
        {
            isDevTools = true;
            return true;
        }

        if (ObjectOwnershipCache.TryGetValue(obj, out var marker))
        {
            isDevTools = ReferenceEquals(marker, DevToolsMarker);
            return true;
        }

        isDevTools = false;
        return false;
    }

    public static bool DoesBelongToDevTools(object? obj)
    {
        if (obj is null)
        {
            return false;
        }

        if (TryGetKnownOwnership(obj, out var isDevTools))
        {
            return isDevTools;
        }

        return TryResolveOwnership(obj, out isDevTools) && isDevTools;
    }

    private static bool IsDevToolsAssemblyType(Type type) => type.Assembly == typeof(AvaloniaInternals).Assembly;

    private static bool TryResolveOwnership(object obj, out bool isDevTools)
    {
        isDevTools = false;

        HashSet<object>? visited = null;
        var current = obj;
        var steps = 0;

        while (current is not null)
        {
            if (steps >= DevToolsWalkFastPathLimit)
            {
                visited ??= new HashSet<object>(ReferenceEqualityComparer.Instance);
                if (!visited.Add(current))
                {
                    return false;
                }
            }

            steps++;

            if (TryGetKnownOwnership(current, out var ancestorIsDevTools))
            {
                ObjectOwnershipCache.TryAdd(obj, ancestorIsDevTools ? DevToolsMarker : HostMarker);
                isDevTools = ancestorIsDevTools;
                return true;
            }

            if (current is StyledElement { DataContext: { } dc } && IsDevToolsAssemblyType(dc.GetType()))
            {
                ObjectOwnershipCache.TryAdd(obj, DevToolsMarker);
                isDevTools = true;
                return true;
            }

            switch (current)
            {
                case PopupRoot popupRoot:
                    current = (object?)GetPopupParentTopLevel(popupRoot) ?? popupRoot.Parent;
                    continue;
                case TopLevel topLevel:
                    isDevTools = topLevel is IDevToolsRoot;
                    ObjectOwnershipCache.TryAdd(obj, isDevTools ? DevToolsMarker : HostMarker);
                    return true;
                case Visual visual:
                    current = visual.GetVisualParent() ?? visual.Parent ?? visual.TemplatedParent;
                    continue;
                case StyledElement styledElement:
                    current = styledElement.Parent ?? styledElement.TemplatedParent;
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

    public static bool IsModifierKey(Key key)
    {
        return key is Key.LeftCtrl or Key.RightCtrl
            or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt
            or Key.LWin or Key.RWin;
    }

    public static bool MatchesKeyGesture(KeyGesture? gesture, Key key, RawInputModifiers rawModifiers)
    {
        if (gesture is null)
        {
            return false;
        }

        var modifiers = ToKeyModifiers(rawModifiers);
        if (gesture.Key == Key.None)
        {
            if (gesture.KeyModifiers == KeyModifiers.None || !IsModifierKey(key))
            {
                return false;
            }

            var merged = MergeModifierKey(key, modifiers);
            return merged == gesture.KeyModifiers;
        }

        return gesture.Key == key && modifiers == gesture.KeyModifiers;
    }

    internal ref struct DevToolsLogSuppressionScope(bool active)
    {
        private bool _active = active;

        public void Dispose()
        {
            if (!_active)
            {
                return;
            }

            _active = false;
            if (s_devToolsLogSuppressionDepth > 0)
            {
                s_devToolsLogSuppressionDepth--;
            }
        }
    }

    private sealed class ClassesChangedAdapter(Action onChanged) : IClassesChangedListener
    {
        public void Changed()
        {
            onChanged();
        }
    }
}
