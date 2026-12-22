using System.Collections.Specialized;
using Avalonia.Controls.Generators;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using OpenDevTools.Avalonia.Internals;

namespace OpenDevTools.Avalonia.Controls;

/// <summary>
/// A pixel-scrolling vertical virtualizing panel for items with unknown or changing heights.
/// Tracks per-slot measured heights with a stable baseline estimate so expanding a single row
/// never pollutes unmeasured row estimates or causes upward viewport jumps.
/// </summary>
internal sealed class VariableHeightVirtualizingStackPanel : VirtualizingPanel
{
    public static readonly StyledProperty<double> EstimatedItemHeightProperty =
        AvaloniaProperty.Register<VariableHeightVirtualizingStackPanel, double>(
            nameof(EstimatedItemHeight),
            27,
            validate: static value => value > 0 && !double.IsNaN(value) && !double.IsInfinity(value));

    public static readonly StyledProperty<double> CacheLengthProperty =
        AvaloniaProperty.Register<VariableHeightVirtualizingStackPanel, double>(
            nameof(CacheLength),
            1.0,
            validate: static value => value >= 0 && !double.IsNaN(value) && !double.IsInfinity(value));

    public static readonly StyledProperty<double> RecycleHysteresisLengthProperty =
        AvaloniaProperty.Register<VariableHeightVirtualizingStackPanel, double>(
            nameof(RecycleHysteresisLength),
            0.5,
            validate: static value => value >= 0 && !double.IsNaN(value) && !double.IsInfinity(value));

    private const double MinRecycleHysteresisPixels = 400;

    private static readonly AttachedProperty<object?> RecycleKeyProperty =
        AvaloniaProperty.RegisterAttached<VariableHeightVirtualizingStackPanel, Control, object?>("RecycleKey");

    private static readonly object ItemIsItsOwnContainer = new();

    private readonly List<Slot> _slots = [];
    private readonly Dictionary<Control, int> _containerToIndex = [];
    private readonly Dictionary<object, Stack<Control>> _recyclePool = [];
    private readonly List<double> _prefixOffsets = [0];

    private Rect _viewport;
    private Rect _extendedViewport;
    private bool _hasViewport;
    private bool _isInLayout;
    private bool _isInDevToolsRoot;
    private bool _deferRecycleUntilArrange;
    private bool _isAdjustingScrollOffset;
    private bool _suppressScrollAnchoringForCurrentPass;
    private double _pendingRemovalOffsetDelta;
    private double _estimatedItemHeight;
    private IScrollAnchorProvider? _scrollAnchorProvider;
    private Control? _registeredAnchorCandidate;
    private ScrollViewer? _observedScrollViewer;
    private Control? _focusedElement;
    private int _focusedIndex = -1;
    private int _prefixDirtyIndex;
    private int _realizedStartIndex = -1;
    private int _realizedEndIndex = -1;
    private int _scrollToIndex = -1;
    private Control? _scrollToElement;

    static VariableHeightVirtualizingStackPanel()
    {
        EstimatedItemHeightProperty.Changed.AddClassHandler<VariableHeightVirtualizingStackPanel>((panel, args) =>
        {
            panel._estimatedItemHeight = args.GetNewValue<double>();
            panel.MarkPrefixDirty(0);
            panel.InvalidateMeasure();
        });

        CacheLengthProperty.Changed.AddClassHandler<VariableHeightVirtualizingStackPanel>((panel, _) =>
        {
            panel.RecalculateExtendedViewport();
            panel.InvalidateMeasure();
        });

        RecycleHysteresisLengthProperty.Changed.AddClassHandler<VariableHeightVirtualizingStackPanel>((panel, _) =>
            panel.InvalidateMeasure());
    }

    public VariableHeightVirtualizingStackPanel()
    {
        _estimatedItemHeight = EstimatedItemHeight;
        EffectiveViewportChanged += OnEffectiveViewportChanged;
    }

    public double EstimatedItemHeight
    {
        get => GetValue(EstimatedItemHeightProperty);
        set => SetValue(EstimatedItemHeightProperty, value);
    }

    public double CacheLength
    {
        get => GetValue(CacheLengthProperty);
        set => SetValue(CacheLengthProperty, value);
    }

    public double RecycleHysteresisLength
    {
        get => GetValue(RecycleHysteresisLengthProperty);
        set => SetValue(RecycleHysteresisLengthProperty, value);
    }

    private bool HasRealizedRange => _realizedStartIndex >= 0 && _realizedEndIndex >= _realizedStartIndex;

    private bool ShouldAnchorScroll =>
        !(ItemsControl is ListBox listBox && ListBoxAssist.GetAutoScroll(listBox));

    internal void SyncScrollAnchoring()
    {
        if (!ShouldAnchorScroll)
        {
            _pendingRemovalOffsetDelta = 0;
            _suppressScrollAnchoringForCurrentPass = false;
            UpdateScrollAnchorCandidate(null);
        }
        else if (_registeredAnchorCandidate is null && !_suppressScrollAnchoringForCurrentPass)
        {
            UpdateScrollAnchorCandidate(GetScrollAnchorCandidate());
        }
    }

