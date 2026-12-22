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

    private static readonly ConditionalWeakTable<ItemsControl, AlternateRowsController> AlternateRowsControllers = [];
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
        var controller = AlternateRowsControllers.GetValue(control, static c => new AlternateRowsController(c));
        controller.SetEnabled(GetAlternateRows(control));
    }

    private static void OnAutoScrollChanged(ListBox listBox, AvaloniaPropertyChangedEventArgs e)
    {
        var controller = AutoScrollControllers.GetValue(listBox, static lb => new ListBoxAutoScrollController(lb));
        controller.OnAutoScrollChanged(GetAutoScroll(listBox));
    }

    private abstract class ItemsControlAttachmentBase<TControl> where TControl : ItemsControl
    {
        private bool _isObservingCollection;

        protected ItemsControlAttachmentBase(TControl control)
        {
            Control = control;
            Control.AttachedToVisualTree += OnAttachedToVisualTree;
            Control.DetachedFromVisualTree += OnDetachedFromVisualTree;
            Control.TemplateApplied += OnTemplateApplied;
        }

        protected TControl Control { get; }

        protected bool IsAttached { get; private set; }

        protected ScrollViewer? ScrollViewer { get; private set; }

        protected void InitializeIfAttached()
        {
            if (Control.IsAttachedToVisualTree())
            {
                OnAttachedToVisualTree(null, null);
            }
        }

        protected void RefreshScrollViewer()
        {
            if (ScrollViewer is null && IsAttached)
            {
                SetScrollViewer(Control.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault());
            }
        }

        protected void AttachCollectionObserver()
        {
            if (_isObservingCollection)
            {
                return;
            }

            Control.ItemsView.CollectionChanged += OnCollectionChangedCore;
            _isObservingCollection = true;
        }

        protected void DetachCollectionObserver()
        {
            if (!_isObservingCollection)
            {
                return;
            }

            Control.ItemsView.CollectionChanged -= OnCollectionChangedCore;
            _isObservingCollection = false;
        }

        protected virtual void OnAttached()
        {
        }

        protected virtual void OnDetached()
        {
        }

        protected virtual void OnScrollViewerChanged(ScrollViewer? oldViewer, ScrollViewer? newViewer)
        {
        }

        protected virtual void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
        {
        }

        private void SetScrollViewer(ScrollViewer? next)
        {
            if (ReferenceEquals(ScrollViewer, next))
            {
                return;
            }

            var previous = ScrollViewer;
            ScrollViewer = next;
            OnScrollViewerChanged(previous, next);
        }

        private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs? e)
        {
            IsAttached = true;
            RefreshScrollViewer();
            OnAttached();
        }

        private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            IsAttached = false;
            DetachCollectionObserver();
            SetScrollViewer(null);
            OnDetached();
        }

        private void OnTemplateApplied(object? sender, TemplateAppliedEventArgs e)
        {
            SetScrollViewer(IsAttached ? e.NameScope.Find<ScrollViewer>("PART_ScrollViewer") : null);
        }

        private void OnCollectionChangedCore(object? sender, NotifyCollectionChangedEventArgs e)
        {
            OnCollectionChanged(e);
        }
    }

    /// <summary>
    /// Tracks a 1-bit parity offset so head/above-viewport removals and insertions never
    /// invert zebra stripes across surviving visible rows while keeping adjacent rows strictly alternating.
    /// </summary>
    private sealed class AlternateRowsController : ItemsControlAttachmentBase<ItemsControl>
    {
        private bool _isEnabled;
        private int _parityOffset;

        public AlternateRowsController(ItemsControl control) : base(control)
        {
            InitializeIfAttached();
        }

        public void SetEnabled(bool enabled)
        {
            if (_isEnabled == enabled)
            {
                SyncRealizedContainers();
                return;
            }

            _isEnabled = enabled;
            Control.ContainerPrepared -= OnContainerPrepared;
            Control.ContainerIndexChanged -= OnContainerIndexChanged;
            Control.ContainerClearing -= OnContainerClearing;

            if (enabled)
            {
                Control.ContainerPrepared += OnContainerPrepared;
                Control.ContainerIndexChanged += OnContainerIndexChanged;
                Control.ContainerClearing += OnContainerClearing;
                if (IsAttached)
                {
                    AttachCollectionObserver();
                }
            }
            else
            {
                _parityOffset = 0;
                DetachCollectionObserver();
            }

            SyncRealizedContainers();
        }

        protected override void OnAttached()
        {
            if (_isEnabled)
            {
                AttachCollectionObserver();
            }

            SyncRealizedContainers();
        }

        protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Reset:
                    _parityOffset = 0;
                    SyncRealizedContainers();
                    break;
                case NotifyCollectionChangedAction.Remove:
                    if (Control.ItemCount == 0)
                    {
                        _parityOffset = 0;
                        return;
                    }

                    if (e is { OldItems: { Count: > 0 } removed, OldStartingIndex: >= 0 } &&
                        (removed.Count & 1) == 1 &&
                        ShouldFlipParityOnRemove(e.OldStartingIndex))
                    {
                        _parityOffset ^= 1;
                        SyncRealizedContainers();
                    }

                    break;
                case NotifyCollectionChangedAction.Add:
                    if (e is { NewItems: { Count: > 0 } added, NewStartingIndex: >= 0 } &&
                        Control.ItemCount > added.Count &&
                        (added.Count & 1) == 1 &&
                        ShouldFlipParityOnAdd(e.NewStartingIndex, added.Count))
                    {
                        _parityOffset ^= 1;
                        SyncRealizedContainers();
                    }

                    break;
            }
        }

        private void OnContainerPrepared(object? sender, ContainerPreparedEventArgs e)
        {
            e.Container.Classes.Set("alt-row", ((e.Index + _parityOffset) & 1) == 1);
        }

        private void OnContainerIndexChanged(object? sender, ContainerIndexChangedEventArgs e)
        {
            e.Container.Classes.Set("alt-row", ((e.NewIndex + _parityOffset) & 1) == 1);
        }

        private void OnContainerClearing(object? sender, ContainerClearingEventArgs e)
        {
            e.Container.Classes.Set("alt-row", false);
        }

        private bool ShouldFlipParityOnRemove(int oldStartingIndex)
        {
            if (oldStartingIndex == 0)
            {
                return true;
            }

            var anchorIndex = TryGetParityAnchorIndex();
            return anchorIndex >= 0 && oldStartingIndex <= anchorIndex;
        }

        private bool ShouldFlipParityOnAdd(int newStartingIndex, int addedCount)
        {
            if (newStartingIndex == 0)
            {
                return true;
            }

            var anchorIndex = TryGetParityAnchorIndex();
            return anchorIndex >= 0 && anchorIndex >= newStartingIndex + addedCount;
        }

        private int TryGetParityAnchorIndex()
        {
            if (Control.ItemsPanelRoot is VariableHeightVirtualizingStackPanel vhPanel)
            {
                return vhPanel.TryGetVisibleAnchorIndex();
            }

            RefreshScrollViewer();
            if (ScrollViewer is not { Viewport.Height: > 0 } scrollViewer)
            {
                return -1;
            }

            var selectedItem = (Control as SelectingItemsControl)?.SelectedItem;
            var minIndex = int.MaxValue;
            foreach (var container in Control.GetRealizedContainers())
            {
                var index = Control.IndexFromContainer(container);
                if (index < 0 || container.Bounds.Height <= 0)
                {
                    continue;
                }

                if (container.TranslatePoint(default, scrollViewer) is not { } pt ||
                    pt.Y + container.Bounds.Height <= 0.5 ||
                    pt.Y >= scrollViewer.Viewport.Height - 0.5)
                {
                    continue;
                }

                if (selectedItem is not null && ReferenceEquals(container.DataContext, selectedItem))
                {
                    return index;
                }

                if (index < minIndex)
                {
                    minIndex = index;
                }
            }

            return minIndex == int.MaxValue ? -1 : minIndex;
        }

        private void SyncRealizedContainers()
        {
            foreach (var container in Control.GetRealizedContainers())
            {
                var index = Control.IndexFromContainer(container);
                container.Classes.Set("alt-row", _isEnabled && index >= 0 && ((index + _parityOffset) & 1) == 1);
            }
        }
    }

    private sealed class ListBoxAutoScrollController : ItemsControlAttachmentBase<ListBox>
    {
        private const double BottomSnapThreshold = 8.0;
        private const double LayoutDeltaEpsilon = 0.5;
        private const double MinEstimatedRowHeight = 16.0;
        private const double MaxEstimatedRowHeight = 64.0;
        private const double DefaultEstimatedRowHeight = 24.0;

        private ScrollBar? _verticalScrollBar;
        private bool _isProgrammaticScroll;
        private bool _isScrollToEndPending;
        private bool _awaitingEnableScrollToEnd;
        private bool _isUserDraggingVerticalScrollBar;
        private double _pendingPausedEvictionOffsetDelta;
        private bool _isPausedCompensationPending;

        public ListBoxAutoScrollController(ListBox listBox) : base(listBox)
        {
            Control.AddHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged, RoutingStrategies.Tunnel);
            Control.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            InitializeIfAttached();
        }

        public void OnAutoScrollChanged(bool enabled)
        {
            (Control.ItemsPanelRoot as VariableHeightVirtualizingStackPanel)?.SyncScrollAnchoring();

            if (!enabled)
            {
                _awaitingEnableScrollToEnd = false;
                return;
            }

            _pendingPausedEvictionOffsetDelta = 0;
            if (IsAttached && Control.ItemCount > 0)
            {
                _awaitingEnableScrollToEnd = true;
                RequestScrollToEnd();
            }
        }

        public void ScrollIntoView(object item)
        {
            if (GetAutoScroll(Control) &&
                Control.ItemCount > 0 &&
                !ReferenceEquals(Control.ItemsView[Control.ItemCount - 1], item))
            {
                SetAutoScrollValue(false);
            }

            _isProgrammaticScroll = true;
            try
            {
                Control.ScrollIntoView(item);
            }
            finally
            {
                _isProgrammaticScroll = false;
            }
        }

        protected override void OnAttached()
        {
            AttachCollectionObserver();
            EnsureVerticalScrollBar();
            if (GetAutoScroll(Control) && Control.ItemCount > 0)
            {
                RequestScrollToEnd();
            }
        }

        protected override void OnDetached()
        {
            _pendingPausedEvictionOffsetDelta = 0;
            _awaitingEnableScrollToEnd = false;
            _isUserDraggingVerticalScrollBar = false;
        }

        protected override void OnScrollViewerChanged(ScrollViewer? oldViewer, ScrollViewer? newViewer)
        {
            DetachVerticalScrollBar();
            if (oldViewer is not null)
            {
                oldViewer.ScrollChanged -= OnListScrollChanged;
                oldViewer.TemplateApplied -= OnScrollViewerTemplateApplied;
            }

            if (newViewer is null)
            {
                return;
            }

            newViewer.ScrollChanged += OnListScrollChanged;
            newViewer.TemplateApplied += OnScrollViewerTemplateApplied;
            EnsureVerticalScrollBar();

            if (GetAutoScroll(Control) && Control.ItemCount > 0)
            {
                RequestScrollToEnd();
            }
        }

        protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add:
                    if (GetAutoScroll(Control) && Control.ItemCount > 0)
                    {
                        RequestScrollToEnd();
                    }

                    break;
                case NotifyCollectionChangedAction.Reset:
                    _pendingPausedEvictionOffsetDelta = 0;
                    if (GetAutoScroll(Control) && Control.ItemCount > 0)
                    {
                        RequestScrollToEnd();
                    }

                    break;
                case NotifyCollectionChangedAction.Remove:
                    HandleRemovedItems(e);
                    break;
            }
        }

        private void SetAutoScrollValue(bool value)
        {
            if (GetAutoScroll(Control) != value)
            {
                Control.SetCurrentValue(AutoScrollProperty, value);
            }
        }

        private void EnsureVerticalScrollBar()
        {
            if (_verticalScrollBar is null && ScrollViewer is { } viewer)
            {
                AttachVerticalScrollBar(
                    viewer.GetVisualDescendants()
                        .OfType<ScrollBar>()
                        .FirstOrDefault(static sb => sb.Orientation == Orientation.Vertical));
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
            if (_verticalScrollBar is null || !e.GetCurrentPoint(_verticalScrollBar).Properties.IsLeftButtonPressed)
            {
                return;
            }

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

            if (e.Delta.Y > 0 && GetAutoScroll(Control))
            {
                SetAutoScrollValue(false);
            }
            else if (e.Delta.Y < 0 && !GetAutoScroll(Control) && ScrollViewer is { } viewer)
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
            if (e.Handled || e.Source is TextBox or SelectableTextBlock)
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
            while (current is not null && !ReferenceEquals(current, Control))
            {
                if (current is ScrollViewer innerViewer && !ReferenceEquals(innerViewer, ScrollViewer))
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

        private void HandleRemovedItems(NotifyCollectionChangedEventArgs e)
        {
            if (GetAutoScroll(Control) ||
                Control.ItemsPanelRoot is VariableHeightVirtualizingStackPanel ||
                e.OldStartingIndex < 0 ||
                e.OldItems is not { Count: > 0 } removed ||
                ScrollViewer is not { } viewer ||
                _isUserDraggingVerticalScrollBar)
            {
                return;
            }

            var priorCount = Control.ItemCount + removed.Count;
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

            if (!IsAttached ||
                delta <= LayoutDeltaEpsilon ||
                _isUserDraggingVerticalScrollBar ||
                ScrollViewer is not { } viewer ||
                GetAutoScroll(Control))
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
            if (ScrollViewer is not { } viewer)
            {
                return;
            }

            var maxOffsetY = Math.Max(0.0, viewer.Extent.Height - viewer.Viewport.Height);
            var extentOrViewportChanged = Math.Abs(e.ExtentDelta.Y) > LayoutDeltaEpsilon ||
                Math.Abs(e.ViewportDelta.Y) > LayoutDeltaEpsilon;

            if (GetAutoScroll(Control))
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
            if (!IsAttached || !GetAutoScroll(Control) || Control.ItemCount == 0)
            {
                return;
            }

            RefreshScrollViewer();
            EnsureVerticalScrollBar();
            if (ScrollViewer is { } viewer)
            {
                var maxOffsetY = Math.Max(0.0, viewer.Extent.Height - viewer.Viewport.Height);
                PinViewerToBottom(viewer, maxOffsetY);
            }
            else
            {
                _isProgrammaticScroll = true;
                try
                {
                    if (Control.ItemsView[Control.ItemCount - 1] is { } lastItem)
                    {
                        Control.ScrollIntoView(lastItem);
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
