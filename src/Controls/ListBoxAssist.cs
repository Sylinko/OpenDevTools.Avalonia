using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace OpenDevTools.Avalonia.Controls;

/// <summary>
/// Attached helpers for virtualized <see cref="ItemsControl"/> / <see cref="ListBox"/> views.
/// </summary>
internal static class ListBoxAssist
{
    public static readonly AttachedProperty<bool> AlternateRowsProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, bool>("AlternateRows", typeof(ListBoxAssist));

    public static readonly AttachedProperty<bool> AutoScrollProperty =
        AvaloniaProperty.RegisterAttached<ListBox, bool>(
            "AutoScroll",
            typeof(ListBoxAssist),
            defaultBindingMode: BindingMode.TwoWay);

    private static readonly ConditionalWeakTable<ListBox, ListBoxAutoScrollController> AutoScrollControllers = [];

    static ListBoxAssist()
    {
        AlternateRowsProperty.Changed.AddClassHandler<ItemsControl>(OnAlternateRowsChanged);
        AutoScrollProperty.Changed.AddClassHandler<ListBox>(OnAutoScrollChanged);
    }

    public static bool GetAlternateRows(ItemsControl control) => control.GetValue(AlternateRowsProperty);

    public static void SetAlternateRows(ItemsControl control, bool value) => control.SetValue(AlternateRowsProperty, value);

    public static bool GetAutoScroll(ListBox control) => control.GetValue(AutoScrollProperty);

    public static void SetAutoScroll(ListBox control, bool value) => control.SetValue(AutoScrollProperty, value);

    /// <summary>
    /// Scrolls <paramref name="item"/> into view without fighting <see cref="AutoScrollProperty"/>,
    /// disengaging auto-scroll automatically when jumping to a non-tail item.
    /// </summary>
    public static void ScrollIntoView(ListBox listBox, object? item)
    {
        ArgumentNullException.ThrowIfNull(listBox);
        if (item is null)
        {
            return;
        }

        if (AutoScrollControllers.TryGetValue(listBox, out var controller))
        {
            controller.ScrollIntoView(item);
            return;
        }

        listBox.ScrollIntoView(item);
    }

    private static void OnAlternateRowsChanged(ItemsControl control, AvaloniaPropertyChangedEventArgs e)
    {
        control.ContainerPrepared -= OnContainerPrepared;
        control.ContainerIndexChanged -= OnContainerIndexChanged;
        control.ContainerClearing -= OnContainerClearing;

        var enabled = GetAlternateRows(control);
        if (enabled)
        {
            control.ContainerPrepared += OnContainerPrepared;
            control.ContainerIndexChanged += OnContainerIndexChanged;
            control.ContainerClearing += OnContainerClearing;
        }

        foreach (var container in control.GetRealizedContainers())
        {
            var index = control.IndexFromContainer(container);
            container.Classes.Set("alt-row", enabled && index >= 0 && (index & 1) == 1);
        }
    }

    private static void OnAutoScrollChanged(ListBox listBox, AvaloniaPropertyChangedEventArgs e)
    {
        var controller = AutoScrollControllers.GetValue(listBox, static lb => new ListBoxAutoScrollController(lb));
        controller.OnAutoScrollChanged(GetAutoScroll(listBox));
    }