    internal int TryGetVisibleAnchorIndex()
    {
        if (!_hasViewport || !HasRealizedRange || _slots.Count == 0)
        {
            return -1;
        }

        var selectedIndex = TryFindVisibleSelectedIndex(_viewport.Top + 0.5, _viewport.Bottom - 0.5, _slots.Count);
        if (selectedIndex >= 0)
        {
            return selectedIndex;
        }

        EnsurePrefixOffsets(_slots.Count);
        var endIndex = Math.Min(_realizedEndIndex, _slots.Count - 1);
        for (var index = Math.Max(0, _realizedStartIndex); index <= endIndex; index++)
        {
            if (_slots[index].Container is not { IsVisible: true } container || container.Bounds.Height <= 0)
            {
                continue;
            }

            var slotTop = _prefixOffsets[index];
            var slotBottom = slotTop + GetItemHeight(index);
            if (slotBottom > _viewport.Top + 0.5 && slotTop < _viewport.Bottom - 0.5)
            {
                return index;
            }
        }

        return -1;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        using var _ = BeginDevToolsLogSuppression();
        if (_observedScrollViewer is null)
        {
            UpdateScrollViewerSubscription();
        }

        var items = Items;
        var itemCount = items.Count;
        EnsureSlots(itemCount);

        if (itemCount == 0)
        {
            _deferRecycleUntilArrange = false;
            _pendingRemovalOffsetDelta = 0;
            _suppressScrollAnchoringForCurrentPass = false;
            RecycleAll();
            return default;
        }

        _isInLayout = true;
        try
        {
            var previousTotalHeight = GetTotalHeight(itemCount);
            var removalCompensationApplied = false;

            if (!ShouldAnchorScroll)
            {
                _pendingRemovalOffsetDelta = 0;
                _suppressScrollAnchoringForCurrentPass = false;
                if (_registeredAnchorCandidate is not null)
                {
                    UpdateScrollAnchorCandidate(null);
                }
            }
            else if (_pendingRemovalOffsetDelta > 0)
            {
                var removalDelta = _pendingRemovalOffsetDelta;
                _pendingRemovalOffsetDelta = 0;
                if (_observedScrollViewer is { Viewport.Height: > 0 } scrollViewer)
                {
                    var maxOffsetY = Math.Max(0, previousTotalHeight - scrollViewer.Viewport.Height);
                    var targetOffsetY = Math.Clamp(scrollViewer.Offset.Y - removalDelta, 0, maxOffsetY);
                    if (!AreClose(targetOffsetY, scrollViewer.Offset.Y))
                    {
                        SetScrollViewerOffsetY(scrollViewer, targetOffsetY);
                        removalCompensationApplied = true;
                    }
                }
            }

            var viewport = GetMeasureViewport(availableSize);
            var (startIndex, endIndex) = GetRealizationRange(_extendedViewport, itemCount);

            if (ShouldAnchorScroll &&
                !_suppressScrollAnchoringForCurrentPass &&
                _registeredAnchorCandidate is { } registeredAnchor &&
                _containerToIndex.TryGetValue(registeredAnchor, out var registeredAnchorIndex) &&
                registeredAnchorIndex >= 0 &&
                registeredAnchorIndex < itemCount)
            {
                // ScrollContentPresenter records the registered candidate before arranging the
                // panel, then compares its new position afterwards. Keep it realized through
                // arrange so height changes still receive exact offset correction.
                startIndex = Math.Min(startIndex, registeredAnchorIndex);
                endIndex = Math.Max(endIndex, registeredAnchorIndex);
            }

            if (HasRealizedRange)
            {
                var realizedStart = Math.Max(0, _realizedStartIndex);
                var realizedEnd = Math.Min(itemCount - 1, _realizedEndIndex);
                if (realizedStart <= realizedEnd)
                {
                    if (_deferRecycleUntilArrange)
                    {
                        startIndex = Math.Min(startIndex, realizedStart);
                        endIndex = Math.Max(endIndex, realizedEnd);
                    }
                    else if (RecycleHysteresisLength > 0)
                    {
                        var keepViewport = GetKeepViewport(itemCount);
                        var (keepStart, keepEnd) = GetRealizationRange(keepViewport, itemCount);
                        var retainedStart = Math.Max(realizedStart, keepStart);
                        var retainedEnd = Math.Min(realizedEnd, keepEnd);
                        if (retainedStart <= retainedEnd)
                        {
                            startIndex = Math.Min(startIndex, retainedStart);
                            endIndex = Math.Max(endIndex, retainedEnd);
                        }
                    }
                }
            }

            var measureAnchorIndex = -1;
            var measureAnchorOffsetBefore = 0.0;
            if (removalCompensationApplied)
            {
                measureAnchorIndex = GetVisibleAnchorIndexForCompensation(viewport, itemCount);
                if (measureAnchorIndex >= 0)
                {
                    measureAnchorOffsetBefore = GetOffsetForIndex(measureAnchorIndex);
                }
            }

            RealizeRange(items, startIndex, endIndex, availableSize);

            if (_focusedElement is { } focused && _focusedIndex >= 0 && _focusedIndex < itemCount)
            {
                MeasureElement(focused, _focusedIndex, new Size(availableSize.Width, double.PositiveInfinity));
            }

            var totalHeight = GetTotalHeight(itemCount);
            if (!AreClose(totalHeight, previousTotalHeight))
            {
                _deferRecycleUntilArrange = true;
            }

            if (removalCompensationApplied &&
                measureAnchorIndex >= 0 &&
                measureAnchorIndex < itemCount &&
                _observedScrollViewer is { Viewport.Height: > 0 } viewer)
            {
                var realizeDelta = GetOffsetForIndex(measureAnchorIndex) - measureAnchorOffsetBefore;
                if (Math.Abs(realizeDelta) > 0.001)
                {
                    var maxOffsetY = Math.Max(0, totalHeight - viewer.Viewport.Height);
                    var targetOffsetY = Math.Clamp(viewer.Offset.Y + realizeDelta, 0, maxOffsetY);
                    if (!AreClose(targetOffsetY, viewer.Offset.Y))
                    {
                        SetScrollViewerOffsetY(viewer, targetOffsetY);
                        if (TryGetScrollViewerViewport(out var refreshedViewport))
                        {
                            _viewport = refreshedViewport;
                            _hasViewport = true;
                            RecalculateExtendedViewport();

                            var (nextStart, nextEnd) = GetRealizationRange(_extendedViewport, itemCount);
                            if (nextStart < startIndex || nextEnd > endIndex)
                            {
                                var expandedStart = Math.Min(startIndex, nextStart);
                                var expandedEnd = Math.Max(endIndex, nextEnd);
                                RealizeRange(items, expandedStart, expandedEnd, availableSize);
                                if (_focusedElement is { } refocused && _focusedIndex >= 0 && _focusedIndex < itemCount)
                                {
                                    MeasureElement(refocused, _focusedIndex, new Size(availableSize.Width, double.PositiveInfinity));
                                }

                                totalHeight = GetTotalHeight(itemCount);
                            }
                        }
                    }
                }
            }

            return new Size(GetDesiredWidth(availableSize), totalHeight);
        }
        finally
        {
            _isInLayout = false;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isInDevToolsRoot = TopLevel.GetTopLevel(this) is IDevToolsRoot;
        _scrollAnchorProvider = this.FindAncestorOfType<IScrollAnchorProvider>();
        UpdateScrollViewerSubscription();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        using (BeginDevToolsLogSuppression())
        {
            if (_observedScrollViewer is not null)
            {
                _observedScrollViewer.PropertyChanged -= OnScrollViewerPropertyChanged;
                _observedScrollViewer = null;
            }

            UpdateScrollAnchorCandidate(null);
            _scrollAnchorProvider = null;
            _deferRecycleUntilArrange = false;
            _pendingRemovalOffsetDelta = 0;
            _suppressScrollAnchoringForCurrentPass = false;
            RecycleFocusedElement(clearTabOnceActiveElement: true);
            base.OnDetachedFromVisualTree(e);
        }

        _isInDevToolsRoot = false;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        using var _ = BeginDevToolsLogSuppression();
        _isInLayout = true;
        try
        {
            if (HasRealizedRange)
            {
                var endIndex = Math.Min(_realizedEndIndex, _slots.Count - 1);
                for (var index = Math.Max(0, _realizedStartIndex); index <= endIndex; index++)
                {
                    if (_slots[index].Container is not { } element)
                    {
                        continue;
                    }

                    element.Arrange(new Rect(0, GetOffsetForIndex(index), finalSize.Width, GetItemHeight(index)));
                }
            }

            if (_focusedElement is { } focused && _focusedIndex >= 0 && _focusedIndex < _slots.Count)
            {
                focused.Arrange(new Rect(0, GetOffsetForIndex(_focusedIndex), finalSize.Width, GetItemHeight(_focusedIndex)));
            }

            UpdateScrollAnchorCandidate(ShouldAnchorScroll ? GetScrollAnchorCandidate() : null);

            return finalSize;
        }
        finally
        {
            _deferRecycleUntilArrange = false;
            _suppressScrollAnchoringForCurrentPass = false;
            _isInLayout = false;
        }
    }

    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        using var _ = BeginDevToolsLogSuppression();
        base.OnItemsChanged(items, e);

        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
            {
                var addCount = e.NewItems?.Count ?? 0;
                var startIndex = Math.Clamp(e.NewStartingIndex, 0, _slots.Count);

                if (startIndex == _slots.Count)
                {
                    if (addCount > 0)
                    {
                        EnsureSlotCountAtLeast(_slots.Count + addCount);
                    }
                }
                else
                {
                    InsertSlots(startIndex, addCount);
                    RebuildContainerIndex();
                    NotifyRealizedIndicesShifted(startIndex + addCount, +addCount);
                }

                if (_focusedElement is { } focused && addCount > 0 && _focusedIndex >= startIndex)
                {
                    var oldIndex = _focusedIndex;
                    _focusedIndex += addCount;
                    ItemContainerGenerator?.ItemContainerIndexChanged(focused, oldIndex, _focusedIndex);
                }

                break;
            }
            case NotifyCollectionChangedAction.Remove:
            {
                var removeCount = e.OldItems?.Count ?? 0;
                var startIndex = Math.Max(0, e.OldStartingIndex);
                var actualRemoveCount = startIndex < _slots.Count ? Math.Min(removeCount, _slots.Count - startIndex) : 0;
                if (actualRemoveCount > 0 &&
                    ShouldAnchorScroll &&
                    _hasViewport &&
                    _observedScrollViewer is { Offset.Y: > 0 })
                {
                    var anchorCutoffY = GetRemovalAnchorCutoffY(startIndex, actualRemoveCount);
                    if (anchorCutoffY > 0)
                    {
                        var removedHeight = ComputeRemovedHeightAbove(startIndex, actualRemoveCount, anchorCutoffY);
                        if (removedHeight > 0)
                        {
                            _pendingRemovalOffsetDelta += removedHeight;
                            _suppressScrollAnchoringForCurrentPass = true;
                            UpdateScrollAnchorCandidate(null);
                        }
                    }
                }

                if (_focusedElement is { } focused && removeCount > 0)
                {
                    if (_focusedIndex >= startIndex && _focusedIndex < startIndex + removeCount)
                    {
                        RecycleFocusedElement(clearTabOnceActiveElement: true);
                    }
                    else if (_focusedIndex >= startIndex + removeCount)
                    {
                        var oldIndex = _focusedIndex;
                        _focusedIndex -= removeCount;
                        ItemContainerGenerator?.ItemContainerIndexChanged(focused, oldIndex, _focusedIndex);
                    }
                }

                RecycleSlotRange(startIndex, removeCount, allowPreserveFocused: false);
                RemoveSlots(startIndex, removeCount);
                RebuildContainerIndex();
                NotifyRealizedIndicesShifted(startIndex, -removeCount);
                break;
            }
            case NotifyCollectionChangedAction.Replace:
            {
                var replaceCount = e.NewItems?.Count ?? e.OldItems?.Count ?? 0;
                var startIndex = Math.Max(0, e.NewStartingIndex);
                if (_focusedElement is not null && replaceCount > 0 && _focusedIndex >= startIndex && _focusedIndex < startIndex + replaceCount)
                {
                    RecycleFocusedElement(clearTabOnceActiveElement: true);
                }

                ResetSlotRange(startIndex, e.NewItems?.Count ?? 0);
                RebuildContainerIndex();
                break;
            }
            default:
                _pendingRemovalOffsetDelta = 0;
                _suppressScrollAnchoringForCurrentPass = false;
                RecycleAll();
                _slots.Clear();
                _prefixOffsets.Clear();
                _prefixOffsets.Add(0);
                _prefixDirtyIndex = 0;
                EnsureSlots(items.Count);
                RebuildContainerIndex();
                break;
        }

