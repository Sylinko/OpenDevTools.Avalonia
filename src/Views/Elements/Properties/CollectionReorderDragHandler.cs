using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Inspection.Properties;

namespace OpenDevTools.Avalonia.Views.Elements.Properties;

internal sealed class CollectionReorderDragHandler
{
    private const double DragStartThreshold = 4.0;
    private const double AutoScrollEdgeZone = 24.0;
    private const double MinAutoScrollStep = 4.0;
    private const double MaxAutoScrollStep = 14.0;

    private readonly ListBox _list;
    private readonly Panel _coordinateRoot;
    private readonly Func<PropertyPaneViewModel?> _getViewModel;
    private readonly Func<ScrollViewer?> _getScrollViewer;
    private readonly Control _insertionIndicator;
    private readonly Border _dragPreview;
    private readonly TextBlock _previewIndexText;
    private readonly TextBlock _previewValueText;
    private readonly DispatcherTimer _autoScrollTimer;

    private PropertyEntry? _pendingEntry;
    private IPointer? _capturedPointer;
    private TopLevel? _hookedTopLevel;
    private Point _pressOrigin;
    private Point _lastPointerPos;
    private int _sourceIndex = -1;
    private int _targetInsertionIndex = -1;
    private bool _isDragging;

    public CollectionReorderDragHandler(
        ListBox list,
        Panel coordinateRoot,
        Func<PropertyPaneViewModel?> getViewModel,
        Func<ScrollViewer?> getScrollViewer,
        Control insertionIndicator,
        Border dragPreview,
        TextBlock previewIndexText,
        TextBlock previewValueText)
    {
        _list = list;
        _coordinateRoot = coordinateRoot;
        _getViewModel = getViewModel;
        _getScrollViewer = getScrollViewer;
        _insertionIndicator = insertionIndicator;
        _dragPreview = dragPreview;
        _previewIndexText = previewIndexText;
        _previewValueText = previewValueText;

        _autoScrollTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _autoScrollTimer.Tick += OnAutoScrollTick;

        _coordinateRoot.PointerMoved += OnRootPointerMoved;
        _coordinateRoot.PointerReleased += OnRootPointerReleased;
        _coordinateRoot.PointerCaptureLost += OnRootPointerCaptureLost;
    }

    public bool IsDragging => _isDragging;

    internal static int ComputeTargetIndex(int fromIndex, int insertionIndex)
    {
        return insertionIndex > fromIndex ? insertionIndex - 1 : insertionIndex;
    }

