using System.Collections.Concurrent;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace OpenDevTools.Avalonia.Services.Events;

internal enum EventCategory
{
    Input,
    Focus,
    Control,
    Layout,
    Lifecycle,
    Other,
}

internal enum EventTargetScope
{
    AllOnRoute,
    SourceOnly,
    HandledHere,
}

internal enum EventRecorderChangeKind
{
    Appended,
    Coalesced,
    Cleared,
    StateChanged,
}

internal static class EventClassification
{
    private static readonly ConcurrentDictionary<RoutedEvent, EventCategory> CategoryCache = new();

    public static EventCategory Classify(RoutedEvent routedEvent)
    {
        return CategoryCache.GetOrAdd(routedEvent, ClassifyCore);
    }

    private static EventCategory ClassifyCore(RoutedEvent routedEvent)
    {
        var name = routedEvent.Name;
        var argsType = routedEvent.EventArgsType;
        var ownerName = routedEvent.OwnerType.Name;

        if (typeof(PointerEventArgs).IsAssignableFrom(argsType) ||
            typeof(PointerCaptureLostEventArgs).IsAssignableFrom(argsType) ||
            typeof(KeyEventArgs).IsAssignableFrom(argsType) ||
            typeof(TextInputEventArgs).IsAssignableFrom(argsType) ||
            typeof(TextChangedEventArgs).IsAssignableFrom(argsType) ||
            typeof(TextChangingEventArgs).IsAssignableFrom(argsType) ||
            typeof(TappedEventArgs).IsAssignableFrom(argsType) ||
            typeof(HoldingRoutedEventArgs).IsAssignableFrom(argsType) ||
            typeof(PinchEventArgs).IsAssignableFrom(argsType) ||
            typeof(PinchEndedEventArgs).IsAssignableFrom(argsType) ||
            typeof(ScrollGestureEventArgs).IsAssignableFrom(argsType) ||
            typeof(ScrollGestureEndedEventArgs).IsAssignableFrom(argsType) ||
            typeof(ScrollGestureInertiaStartingEventArgs).IsAssignableFrom(argsType) ||
            typeof(PullGestureEventArgs).IsAssignableFrom(argsType) ||
            typeof(PullGestureEndedEventArgs).IsAssignableFrom(argsType) ||
            typeof(DragEventArgs).IsAssignableFrom(argsType) ||
            typeof(ContextRequestedEventArgs).IsAssignableFrom(argsType) ||
            string.Equals(ownerName, "Gestures", StringComparison.Ordinal) ||
            name.StartsWith("Pointer", StringComparison.Ordinal) ||
            name.StartsWith("Key", StringComparison.Ordinal) ||
            name.StartsWith("TextInput", StringComparison.Ordinal) ||
            name is "TextChanged" or "TextChanging" or "Drop" or "ContextRequested" or "ContextCanceled" ||
            name.Contains("Tapped", StringComparison.Ordinal) ||
            name.Contains("Holding", StringComparison.Ordinal) ||
            name.Contains("Pinch", StringComparison.Ordinal) ||
            name.Contains("Pull", StringComparison.Ordinal) ||
            name.Contains("ScrollGesture", StringComparison.Ordinal) ||
            name.StartsWith("Drag", StringComparison.Ordinal))
        {
            return EventCategory.Input;
        }

        if (typeof(FocusChangedEventArgs).IsAssignableFrom(argsType) ||
            name.Contains("Focus", StringComparison.Ordinal))
        {
            return EventCategory.Focus;
        }

        if (typeof(SizeChangedEventArgs).IsAssignableFrom(argsType) ||
            typeof(EffectiveViewportChangedEventArgs).IsAssignableFrom(argsType) ||
            typeof(RequestBringIntoViewEventArgs).IsAssignableFrom(argsType) ||
            name is "SizeChanged" or "EffectiveViewportChanged" or "RequestBringIntoView" or "HorizontalSnapPointsChanged" or "VerticalSnapPointsChanged")
        {
            return EventCategory.Layout;
        }

        if (typeof(SelectionChangedEventArgs).IsAssignableFrom(argsType) ||
            typeof(ScrollChangedEventArgs).IsAssignableFrom(argsType) ||
            typeof(RangeBaseValueChangedEventArgs).IsAssignableFrom(argsType) ||
            name is "Click" or "SelectionChanged" or "ScrollChanged" or "ValueChanged" or "IsCheckedChanged" or "Checked" or "Unchecked" or "Indeterminate" or "Expanding" or "Expanded" or "Collapsing" or "Collapsed" or "SubmenuOpened" or "SubmenuClosed")
        {
            return EventCategory.Control;
        }

        if (typeof(TemplateAppliedEventArgs).IsAssignableFrom(argsType) ||
            name is "Loaded" or "Unloaded" or "Opened" or "Closed" or "Initialized" or "TemplateApplied" ||
            name.StartsWith("Attached", StringComparison.Ordinal) ||
            name.StartsWith("Detached", StringComparison.Ordinal))
        {
            return EventCategory.Lifecycle;
        }

        return EventCategory.Other;
    }

    public static bool IsHighFrequency(RoutedEvent routedEvent)
    {
        return ReferenceEquals(routedEvent, InputElement.PointerMovedEvent) ||
               ReferenceEquals(routedEvent, InputElement.PointerEnteredEvent) ||
               ReferenceEquals(routedEvent, InputElement.PointerExitedEvent) ||
               ReferenceEquals(routedEvent, InputElement.PointerWheelChangedEvent);
    }
}