        InvalidateMeasure();
    }

    protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        var count = Items.Count;
        if (count == 0)
        {
            return null;
        }

        var index = from is Control control ? IndexFromContainer(control) : -1;
        var pageStep = Math.Max(1, (int)Math.Floor(_viewport.Height / Math.Max(1, _estimatedItemHeight)));
        int target;
        switch (direction)
        {
            case NavigationDirection.First:
                target = 0;
                break;
            case NavigationDirection.Last:
                target = count - 1;
                break;
            case NavigationDirection.Next:
            case NavigationDirection.Down:
                target = index + 1;
                break;
            case NavigationDirection.Previous:
            case NavigationDirection.Up:
                target = index - 1;
                break;
            case NavigationDirection.PageDown:
                target = index < 0 ? 0 : Math.Min(count - 1, index + pageStep);
                break;
            case NavigationDirection.PageUp:
                target = index < 0 ? count - 1 : Math.Max(0, index - pageStep);
                break;
            default:
                return null;
        }

        if (wrap)
        {
            if (target < 0)
            {
                target = count - 1;
            }
            else if (target >= count)
            {
                target = 0;
            }
        }

        return target >= 0 && target < count ? ScrollIntoView(target) : null;
    }

    public override IEnumerable<Control> GetRealizedContainers()
    {
        if (HasRealizedRange)
        {
            var endIndex = Math.Min(_realizedEndIndex, _slots.Count - 1);
            for (var index = Math.Max(0, _realizedStartIndex); index <= endIndex; index++)
            {
                if (_slots[index].Container is { } container)
                {
                    yield return container;
                }
            }
        }

        if (_focusedElement is { } focused)
        {
            yield return focused;
        }
    }

    public override Control? ContainerFromIndex(int index)
    {
        if (index < 0 || index >= _slots.Count)
        {
            return null;
        }

        if (_scrollToIndex == index)
        {
            return _scrollToElement;
        }

        if (_focusedIndex == index)
        {
            return _focusedElement;
        }

        return _slots[index].Container;
    }

    public override int IndexFromContainer(Control container)
    {
        if (ReferenceEquals(container, _scrollToElement))
        {
            return _scrollToIndex;
        }

        if (ReferenceEquals(container, _focusedElement))
        {
            return _focusedIndex;
        }

        return _containerToIndex.GetValueOrDefault(container, -1);
    }

    public override Control? ScrollIntoView(int index)
    {
        using var _ = BeginDevToolsLogSuppression();
        var items = Items;
        if (_isInLayout || index < 0 || index >= items.Count || !IsEffectivelyVisible)
        {
            return null;
        }

        EnsureSlots(items.Count);

        if (ContainerFromIndex(index) is { } realized)
        {
            realized.BringIntoView();
            return realized;
        }

        if (TopLevel.GetTopLevel(this) is not { } root)
        {
            return null;
        }

        var element = GetOrCreateElement(items, index);
        _scrollToIndex = index;
        _scrollToElement = element;
        try
        {
            var measureWidth = Bounds.Width > 0 ? Bounds.Width
                : _observedScrollViewer?.Viewport.Width is > 0 and var viewportWidth ? viewportWidth
                : double.PositiveInfinity;
            MeasureElement(element, index, new Size(measureWidth, double.PositiveInfinity));
            var arrangeWidth = double.IsFinite(measureWidth) ? measureWidth : element.DesiredSize.Width;
            var itemRect = new Rect(0, GetOffsetForIndex(index), arrangeWidth, GetItemHeight(index));
            element.Arrange(itemRect);

            if (!_viewport.Contains(itemRect))
            {
                root.UpdateLayout();
            }

            element.BringIntoView();
            root.UpdateLayout();
            element.BringIntoView();
        }
        finally
        {
            _scrollToIndex = -1;
            _scrollToElement = null;

            if (index < _slots.Count &&
                ReferenceEquals(_slots[index].Container, element) &&
                (!HasRealizedRange || index < _realizedStartIndex || index > _realizedEndIndex))
            {
                RecycleSlot(index, allowPreserveFocused: false);
            }
        }

        return ContainerFromIndex(index);
    }

    private void UpdateScrollAnchorCandidate(Control? candidate)
    {
        if (ReferenceEquals(candidate, _registeredAnchorCandidate))
        {
            return;
        }

        if (_registeredAnchorCandidate is { } previousCandidate)
        {
            _scrollAnchorProvider?.UnregisterAnchorCandidate(previousCandidate);
        }

        _registeredAnchorCandidate = null;
        if (candidate is null || _scrollAnchorProvider is null)
        {
            return;
        }

        try
        {
            // Supply only the container that actually covers the viewport top so a tall
            // expanding item never anchors its own following sibling.
            _scrollAnchorProvider.RegisterAnchorCandidate(candidate);
            _registeredAnchorCandidate = candidate;
        }
        catch (InvalidOperationException)
        {
            // The container may have been reparented during virtualization; avoid logging inside DevTools.
        }
    }

    private Control? GetScrollAnchorCandidate()
    {
        if (!_hasViewport || !HasRealizedRange || _slots.Count == 0)
        {
            return null;
        }

        var index = FindIndexAtOffset(_viewport.Top, _slots.Count).Index;
        var offset = GetOffsetForIndex(index);
        if (_viewport.Top >= offset + GetItemHeight(index) && index < _slots.Count - 1)
        {
            index++;
        }

        var candidate = _slots[index].Container;
        return candidate is { IsVisible: true } ? candidate : null;
    }

    private double GetRemovalAnchorCutoffY(int removeStart, int removeCount)
    {
        var effectiveTop = Math.Max(0, _viewport.Top - _pendingRemovalOffsetDelta);
        var effectiveBottom = effectiveTop + _viewport.Height;
        var selectedIndex = TryFindVisibleSelectedIndex(effectiveTop, effectiveBottom, _slots.Count, removeStart, removeStart + removeCount);
        return selectedIndex >= 0 ? _prefixOffsets[selectedIndex] : effectiveTop;
    }

    private double ComputeRemovedHeightAbove(int startIndex, int count, double anchorCutoffY)
    {
        EnsurePrefixOffsets(_slots.Count);
        var endIndex = startIndex + count;
        if (_prefixOffsets[endIndex] <= anchorCutoffY + 0.001)
        {
            return _prefixOffsets[endIndex] - _prefixOffsets[startIndex];
        }

        if (_prefixOffsets[startIndex] >= anchorCutoffY - 0.001)
        {
            return 0;
        }

        var removedHeight = 0.0;
        for (var i = startIndex; i < endIndex; i++)
        {
            if (_prefixOffsets[i] >= anchorCutoffY)
            {
                break;
            }

            removedHeight += GetItemHeight(i);
        }

        return removedHeight;
    }

    private int GetVisibleAnchorIndexForCompensation(Rect viewport, int itemCount)
    {
        var selectedIndex = TryFindVisibleSelectedIndex(viewport.Top, viewport.Bottom, itemCount);
        return selectedIndex >= 0 ? selectedIndex : FindIndexAtOffset(viewport.Top, itemCount).Index;
    }

    private int TryFindVisibleSelectedIndex(double top, double bottom, int itemCount, int excludeStart = -1, int excludeEnd = -1)
    {
        if (ItemsControl is not SelectingItemsControl { SelectedItem: { } selectedItem } || !HasRealizedRange)
        {
            return -1;
        }

        EnsurePrefixOffsets(itemCount);
        var endIndex = Math.Min(_realizedEndIndex, itemCount - 1);
        for (var index = Math.Max(0, _realizedStartIndex); index <= endIndex; index++)
        {
            if (index >= excludeStart && index < excludeEnd)
            {
                continue;
            }

            if (_slots[index].Container is not { } container || !ReferenceEquals(container.DataContext, selectedItem))
            {
                continue;
            }

            var slotTop = _prefixOffsets[index];
            var slotBottom = slotTop + GetItemHeight(index);
            if (slotBottom > top && slotTop < bottom)
            {
                return index;
            }
        }

        return -1;
    }

    private void SetScrollViewerOffsetY(ScrollViewer scrollViewer, double targetOffsetY)
    {
        _isAdjustingScrollOffset = true;
        try
        {
            scrollViewer.Offset = scrollViewer.Offset.WithY(targetOffsetY);
        }
        finally
        {
            _isAdjustingScrollOffset = false;
        }
    }

    private Rect GetMeasureViewport(Size availableSize)
    {
        if (TryGetScrollViewerViewport(out var scrollViewport))
        {
            _viewport = scrollViewport;
            _hasViewport = true;
            RecalculateExtendedViewport();
            return _viewport;
        }

        if (_hasViewport && _viewport.Height > 0)
        {
            return _viewport;
        }

        var fallbackHeight = double.IsFinite(availableSize.Height) && availableSize.Height > 0 ? availableSize.Height : 800;
        var fallbackWidth = double.IsFinite(availableSize.Width) && availableSize.Width > 0 ? availableSize.Width : Bounds.Width;
        _viewport = new Rect(0, 0, fallbackWidth, fallbackHeight);
        _hasViewport = true;
        RecalculateExtendedViewport();
        return _viewport;
    }

    private bool TryGetScrollViewerViewport(out Rect viewport)
    {
        viewport = default;
        if (_observedScrollViewer is null)
        {
            UpdateScrollViewerSubscription();
        }

        if (_observedScrollViewer is not { } scrollViewer ||
            scrollViewer.Viewport.Height <= 0 ||
            !double.IsFinite(scrollViewer.Viewport.Height))
        {
            return false;
        }

        var panelTop = scrollViewer.Content is Visual content && this.TranslatePoint(default, content) is { } pos ?
            Math.Max(0, pos.Y) :
            0;
        var top = Math.Max(0, scrollViewer.Offset.Y - panelTop);
        viewport = new Rect(0, top, Math.Max(Bounds.Width, scrollViewer.Viewport.Width), scrollViewer.Viewport.Height);
        return true;
    }

    private (int StartIndex, int EndIndex) GetRealizationRange(Rect viewport, int itemCount)
    {
        var start = Math.Max(0, viewport.Top);
        var end = Math.Max(start, viewport.Bottom);
        var (startIndex, y) = FindIndexAtOffset(start, itemCount);
        var index = startIndex;

        do
        {
            y += GetItemHeight(index);
            index++;
        }
        while (index < itemCount && y < end);

        var endIndex = Math.Min(itemCount - 1, Math.Max(startIndex, index - 1));
        return (startIndex, endIndex);
    }

    private void RealizeRange(IReadOnlyList<object?> items, int startIndex, int endIndex, Size availableSize)
    {
        if (_focusedElement is { } focused &&
            (ItemsControl is null || !Equals(KeyboardNavigation.GetTabOnceActiveElement(ItemsControl), focused)))
        {
            RecycleFocusedElement(clearTabOnceActiveElement: false);
        }

        if (startIndex > endIndex)
        {
            RecycleRealizedRange();
            return;
        }

        if (HasRealizedRange)
        {
            var oldStart = _realizedStartIndex;
            var oldEnd = _realizedEndIndex;

            if (oldStart < startIndex)
            {
                var recycleEnd = Math.Min(oldEnd, startIndex - 1);
                RecycleSlotRange(oldStart, recycleEnd - oldStart + 1, allowPreserveFocused: true);
            }

            if (oldEnd > endIndex)
            {
                var recycleStart = Math.Max(oldStart, endIndex + 1);
                RecycleSlotRange(recycleStart, oldEnd - recycleStart + 1, allowPreserveFocused: true);
            }
        }

        var measureSize = new Size(availableSize.Width, double.PositiveInfinity);
        for (var index = startIndex; index <= endIndex; index++)
        {
            var element = _slots[index].Container ?? GetOrCreateElement(items, index);
            MeasureElement(element, index, measureSize);
        }

        _realizedStartIndex = startIndex;
        _realizedEndIndex = endIndex;
    }

    private Control GetOrCreateElement(IReadOnlyList<object?> items, int index)
    {
        var slot = _slots[index];
        if (slot.Container is not null)
        {
            return slot.Container;
        }

        if (_focusedIndex == index && _focusedElement is { } focused)
        {
            focused.LostFocus -= OnFocusedElementLostFocus;
            _focusedElement = null;
            _focusedIndex = -1;
            slot.Container = focused;
            slot.RecycleKey = focused.GetValue(RecycleKeyProperty);
            _slots[index] = slot;
            _containerToIndex[focused] = index;
            return focused;
        }

        if (ItemContainerGenerator is not { } generator)
        {
            throw new InvalidOperationException("ItemContainerGenerator is unavailable.");
        }

        var item = items[index];
        Control element;

        if (generator.NeedsContainer(item, index, out var recycleKey))
        {
            element = GetRecycledElement(generator, item, index, recycleKey) ??
                CreateElement(generator, item, index, recycleKey);
        }
        else if (item is Control ownContainer)
        {
            element = GetItemAsOwnContainer(generator, ownContainer, item, index);
            recycleKey = ItemIsItsOwnContainer;
        }
        else
        {
            throw new InvalidOperationException("Item does not require a container and is not a Control.");
        }

        slot.Container = element;
        slot.RecycleKey = recycleKey;
        _slots[index] = slot;
        _containerToIndex[element] = index;
        return element;
    }

    private Control? GetRecycledElement(ItemContainerGenerator generator, object? item, int index, object? recycleKey)
    {
        if (recycleKey is null ||
            !_recyclePool.TryGetValue(recycleKey, out var pool) ||
            pool.Count == 0)
        {
            return null;
        }

        var recycled = pool.Pop();
        generator.PrepareItemContainer(recycled, item, index);
        AddInternalChild(recycled);
        generator.ItemContainerPrepared(recycled, item, index);
        return recycled;
    }

    private Control CreateElement(ItemContainerGenerator generator, object? item, int index, object? recycleKey)
    {
        var container = generator.CreateContainer(item, index, recycleKey);
        container.SetValue(RecycleKeyProperty, recycleKey);
        generator.PrepareItemContainer(container, item, index);
        AddInternalChild(container);
        generator.ItemContainerPrepared(container, item, index);
        return container;
    }

    private Control GetItemAsOwnContainer(ItemContainerGenerator generator, Control control, object? item, int index)
    {
        generator.PrepareItemContainer(control, control, index);
        if (!Equals(control.GetValue(RecycleKeyProperty), ItemIsItsOwnContainer))
        {
            control.SetValue(RecycleKeyProperty, ItemIsItsOwnContainer);
        }

        AddInternalChild(control);
        generator.ItemContainerPrepared(control, item, index);
        return control;
    }

    private void MeasureElement(Control element, int index, Size availableSize)
    {
        element.Measure(availableSize);
        var after = Math.Max(1, element.DesiredSize.Height);
        SetHeight(index, after);
    }

    private void RecycleSlot(int index, bool allowPreserveFocused = false)
    {
        if (index < 0 || index >= _slots.Count)
        {
            return;
        }

        var slot = _slots[index];
        var element = slot.Container;
        if (element is null)
        {
            return;
        }

        if (ReferenceEquals(element, _registeredAnchorCandidate))
        {
            UpdateScrollAnchorCandidate(null);
        }

        _containerToIndex.Remove(element);
        var recycleKey = slot.RecycleKey ?? element.GetValue(RecycleKeyProperty);
        slot.Container = null;
        slot.RecycleKey = null;
        _slots[index] = slot;

        if (ItemsControl is not null && Equals(KeyboardNavigation.GetTabOnceActiveElement(ItemsControl), element))
        {
            if (allowPreserveFocused)
            {
                if (_focusedElement is not null && !ReferenceEquals(_focusedElement, element))
                {
                    RecycleFocusedElement(clearTabOnceActiveElement: false);
                }

                _focusedElement = element;
                _focusedIndex = index;
                element.LostFocus += OnFocusedElementLostFocus;
                return;
            }

            KeyboardNavigation.SetTabOnceActiveElement(ItemsControl, null);
        }

        RecycleElementImmediate(element, recycleKey);
    }

    private void RecycleFocusedElement(bool clearTabOnceActiveElement)
    {
        if (_focusedElement is not { } focused)
        {
            _focusedIndex = -1;
            return;
        }

        focused.LostFocus -= OnFocusedElementLostFocus;
        _focusedElement = null;
        _focusedIndex = -1;

        if (clearTabOnceActiveElement &&
            ItemsControl is not null &&
            Equals(KeyboardNavigation.GetTabOnceActiveElement(ItemsControl), focused))
        {
            KeyboardNavigation.SetTabOnceActiveElement(ItemsControl, null);
        }

        RecycleElementImmediate(focused, focused.GetValue(RecycleKeyProperty));
    }

    private void OnFocusedElementLostFocus(object? sender, RoutedEventArgs e)
    {
        if (_focusedElement is { IsKeyboardFocusWithin: false })
        {
            RecycleFocusedElement(clearTabOnceActiveElement: false);
            InvalidateMeasure();
        }
    }

    private void RecycleElementImmediate(Control element, object? recycleKey)
    {
        if (Equals(recycleKey, ItemIsItsOwnContainer))
        {
            if (_isInDevToolsRoot)
            {
                AvaloniaInternals.MarkDevToolsSubtree(element);
            }

            RemoveInternalChild(element);
            return;
        }

        ClearAndPoolContainer(element, recycleKey, isAttachedChild: true);
    }

    private void ClearAndPoolContainer(Control element, object? recycleKey, bool isAttachedChild)
    {
        ItemContainerGenerator?.ClearItemContainer(element);
        if (isAttachedChild)
        {
            if (_isInDevToolsRoot)
            {
                AvaloniaInternals.MarkDevToolsSubtree(element);
            }

            RemoveInternalChild(element);
        }

        if (recycleKey is null)
        {
            return;
        }

        if (!_recyclePool.TryGetValue(recycleKey, out var pool))
        {
            pool = new Stack<Control>();
            _recyclePool.Add(recycleKey, pool);
        }

        pool.Push(element);
    }

    private void NotifyRealizedIndicesShifted(int firstAffectedNewIndex, int indexDelta)
    {
        if (ItemContainerGenerator is not { } generator || !HasRealizedRange || indexDelta == 0)
        {
            return;
        }

        var start = Math.Max(_realizedStartIndex, firstAffectedNewIndex);
        var end = Math.Min(_realizedEndIndex, _slots.Count - 1);
        for (var newIndex = start; newIndex <= end; newIndex++)
        {
            if (_slots[newIndex].Container is { } container)
            {
                generator.ItemContainerIndexChanged(container, newIndex - indexDelta, newIndex);
            }
        }
    }

    private void RecycleSlotRange(int startIndex, int count, bool allowPreserveFocused = false)
    {
        if (count <= 0)
        {
            return;
        }

        for (var index = startIndex; index < startIndex + count && index < _slots.Count; index++)
        {
            RecycleSlot(index, allowPreserveFocused);
        }
    }

    private void RecycleRealizedRange()
    {
        if (!HasRealizedRange)
        {
            return;
        }

        RecycleSlotRange(_realizedStartIndex, _realizedEndIndex - _realizedStartIndex + 1, allowPreserveFocused: true);
        ResetRealizedRange();
    }

    private void RecycleAll()
    {
        RecycleFocusedElement(clearTabOnceActiveElement: true);
        for (var index = 0; index < _slots.Count; index++)
        {
            RecycleSlot(index, allowPreserveFocused: false);
        }

        _deferRecycleUntilArrange = false;
        _containerToIndex.Clear();
        ResetRealizedRange();
    }

    private void EnsureSlots(int count)
    {
        EnsureSlotCountAtLeast(count);

        if (_slots.Count > count)
        {
            if (_focusedIndex >= count)
            {
                RecycleFocusedElement(clearTabOnceActiveElement: true);
            }

            var removeCount = _slots.Count - count;
            RecycleSlotRange(count, removeCount, allowPreserveFocused: false);
            _slots.RemoveRange(count, removeCount);
            MarkPrefixDirty(count);
            ClampRealizedRange();
        }
    }

    private void InsertSlots(int index, int count)
    {
        if (count <= 0)
        {
            return;
        }

        EnsureSlotCountAtLeast(index);
        var insertAt = Math.Min(index, _slots.Count);
        _slots.InsertRange(insertAt, Enumerable.Repeat(new Slot(), count));
        if (HasRealizedRange)
        {
            if (_realizedStartIndex >= insertAt)
            {
                _realizedStartIndex += count;
            }

            if (_realizedEndIndex >= insertAt)
            {
                _realizedEndIndex += count;
            }
        }

        MarkPrefixDirty(index);
    }

    private void RemoveSlots(int index, int count)
    {
        if (count <= 0 || index < 0 || index >= _slots.Count)
        {
            return;
        }

        var removeCount = Math.Min(count, _slots.Count - index);
        var removeEnd = index + removeCount;
        _slots.RemoveRange(index, removeCount);
        if (HasRealizedRange)
        {
            var newStart = _realizedStartIndex >= removeEnd ? _realizedStartIndex - removeCount
                : _realizedStartIndex >= index ? index
                : _realizedStartIndex;
            var newEnd = _realizedEndIndex >= removeEnd ? _realizedEndIndex - removeCount
                : _realizedEndIndex >= index ? index - 1
                : _realizedEndIndex;
            TightenRealizedRange(newStart, newEnd);
        }

        MarkPrefixDirty(index);
    }

    private void ResetSlotRange(int index, int count)
    {
        if (count <= 0)
        {
            return;
        }

        EnsureSlotCountAtLeast(index + count);
        for (var i = index; i < index + count && i < _slots.Count; i++)
        {
            RecycleSlot(i, allowPreserveFocused: false);
            var slot = _slots[i];
            slot.MeasuredHeight = double.NaN;
            _slots[i] = slot;
        }

        if (HasRealizedRange)
        {
            TightenRealizedRange(_realizedStartIndex, _realizedEndIndex);
        }

        MarkPrefixDirty(index);
    }

    private void RebuildContainerIndex()
    {
        _containerToIndex.Clear();
        if (!HasRealizedRange)
        {
            return;
        }

        var endIndex = Math.Min(_realizedEndIndex, _slots.Count - 1);
        for (var index = Math.Max(0, _realizedStartIndex); index <= endIndex; index++)
        {
            if (_slots[index].Container is { } container)
            {
                _containerToIndex[container] = index;
            }
        }
    }

    private void TightenRealizedRange(int start, int end)
    {
        if (_slots.Count == 0 || end < 0)
        {
            ResetRealizedRange();
            return;
        }

        start = Math.Max(0, start);
        end = Math.Min(end, _slots.Count - 1);
        while (start <= end && _slots[start].Container is null)
        {
            start++;
        }

        while (end >= start && _slots[end].Container is null)
        {
            end--;
        }

        if (start > end)
        {
            ResetRealizedRange();
            return;
        }

        _realizedStartIndex = start;
        _realizedEndIndex = end;
    }

    private void ResetRealizedRange()
    {
        _realizedStartIndex = -1;
        _realizedEndIndex = -1;
    }

    private void ClampRealizedRange()
    {
        if (!HasRealizedRange)
        {
            return;
        }

        if (_realizedStartIndex >= _slots.Count)
        {
            ResetRealizedRange();
            return;
        }

        _realizedEndIndex = Math.Min(_realizedEndIndex, _slots.Count - 1);
        if (_realizedEndIndex < _realizedStartIndex)
        {
            ResetRealizedRange();
        }
    }

    private double GetItemHeight(int index)
    {
        return index >= 0 && index < _slots.Count && _slots[index].HasMeasuredHeight ?
            _slots[index].MeasuredHeight :
            _estimatedItemHeight;
    }

    private void SetHeight(int index, double height)
    {
        EnsureSlotCountAtLeast(index + 1);
        var slot = _slots[index];
        if (slot.HasMeasuredHeight && AreClose(height, slot.MeasuredHeight))
        {
            return;
        }

        slot.MeasuredHeight = height;
        _slots[index] = slot;
        MarkPrefixDirty(index);
    }

    private void EnsureSlotCountAtLeast(int count)
    {
        if (_slots.Count >= count)
        {
            return;
        }

        var firstAdded = _slots.Count;
        _slots.EnsureCapacity(count);
        while (_slots.Count < count)
        {
            _slots.Add(new Slot());
        }

        MarkPrefixDirty(firstAdded);
    }

    private double GetOffsetForIndex(int index)
    {
        var count = Items.Count;
        EnsurePrefixOffsets(count);
        return _prefixOffsets[Math.Clamp(index, 0, count)];
    }

    private double GetTotalHeight(int itemCount)
    {
        EnsurePrefixOffsets(itemCount);
        return itemCount > 0 ? _prefixOffsets[itemCount] : 0;
    }

    private (int Index, double Offset) FindIndexAtOffset(double offset, int itemCount)
    {
        EnsurePrefixOffsets(itemCount);

        if (itemCount == 0 || offset <= 0)
        {
            return (0, 0);
        }

        if (offset >= GetTotalHeight(itemCount))
        {
            var lastIndex = Math.Max(0, itemCount - 1);
            return (lastIndex, _prefixOffsets[lastIndex]);
        }

        var low = 0;
        var high = itemCount - 1;
        while (low < high)
        {
            var mid = low + ((high - low) >> 1);
            if (_prefixOffsets[mid + 1] <= offset)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        return (low, _prefixOffsets[low]);
    }

    private void EnsurePrefixOffsets(int itemCount)
    {
        if (_prefixOffsets.Count <= itemCount)
        {
            _prefixOffsets.EnsureCapacity(itemCount + 1);
            while (_prefixOffsets.Count <= itemCount)
            {
                _prefixOffsets.Add(0);
            }
        }

        if (_prefixOffsets.Count > itemCount + 1)
        {
            _prefixOffsets.RemoveRange(itemCount + 1, _prefixOffsets.Count - itemCount - 1);
        }

        var start = Math.Clamp(_prefixDirtyIndex, 0, itemCount);
        if (start == 0)
        {
            _prefixOffsets[0] = 0;
        }

        for (var i = start; i < itemCount; i++)
        {
            _prefixOffsets[i + 1] = _prefixOffsets[i] + GetItemHeight(i);
        }

        _prefixDirtyIndex = itemCount;
    }

    private void MarkPrefixDirty(int index)
    {
        _prefixDirtyIndex = Math.Min(_prefixDirtyIndex, Math.Max(0, index));
    }

    private double GetDesiredWidth(Size availableSize)
    {
        if (double.IsFinite(availableSize.Width))
        {
            return availableSize.Width;
        }

        var maxWidth = 0.0;
        if (HasRealizedRange)
        {
            var endIndex = Math.Min(_realizedEndIndex, _slots.Count - 1);
            for (var index = Math.Max(0, _realizedStartIndex); index <= endIndex; index++)
            {
                if (_slots[index].Container is { DesiredSize.Width: var width } && width > maxWidth)
                {
                    maxWidth = width;
                }
            }
        }

        if (_focusedElement is { DesiredSize.Width: var focusedWidth } && focusedWidth > maxWidth)
        {
            maxWidth = focusedWidth;
        }

        return maxWidth;
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        if (TryGetScrollViewerViewport(out _))
        {
            return;
        }

        _viewport = e.EffectiveViewport.Intersect(new Rect(Bounds.Size));
        _hasViewport = true;
        RecalculateExtendedViewport();
        InvalidateMeasure();
    }

    private void UpdateScrollViewerSubscription()
    {
        var scrollViewer = this.FindAncestorOfType<ScrollViewer>();
        if (ReferenceEquals(scrollViewer, _observedScrollViewer))
        {
            return;
        }

        if (_observedScrollViewer is not null)
        {
            _observedScrollViewer.PropertyChanged -= OnScrollViewerPropertyChanged;
        }

        _observedScrollViewer = scrollViewer;
        if (_observedScrollViewer is not null)
        {
            _observedScrollViewer.PropertyChanged += OnScrollViewerPropertyChanged;
        }
    }

    private void OnScrollViewerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_isAdjustingScrollOffset)
        {
            return;
        }

        if (e.Property == ScrollViewer.OffsetProperty)
        {
            var oldOffset = e.GetOldValue<Vector>();
            var newOffset = e.GetNewValue<Vector>();
            if (AreClose(oldOffset.Y, newOffset.Y))
            {
                return;
            }
        }
        else if (e.Property == ScrollViewer.ViewportProperty)
        {
            var oldViewport = e.GetOldValue<Size>();
            var newViewport = e.GetNewValue<Size>();
            if (AreClose(oldViewport.Height, newViewport.Height) && AreClose(oldViewport.Width, newViewport.Width))
            {
                return;
            }
        }
        else
        {
            return;
        }

        if (TryGetScrollViewerViewport(out var viewport))
        {
            _viewport = viewport;
            _hasViewport = true;
            RecalculateExtendedViewport();
            if (!_suppressScrollAnchoringForCurrentPass)
            {
                UpdateScrollAnchorCandidate(ShouldAnchorScroll ? GetScrollAnchorCandidate() : null);
            }
        }

        InvalidateMeasure();
    }

    private AvaloniaInternals.DevToolsLogSuppressionScope BeginDevToolsLogSuppression() =>
        _isInDevToolsRoot ? AvaloniaInternals.SuppressDevToolsLogs() : default;

    private void RecalculateExtendedViewport()
    {
        if (!_hasViewport)
        {
            return;
        }

        var totalHeight = Math.Max(GetTotalHeight(Items.Count), _viewport.Bottom);
        var buffer = _viewport.Height * CacheLength;
        var top = Math.Max(0, _viewport.Top - buffer);
        var bottom = Math.Min(totalHeight, _viewport.Bottom + buffer);
        _extendedViewport = new Rect(_viewport.X, top, _viewport.Width, Math.Max(0, bottom - top));
    }

    private Rect GetKeepViewport(int itemCount)
    {
        var hysteresis = Math.Max(_viewport.Height * RecycleHysteresisLength, MinRecycleHysteresisPixels);
        var totalHeight = Math.Max(GetTotalHeight(itemCount), _viewport.Bottom);
        var top = Math.Max(0, _extendedViewport.Top - hysteresis);
        var bottom = Math.Min(totalHeight, _extendedViewport.Bottom + hysteresis);
        return new Rect(_extendedViewport.X, top, _extendedViewport.Width, Math.Max(0, bottom - top));
    }

    private static bool AreClose(double left, double right) => Math.Abs(left - right) <= 0.001;

    private struct Slot()
    {
        public double MeasuredHeight { get; set; } = double.NaN;

        public Control? Container { get; set; }

        public object? RecycleKey { get; set; }

        public readonly bool HasMeasuredHeight => !double.IsNaN(MeasuredHeight);
    }
}