    private static void OnContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        e.Container.Classes.Set("alt-row", (e.Index & 1) == 1);
    }

    private static void OnContainerIndexChanged(object? sender, ContainerIndexChangedEventArgs e)
    {
        e.Container.Classes.Set("alt-row", (e.NewIndex & 1) == 1);
    }

    private static void OnContainerClearing(object? sender, ContainerClearingEventArgs e)
    {
        e.Container.Classes.Set("alt-row", false);
    }

    private sealed class ListBoxAutoScrollController
    {
        private const double BottomSnapThreshold = 8.0;
        private const double LayoutDeltaEpsilon = 0.5;
        private const double MinEstimatedRowHeight = 16.0;
        private const double MaxEstimatedRowHeight = 64.0;
        private const double DefaultEstimatedRowHeight = 24.0;

        private readonly ListBox _listBox;
        private INotifyCollectionChanged? _observedCollection;
        private ScrollViewer? _listScrollViewer;
        private ScrollBar? _verticalScrollBar;
        private bool _isAttached;
        private bool _isProgrammaticScroll;
        private bool _isScrollToEndPending;
        private bool _awaitingEnableScrollToEnd;
        private bool _isUserDraggingVerticalScrollBar;
        private double _pendingPausedEvictionOffsetDelta;
        private bool _isPausedCompensationPending;

        public ListBoxAutoScrollController(ListBox listBox)
        {
            _listBox = listBox;
            _listBox.AttachedToVisualTree += OnAttachedToVisualTree;
            _listBox.DetachedFromVisualTree += OnDetachedFromVisualTree;
            _listBox.TemplateApplied += OnListBoxTemplateApplied;
            _listBox.PropertyChanged += OnListBoxPropertyChanged;
            _listBox.AddHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged, RoutingStrategies.Tunnel);
            _listBox.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble);

            if (_listBox.IsAttachedToVisualTree())
            {
                OnAttachedToVisualTree(null, null);
            }
        }

        public void OnAutoScrollChanged(bool enabled)
        {
            if (!enabled)
            {
                _awaitingEnableScrollToEnd = false;
                return;
            }

            _pendingPausedEvictionOffsetDelta = 0;
            if (_isAttached && _listBox.ItemCount > 0)
            {
                _awaitingEnableScrollToEnd = true;
                RequestScrollToEnd();
            }
        }

        public void ScrollIntoView(object item)
        {
            if (GetAutoScroll(_listBox) &&
                _listBox.ItemCount > 0 &&
                !ReferenceEquals(_listBox.ItemsView[_listBox.ItemCount - 1], item))
            {
                SetAutoScrollValue(false);
            }

            _isProgrammaticScroll = true;
            try
            {
                _listBox.ScrollIntoView(item);
            }
            finally
            {
                _isProgrammaticScroll = false;
            }
        }

        private void SetAutoScrollValue(bool value)
        {
            if (GetAutoScroll(_listBox) != value)
            {
                _listBox.SetCurrentValue(AutoScrollProperty, value);
            }
        }

        private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs? e)
        {
            _isAttached = true;
            AttachObservedCollection();
            AttachListScrollViewer();
            if (GetAutoScroll(_listBox) && _listBox.ItemCount > 0)
            {
                RequestScrollToEnd();
            }
        }

        private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            _isAttached = false;
            DetachObservedCollection();
            DetachListScrollViewer();
            _pendingPausedEvictionOffsetDelta = 0;
            _awaitingEnableScrollToEnd = false;
            _isUserDraggingVerticalScrollBar = false;
        }

        private void OnListBoxPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property != ItemsControl.ItemsSourceProperty || !_isAttached)
            {
                return;
            }

            AttachObservedCollection();
            if (GetAutoScroll(_listBox) && _listBox.ItemCount > 0)
            {
                RequestScrollToEnd();
            }
        }

        private void OnListBoxTemplateApplied(object? sender, TemplateAppliedEventArgs e)
        {
            DetachListScrollViewer();
            if (_isAttached)
            {
                BindScrollViewer(e.NameScope.Find<ScrollViewer>("PART_ScrollViewer"));
            }
        }

        private void AttachObservedCollection()
        {
            var next = _listBox.ItemsSource as INotifyCollectionChanged;
            if (ReferenceEquals(_observedCollection, next))
            {
                return;
            }

            DetachObservedCollection();
            _observedCollection = next;
            if (_observedCollection is not null)
            {
                _observedCollection.CollectionChanged += OnCollectionChanged;
            }
        }

        private void DetachObservedCollection()
        {
            if (_observedCollection is not null)
            {
                _observedCollection.CollectionChanged -= OnCollectionChanged;
                _observedCollection = null;
            }
        }

        private void AttachListScrollViewer()
        {
            if (_listScrollViewer is not null)
            {
                if (_verticalScrollBar is null)
                {
                    AttachVerticalScrollBar(
                        _listScrollViewer.GetVisualDescendants()
                            .OfType<ScrollBar>()
                            .FirstOrDefault(static sb => sb.Orientation == Orientation.Vertical));
                }

                return;
            }

            BindScrollViewer(_listBox.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault());
        }

        private void BindScrollViewer(ScrollViewer? viewer)
        {
            _listScrollViewer = viewer;
            if (viewer is null)
            {
                return;
            }

            viewer.ScrollChanged += OnListScrollChanged;
            viewer.TemplateApplied += OnScrollViewerTemplateApplied;
            AttachVerticalScrollBar(
                viewer.GetVisualDescendants()
                    .OfType<ScrollBar>()
                    .FirstOrDefault(static sb => sb.Orientation == Orientation.Vertical));

            if (GetAutoScroll(_listBox) && _listBox.ItemCount > 0)
            {
                RequestScrollToEnd();
            }
        }

        private void DetachListScrollViewer()
        {
            DetachVerticalScrollBar();
            if (_listScrollViewer is not null)
            {
                _listScrollViewer.ScrollChanged -= OnListScrollChanged;
                _listScrollViewer.TemplateApplied -= OnScrollViewerTemplateApplied;
                _listScrollViewer = null;
            }
        }

        private void OnScrollViewerTemplateApplied(object? sender, TemplateAppliedEventArgs e)
        {
            AttachVerticalScrollBar(e.NameScope.Find<ScrollBar>("PART_VerticalScrollBar"));
        }

        private void AttachVerticalScrollBar(ScrollBar? scrollBar)
        {
            if (ReferenceEquals(_verticalScrollBar, scrollBar))
            {
                return;
            }

            DetachVerticalScrollBar();
            _verticalScrollBar = scrollBar;
            if (_verticalScrollBar is not null)
            {
                _verticalScrollBar.AddHandler(InputElement.PointerPressedEvent, OnVerticalScrollBarPointerPressed, RoutingStrategies.Tunnel);
                _verticalScrollBar.AddHandler(InputElement.PointerReleasedEvent, OnVerticalScrollBarPointerReleased, RoutingStrategies.Tunnel);
                _verticalScrollBar.AddHandler(
                    InputElement.PointerCaptureLostEvent,
                    OnVerticalScrollBarPointerCaptureLost,
                    RoutingStrategies.Tunnel);
            }
        }

        private void DetachVerticalScrollBar()
        {
            if (_verticalScrollBar is not null)
            {
                _verticalScrollBar.RemoveHandler(InputElement.PointerPressedEvent, OnVerticalScrollBarPointerPressed);
                _verticalScrollBar.RemoveHandler(InputElement.PointerReleasedEvent, OnVerticalScrollBarPointerReleased);
                _verticalScrollBar.RemoveHandler(InputElement.PointerCaptureLostEvent, OnVerticalScrollBarPointerCaptureLost);
                _verticalScrollBar = null;
            }

            _isUserDraggingVerticalScrollBar = false;
        }

        private void OnVerticalScrollBarPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            _isUserDraggingVerticalScrollBar = true;
        }

        private void OnVerticalScrollBarPointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            _isUserDraggingVerticalScrollBar = false;
        }

        private void OnVerticalScrollBarPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            _isUserDraggingVerticalScrollBar = false;
        }

        private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
        {
            if (Math.Abs(e.Delta.Y) < 0.001)
            {
                return;
            }

            if (CanInnerScrollViewerConsume(e.Source as Visual, e.Delta.Y))
            {
                return;
            }

            if (e.Delta.Y > 0 && GetAutoScroll(_listBox))
            {
                SetAutoScrollValue(false);
            }
            else if (e.Delta.Y < 0 && !GetAutoScroll(_listBox) && _listScrollViewer is { } viewer)
            {
                var maxOffsetY = Math.Max(0.0, viewer.Extent.Height - viewer.Viewport.Height);
                if (viewer.Offset.Y >= maxOffsetY - BottomSnapThreshold)
                {
                    SetAutoScrollValue(true);
                }
            }
        }

        private void OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Handled || e.Source is TextBox)
            {
                return;
            }

            switch (e.Key)
            {
                case Key.PageUp:
                case Key.Up:
                case Key.Home:
                    SetAutoScrollValue(false);
                    break;
                case Key.End:
                    SetAutoScrollValue(true);
                    RequestScrollToEnd();
                    break;
            }
        }

        private bool CanInnerScrollViewerConsume(Visual? source, double deltaY)
        {
            var current = source;
            while (current is not null && !ReferenceEquals(current, _listBox))
            {
                if (current is ScrollViewer innerViewer && !ReferenceEquals(innerViewer, _listScrollViewer))
                {
                    var maxOffsetY = Math.Max(0.0, innerViewer.Extent.Height - innerViewer.Viewport.Height);
                    if (maxOffsetY > LayoutDeltaEpsilon)
                    {
                        if (deltaY > 0 && innerViewer.Offset.Y > LayoutDeltaEpsilon)
                        {
                            return true;
                        }

                        if (deltaY < 0 && innerViewer.Offset.Y < maxOffsetY - LayoutDeltaEpsilon)
                        {
                            return true;
                        }
                    }
                }

                current = current.GetVisualParent();
            }

            return false;
        }

        private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add:
                    if (GetAutoScroll(_listBox) && _listBox.ItemCount > 0)
                    {
                        RequestScrollToEnd();
                    }

                    break;
                case NotifyCollectionChangedAction.Reset:
                    _pendingPausedEvictionOffsetDelta = 0;
                    if (GetAutoScroll(_listBox) && _listBox.ItemCount > 0)
                    {
                        RequestScrollToEnd();
                    }

                    break;
                case NotifyCollectionChangedAction.Remove:
                    HandleRemovedItems(e);
                    break;
            }
        }

        private void HandleRemovedItems(NotifyCollectionChangedEventArgs e)
        {
            if (GetAutoScroll(_listBox) ||
                e.OldItems is not { Count: > 0 } removed ||
                _listScrollViewer is not { } viewer ||
                _isUserDraggingVerticalScrollBar)
            {
                return;
            }

            var priorCount = _listBox.ItemCount + removed.Count;
            var estimatedRowHeight = priorCount > 0 && viewer.Extent.Height > 0 ?
                Math.Clamp(viewer.Extent.Height / priorCount, MinEstimatedRowHeight, MaxEstimatedRowHeight) :
                DefaultEstimatedRowHeight;

            var firstVisibleIndex = (int)Math.Floor(viewer.Offset.Y / estimatedRowHeight);
            if (e.OldStartingIndex >= firstVisibleIndex)
            {
                return;
            }

            var aboveCount = Math.Min(removed.Count, firstVisibleIndex - e.OldStartingIndex);
            if (aboveCount <= 0)
            {
                return;
            }

            _pendingPausedEvictionOffsetDelta += aboveCount * estimatedRowHeight;
            if (!_isPausedCompensationPending)
            {
                _isPausedCompensationPending = true;
                Dispatcher.UIThread.Post(ApplyPendingPausedEvictionCompensation, DispatcherPriority.Loaded);
            }
        }

        private void ApplyPendingPausedEvictionCompensation()
        {
            _isPausedCompensationPending = false;
            var delta = _pendingPausedEvictionOffsetDelta;
            _pendingPausedEvictionOffsetDelta = 0;

            if (!_isAttached ||
                delta <= LayoutDeltaEpsilon ||
                _isUserDraggingVerticalScrollBar ||
                _listScrollViewer is not { } viewer ||
                GetAutoScroll(_listBox))
            {
                return;
            }

            var maxOffsetY = Math.Max(0.0, viewer.Extent.Height - viewer.Viewport.Height);
            var targetY = Math.Clamp(viewer.Offset.Y - delta, 0.0, maxOffsetY);
            if (Math.Abs(targetY - viewer.Offset.Y) <= LayoutDeltaEpsilon)
            {
                return;
            }

            _isProgrammaticScroll = true;
            try
            {
                viewer.Offset = new Vector(viewer.Offset.X, targetY);
            }
            finally
            {
                _isProgrammaticScroll = false;
            }
        }

        private void OnListScrollChanged(object? sender, ScrollChangedEventArgs e)
        {
            if (_listScrollViewer is not { } viewer)
            {
                return;
            }

            var maxOffsetY = Math.Max(0.0, viewer.Extent.Height - viewer.Viewport.Height);
            var extentOrViewportChanged = Math.Abs(e.ExtentDelta.Y) > LayoutDeltaEpsilon ||
                Math.Abs(e.ViewportDelta.Y) > LayoutDeltaEpsilon;

            if (GetAutoScroll(_listBox))
            {
                if (_awaitingEnableScrollToEnd)
                {
                    if (extentOrViewportChanged && viewer.Offset.Y < maxOffsetY - LayoutDeltaEpsilon)
                    {
                        PinViewerToBottom(viewer, maxOffsetY);
                    }

                    return;
                }

                if (_isUserDraggingVerticalScrollBar && e.OffsetDelta.Y < -LayoutDeltaEpsilon)
                {
                    SetAutoScrollValue(false);
                    return;
                }

                if (extentOrViewportChanged)
                {
                    if (viewer.Offset.Y < maxOffsetY - LayoutDeltaEpsilon)
                    {
                        PinViewerToBottom(viewer, maxOffsetY);
                    }

                    return;
                }

                if (!_isProgrammaticScroll && e.OffsetDelta.Y < -LayoutDeltaEpsilon)
                {
                    SetAutoScrollValue(false);
                }
            }
            else if (!_isProgrammaticScroll &&
                     e.OffsetDelta.Y > LayoutDeltaEpsilon &&
                     (!extentOrViewportChanged || _isUserDraggingVerticalScrollBar) &&
                     viewer.Offset.Y >= maxOffsetY - BottomSnapThreshold)
            {
                SetAutoScrollValue(true);
            }
        }

        private void PinViewerToBottom(ScrollViewer viewer, double maxOffsetY)
        {
            _isProgrammaticScroll = true;
            try
            {
                viewer.Offset = new Vector(viewer.Offset.X, maxOffsetY);
            }
            finally
            {
                _isProgrammaticScroll = false;
            }
        }

        private void RequestScrollToEnd()
        {
            if (_isScrollToEndPending)
            {
                return;
            }

            _isScrollToEndPending = true;
            Dispatcher.UIThread.Post(ExecuteScrollToEnd, DispatcherPriority.Loaded);
        }

        private void ExecuteScrollToEnd()
        {
            _isScrollToEndPending = false;
            _awaitingEnableScrollToEnd = false;
            if (!_isAttached || !GetAutoScroll(_listBox) || _listBox.ItemCount == 0)
            {
                return;
            }

            AttachListScrollViewer();
            if (_listScrollViewer is { } viewer)
            {
                var maxOffsetY = Math.Max(0.0, viewer.Extent.Height - viewer.Viewport.Height);
                PinViewerToBottom(viewer, maxOffsetY);
            }
            else
            {
                _isProgrammaticScroll = true;
                try
                {
                    if (_listBox.ItemsView[_listBox.ItemCount - 1] is { } lastItem)
                    {
                        _listBox.ScrollIntoView(lastItem);
                    }
                }
                finally
                {
                    _isProgrammaticScroll = false;
                }
            }
        }
    }
}