    public void BeginPotentialDrag(PropertyEntry entry, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_coordinateRoot).Properties.IsLeftButtonPressed ||
            entry is not { IsReorderable: true, IsReorderBlockedByView: false, CollectionIndex: { } fromIndex } ||
            _getViewModel() is not { CanReorderCollection: true })
        {
            return;
        }

        CancelDrag();

        _pendingEntry = entry;
        _sourceIndex = fromIndex;
        _pressOrigin = e.GetPosition(_coordinateRoot);
        _lastPointerPos = _pressOrigin;
        _targetInsertionIndex = -1;
        _isDragging = false;
        _capturedPointer = e.Pointer;

        // Capture on coordinateRoot rather than the row grip so container recycling during auto-scroll never drops capture.
        e.Pointer.Capture(_coordinateRoot);
        e.Handled = true;
    }

    public void OnViewportScrolled()
    {
        if (_isDragging)
        {
            UpdateDragVisuals(_lastPointerPos);
        }
    }

    public void CancelDrag()
    {
        var pointer = _capturedPointer;
        ResetDragState();
        if (pointer is not null && ReferenceEquals(pointer.Captured, _coordinateRoot))
        {
            pointer.Capture(null);
        }
    }

    private void OnRootPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pendingEntry is null || !ReferenceEquals(e.Pointer, _capturedPointer))
        {
            return;
        }

        var pos = e.GetPosition(_coordinateRoot);
        _lastPointerPos = pos;

        if (!_isDragging)
        {
            if (Math.Abs(pos.Y - _pressOrigin.Y) < DragStartThreshold)
            {
                return;
            }

            _isDragging = true;
            _pendingEntry.IsDragSource = true;
            _previewIndexText.Text = _pendingEntry.Name;
            _previewValueText.Text = _pendingEntry.SummaryText;
            _dragPreview.IsVisible = true;
            AttachEscapeHandler();
        }

        UpdateDragVisuals(_lastPointerPos);
        UpdateAutoScrollState(_lastPointerPos.Y);
        e.Handled = true;
    }

    private void OnRootPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_pendingEntry is null || !ReferenceEquals(e.Pointer, _capturedPointer))
        {
            return;
        }

        if (e.Pointer.Type == PointerType.Mouse && e.InitialPressMouseButton != MouseButton.Left)
        {
            return;
        }

        var entry = _pendingEntry;
        var wasDragging = _isDragging;
        var fromIndex = _sourceIndex;
        var insertionIndex = _targetInsertionIndex;
        var pointer = e.Pointer;

        ResetDragState();
        pointer.Capture(null);

        if (_getViewModel() is { } viewModel)
        {
            if (!wasDragging)
            {
                viewModel.SelectedEntry = entry;
            }
            else if (insertionIndex >= 0 &&
                     entry.CollectionIndex == fromIndex &&
                     viewModel.VisibleEntries.Contains(entry))
            {
                var targetIndex = ComputeTargetIndex(fromIndex, insertionIndex);
                if (targetIndex != fromIndex)
                {
                    viewModel.MoveCollectionItemTo(entry, targetIndex);
                }
            }
        }

        e.Handled = true;
    }

    private void OnRootPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_pendingEntry is null || !ReferenceEquals(e.Pointer, _capturedPointer))
        {
            return;
        }

        ResetDragState();
    }

    private void OnTopLevelKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _pendingEntry is not null)
        {
            CancelDrag();
            e.Handled = true;
        }
    }

    private void UpdateDragVisuals(Point pointerPos)
    {
        var pointerY = pointerPos.Y;
        var rootWidth = _coordinateRoot.Bounds.Width;
        var rootHeight = _coordinateRoot.Bounds.Height;
        var previewWidth = _dragPreview.Bounds.Width > 0 ? _dragPreview.Bounds.Width : 120.0;
        var previewHeight = _dragPreview.Bounds.Height > 0 ? _dragPreview.Bounds.Height : 24.0;
        var rawX = pointerPos.X + 14.0;
        var rawY = pointerY + 10.0 + previewHeight > rootHeight - 4.0
            ? pointerY - previewHeight - 10.0
            : pointerY + 10.0;
        var clampedX = Math.Clamp(rawX, 12.0, Math.Max(12.0, rootWidth - previewWidth - 8.0));
        var clampedY = Math.Clamp(rawY, 4.0, Math.Max(4.0, rootHeight - previewHeight - 4.0));
        _dragPreview.RenderTransform = new TranslateTransform(clampedX, clampedY);

        if (_getViewModel() is not { } viewModel)
        {
            _insertionIndicator.IsVisible = false;
            _targetInsertionIndex = -1;
            return;
        }

        var realized = new List<(int Index, double Top, double Height)>();
        foreach (var container in _list.GetRealizedContainers().OfType<ListBoxItem>())
        {
            if (container.DataContext is not PropertyEntry { CollectionIndex: { } idx })
            {
                continue;
            }

            if (container.TranslatePoint(default, _coordinateRoot) is { } pt)
            {
                realized.Add((idx, pt.Y, container.Bounds.Height));
            }
        }

        if (realized.Count == 0)
        {
            _insertionIndicator.IsVisible = false;
            _targetInsertionIndex = -1;
            return;
        }

        realized.Sort((a, b) => a.Top.CompareTo(b.Top));

        var last = realized[^1];
        var insertionIndex = last.Index + 1;
        var lineY = last.Top + last.Height;

        foreach (var item in realized)
        {
            if (pointerY < item.Top + item.Height * 0.5)
            {
                insertionIndex = item.Index;
                lineY = item.Top;
                break;
            }
        }

        var maxCount = viewModel.CollectionAdapter?.Count ?? viewModel.VisibleEntries.Count;
        insertionIndex = Math.Clamp(insertionIndex, 0, Math.Max(0, maxCount));
        _targetInsertionIndex = insertionIndex;

        var targetIndex = ComputeTargetIndex(_sourceIndex, insertionIndex);
        if (targetIndex == _sourceIndex)
        {
            _insertionIndicator.IsVisible = false;
            return;
        }

        var clampedLineY = Math.Clamp(lineY, 2.0, Math.Max(2.0, rootHeight - 2.0));
        _insertionIndicator.RenderTransform = new TranslateTransform(0, clampedLineY - 4.0);
        _insertionIndicator.IsVisible = true;
    }

    private void UpdateAutoScrollState(double pointerY)
    {
        var height = _coordinateRoot.Bounds.Height;
        var shouldScroll = height > AutoScrollEdgeZone * 2 &&
            (pointerY < AutoScrollEdgeZone || pointerY > height - AutoScrollEdgeZone);

        if (shouldScroll)
        {
            if (!_autoScrollTimer.IsEnabled)
            {
                _autoScrollTimer.Start();
            }
        }
        else if (_autoScrollTimer.IsEnabled)
        {
            _autoScrollTimer.Stop();
        }
    }

    private void OnAutoScrollTick(object? sender, EventArgs e)
    {
        if (!_isDragging || _getScrollViewer() is not { } scrollViewer)
        {
            _autoScrollTimer.Stop();
            return;
        }

        var height = _coordinateRoot.Bounds.Height;
        double deltaY;
        if (_lastPointerPos.Y < AutoScrollEdgeZone)
        {
            var ratio = Math.Clamp((AutoScrollEdgeZone - _lastPointerPos.Y) / AutoScrollEdgeZone, 0.0, 1.0);
            deltaY = -(MinAutoScrollStep + (MaxAutoScrollStep - MinAutoScrollStep) * ratio);
        }
        else if (_lastPointerPos.Y > height - AutoScrollEdgeZone)
        {
            var ratio = Math.Clamp((_lastPointerPos.Y - (height - AutoScrollEdgeZone)) / AutoScrollEdgeZone, 0.0, 1.0);
            deltaY = MinAutoScrollStep + (MaxAutoScrollStep - MinAutoScrollStep) * ratio;
        }
        else
        {
            _autoScrollTimer.Stop();
            return;
        }

        var maxOffsetY = Math.Max(0.0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
        var nextOffsetY = Math.Clamp(scrollViewer.Offset.Y + deltaY, 0.0, maxOffsetY);
        if (Math.Abs(nextOffsetY - scrollViewer.Offset.Y) <= 0.1)
        {
            _autoScrollTimer.Stop();
            return;
        }

        scrollViewer.Offset = new Vector(scrollViewer.Offset.X, nextOffsetY);
    }

    private void AttachEscapeHandler()
    {
        DetachEscapeHandler();
        _hookedTopLevel = TopLevel.GetTopLevel(_coordinateRoot);
        _hookedTopLevel?.AddHandler(InputElement.KeyDownEvent, OnTopLevelKeyDown, RoutingStrategies.Tunnel);
    }

    private void DetachEscapeHandler()
    {
        if (_hookedTopLevel is null)
        {
            return;
        }

        _hookedTopLevel.RemoveHandler(InputElement.KeyDownEvent, OnTopLevelKeyDown);
        _hookedTopLevel = null;
    }

    private void ResetDragState()
    {
        _autoScrollTimer.Stop();
        DetachEscapeHandler();

        if (_pendingEntry is not null)
        {
            _pendingEntry.IsDragSource = false;
        }

        _pendingEntry = null;
        _capturedPointer = null;
        _sourceIndex = -1;
        _targetInsertionIndex = -1;
        _isDragging = false;

        _dragPreview.IsVisible = false;
        _dragPreview.RenderTransform = null;
        _insertionIndicator.IsVisible = false;
        _insertionIndicator.RenderTransform = null;
    }
}
