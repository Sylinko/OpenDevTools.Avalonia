using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Inspection.Properties;

namespace ClassicDiagnostics.Avalonia.Views.Elements.Properties;

internal partial class PropertyPaneView : DevUserControl<PropertyPaneViewModel>
{
    private const double StickyHeaderHeight = 24.0;
    private const double RowHorizontalMarginAndGap = 14.0;
    private const double RowMinActionsWidth = 84.0;
    private const double ValueActionsGap = 6.0;

    private ScrollViewer? _listScrollViewer;
    private bool _isDraggingResizer;
    private Point _resizerDragStart;
    private double _resizerStartWidth;
    private bool _isDraggingValueResizer;
    private Point _valueResizerDragStart;
    private double _valueResizerStartWidth;
    private bool _isStickySyncQueued;

    public PropertyPaneView()
    {
        InitializeComponent();
        PropertyList.Loaded += OnPropertyListLoaded;
        PropertyList.Unloaded += OnPropertyListUnloaded;
        PropertyList.SizeChanged += OnPropertyListSizeChanged;
    }

    public void FocusFilterBox()
    {
        PaneFilterBox?.Focus();
        PaneFilterBox?.SelectAll();
    }

    protected override void OnViewModelAttached(PropertyPaneViewModel viewModel, CompositeDisposable subscriptions)
    {
        viewModel.ScrollToEntryRequested += OnScrollToEntryRequested;
        subscriptions.Add(() => viewModel.ScrollToEntryRequested -= OnScrollToEntryRequested);
        subscriptions.SubscribePropertyChanged(viewModel, OnViewModelPropertyChanged);
        subscriptions.SubscribeCollectionChanged(viewModel.VisibleEntries, (_, _) => QueueStickyHeaderSync());

        UpdateColumnResizerPosition();
        QueueStickyHeaderSync();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PropertyPaneViewModel.NameColumnWidth) or nameof(PropertyPaneViewModel.ValueColumnWidth))
        {
            UpdateColumnResizerPosition();
        }
    }

    private void OnPropertyListSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        UpdateColumnResizerPosition();
    }

    private void OnPropertyListLoaded(object? sender, EventArgs e)
    {
        DetachListScrollViewer();
        _listScrollViewer = PropertyList.FindDescendantOfType<ScrollViewer>();
        if (_listScrollViewer is not null)
        {
            _listScrollViewer.BringIntoViewOnFocusChange = false;
            _listScrollViewer.ScrollChanged += OnListScrollChanged;
        }

        UpdateColumnResizerPosition();
        QueueStickyHeaderSync();
    }

    private void OnPropertyListUnloaded(object? sender, EventArgs e)
    {
        DetachListScrollViewer();
    }

    private void DetachListScrollViewer()
    {
        if (_listScrollViewer is null)
        {
            return;
        }

        _listScrollViewer.ScrollChanged -= OnListScrollChanged;
        _listScrollViewer = null;
    }

    private void OnListScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        UpdateStickyGroupHeader();
    }

    private void QueueStickyHeaderSync()
    {
        if (_isStickySyncQueued)
        {
            return;
        }

        _isStickySyncQueued = true;
        Dispatcher.UIThread.Post(
            () =>
            {
                _isStickySyncQueued = false;
                UpdateStickyGroupHeader();
            },
            DispatcherPriority.Loaded);
    }

    private void UpdateStickyGroupHeader()
    {
        if (ViewModel is null || StickyGroupHeader is null || StickyGroupHeaderText is null)
        {
            return;
        }

        var scrollViewer = _listScrollViewer ?? PropertyList.FindDescendantOfType<ScrollViewer>();
        if (scrollViewer is null || scrollViewer.Offset.Y <= 0.5)
        {
            StickyGroupHeader.IsVisible = false;
            StickyGroupHeader.RenderTransform = null;
            UpdateColumnResizerPosition();
            return;
        }

        string? topGroupTitle = null;
        var nextHeaderOffset = double.PositiveInfinity;
        var foundTop = false;

        var stickyHeight = GetStickyHeaderHeight();
        foreach (var item in PropertyList.GetRealizedContainers().OfType<ListBoxItem>().OrderBy(i => i.TranslatePoint(default, scrollViewer)?.Y ?? double.MaxValue))
        {
            if (item.DataContext is not PropertyEntry entry)
            {
                continue;
            }

            var topLeft = item.TranslatePoint(default, scrollViewer);
            if (topLeft is not { } point)
            {
                continue;
            }

            var bottom = point.Y + item.Bounds.Height;
            if (!foundTop && bottom > 1.0)
            {
                topGroupTitle = entry.GroupHeaderText;
                foundTop = true;
                continue;
            }

            if (foundTop && entry.IsFirstInGroup && point.Y > 0 && point.Y < stickyHeight)
            {
                nextHeaderOffset = point.Y;
                break;
            }

            if (point.Y >= stickyHeight)
            {
                break;
            }
        }

        if (string.IsNullOrEmpty(topGroupTitle))
        {
            StickyGroupHeader.IsVisible = false;
            StickyGroupHeader.RenderTransform = null;
        }
        else
        {
            StickyGroupHeaderText.Text = topGroupTitle;
            StickyGroupHeader.IsVisible = true;
            StickyGroupHeader.RenderTransform = nextHeaderOffset < stickyHeight
                ? new TranslateTransform(0, nextHeaderOffset - stickyHeight)
                : null;
        }

        UpdateColumnResizerPosition();
    }

    private double GetStickyHeaderHeight()
    {
        return StickyGroupHeader is { Bounds.Height: > 0 } header ? header.Bounds.Height : StickyHeaderHeight;
    }

    private void UpdateColumnResizerPosition()
    {
        var nameWidth = ViewModel?.NameColumnWidth ?? PropertiesExplorerViewModel.DefaultNameColumnWidth;
        var topMargin = StickyGroupHeader?.IsVisible is true ? GetStickyHeaderHeight() : 0.0;

        if (ColumnResizer is not null)
        {
            // Align the 7px hit strip centered over the 6px gap between Name (x = 6 + nameWidth) and Value.
            ColumnResizer.Margin = new Thickness(6.0 + nameWidth - 0.5, topMargin, 0, 0);
        }

        if (ValueColumnResizer is not null)
        {
            var renderedValueWidth = GetRenderedValueColumnWidth(nameWidth);
            // Align the 7px hit strip centered over the 6px gap between Value and Actions.
            ValueColumnResizer.Margin = new Thickness(12.0 + nameWidth + renderedValueWidth - 0.5, topMargin, 0, 0);
        }
    }

    private double GetRenderedValueColumnWidth(double nameWidth)
    {
        var valueWidth = ViewModel?.ValueColumnWidth ?? PropertiesExplorerViewModel.DefaultValueColumnWidth;
        var viewportWidth = GetListViewportWidth();
        if (viewportWidth <= 0)
        {
            return valueWidth;
        }

        var panelWidth = Math.Max(0.0, viewportWidth - nameWidth - RowHorizontalMarginAndGap);
        return Math.Max(60.0, Math.Min(valueWidth, panelWidth - RowMinActionsWidth - ValueActionsGap));
    }

    private double GetListViewportWidth()
    {
        var scrollViewer = _listScrollViewer ?? PropertyList.FindDescendantOfType<ScrollViewer>();
        if (scrollViewer is { Viewport.Width: > 0 })
        {
            return scrollViewer.Viewport.Width;
        }

        return PropertyList.Bounds.Width;
    }

    internal void ScrollToGroup(PropertyEntry targetEntry)
    {
        if (ViewModel is not { } pane)
        {
            return;
        }

        var scrollViewer = _listScrollViewer ?? PropertyList.FindDescendantOfType<ScrollViewer>();
        var entryIndex = pane.VisibleEntries.IndexOf(targetEntry);
        if (scrollViewer is null || entryIndex < 0)
        {
            PropertyList.ScrollIntoView(targetEntry);
            QueueStickyHeaderSync();
            return;
        }

        scrollViewer.BringIntoViewOnFocusChange = false;

        var priorGroupHeaders = 0;
        for (var i = 0; i < entryIndex; i++)
        {
            if (pane.VisibleEntries[i].IsFirstInGroup)
            {
                priorGroupHeaders++;
            }
        }

        var groupHeight = GetStickyHeaderHeight();
        var rowHeight = GetEstimatedRowHeight();
        var estimatedY = entryIndex * rowHeight + priorGroupHeaders * groupHeight;
        var maxOffsetY = Math.Max(0.0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
        scrollViewer.Offset = new Vector(scrollViewer.Offset.X, Math.Clamp(estimatedY, 0.0, maxOffsetY));

        // Second pass after virtualization realizes the target container to snap its header flush to Y = 0.
        Dispatcher.UIThread.Post(
            () => SnapGroupContainerToTop(scrollViewer, targetEntry, remainingRetries: 2),
            DispatcherPriority.Loaded);
    }

    private void SnapGroupContainerToTop(ScrollViewer scrollViewer, PropertyEntry targetEntry, int remainingRetries)
    {
        if (PropertyList.ContainerFromItem(targetEntry) is not ListBoxItem container)
        {
            if (remainingRetries > 0)
            {
                PropertyList.ScrollIntoView(targetEntry);
                Dispatcher.UIThread.Post(
                    () => SnapGroupContainerToTop(scrollViewer, targetEntry, remainingRetries - 1),
                    DispatcherPriority.Loaded);
                return;
            }

            UpdateStickyGroupHeader();
            return;
        }

        if (container.TranslatePoint(default, scrollViewer) is { } point && Math.Abs(point.Y) > 0.5)
        {
            var refinedMaxY = Math.Max(0.0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
            scrollViewer.Offset = new Vector(scrollViewer.Offset.X, Math.Clamp(scrollViewer.Offset.Y + point.Y, 0.0, refinedMaxY));
        }

        UpdateStickyGroupHeader();
    }

    private double GetEstimatedRowHeight()
    {
        var realizedRow = PropertyList.GetVisualDescendants()
            .OfType<Border>()
            .FirstOrDefault(b => b.Classes.Contains("dev-prop-row") && b.Bounds.Height > 0);
        if (realizedRow is not null)
        {
            return realizedRow.Bounds.Height;
        }

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.Classes.Contains("large") is true)
        {
            return 36.0;
        }

        return topLevel?.Classes.Contains("comfortable") is true ? 30.0 : 24.0;
    }

    private void OnGroupHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { } pane)
        {
            return;
        }

        var anchor = sender as Control ?? StickyGroupHeader;
        if (anchor is null || !e.GetCurrentPoint(anchor).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var groups = pane.GetVisibleGroups();
        if (groups.Count == 0)
        {
            return;
        }

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        PropertyEntry? pendingJumpTarget = null;
        foreach (var (title, count, firstEntry) in groups)
        {
            var captured = firstEntry;
            var menuItem = new MenuItem
            {
                Header = $"{title} ({count})",
            };
            menuItem.Click += (_, _) => pendingJumpTarget = captured;
            menu.Items.Add(menuItem);
        }

        menu.Closed += (_, _) =>
        {
            if (pendingJumpTarget is { } target)
            {
                pendingJumpTarget = null;
                ScrollToGroup(target);
            }
        };

        menu.ShowAt(anchor);
        e.Handled = true;
    }

    private void OnColumnResizerPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { } pane || ColumnResizer is null)
        {
            return;
        }

        if (!e.GetCurrentPoint(ColumnResizer).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            pane.NameColumnWidth = PropertiesExplorerViewModel.DefaultNameColumnWidth;
            e.Handled = true;
            return;
        }

        _isDraggingResizer = true;
        _resizerDragStart = e.GetPosition(this);
        _resizerStartWidth = pane.NameColumnWidth;
        ColumnResizer.Classes.Add("dragging");
        e.Pointer.Capture(ColumnResizer);
        e.Handled = true;
    }

    private void OnColumnResizerPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDraggingResizer || ViewModel is not { } pane)
        {
            return;
        }

        var deltaX = e.GetPosition(this).X - _resizerDragStart.X;
        pane.NameColumnWidth = _resizerStartWidth + deltaX;
        e.Handled = true;
    }

    private void OnColumnResizerPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDraggingResizer || ColumnResizer is null)
        {
            return;
        }

        _isDraggingResizer = false;
        ColumnResizer.Classes.Remove("dragging");
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnColumnResizerPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (!_isDraggingResizer || ColumnResizer is null)
        {
            return;
        }

        _isDraggingResizer = false;
        ColumnResizer.Classes.Remove("dragging");
    }

    private void OnValueColumnResizerPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { } pane || ValueColumnResizer is null)
        {
            return;
        }

        if (!e.GetCurrentPoint(ValueColumnResizer).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            pane.ValueColumnWidth = PropertiesExplorerViewModel.DefaultValueColumnWidth;
            e.Handled = true;
            return;
        }

        _isDraggingValueResizer = true;
        _valueResizerDragStart = e.GetPosition(this);
        _valueResizerStartWidth = GetRenderedValueColumnWidth(pane.NameColumnWidth);
        ValueColumnResizer.Classes.Add("dragging");
        e.Pointer.Capture(ValueColumnResizer);
        e.Handled = true;
    }

    private void OnValueColumnResizerPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDraggingValueResizer || ViewModel is not { } pane)
        {
            return;
        }

        var deltaX = e.GetPosition(this).X - _valueResizerDragStart.X;
        var viewportWidth = GetListViewportWidth();
        var maxLiveWidth = viewportWidth > 0
            ? Math.Max(
                PropertiesExplorerViewModel.MinValueColumnWidth,
                Math.Min(
                    PropertiesExplorerViewModel.MaxValueColumnWidth,
                    viewportWidth - pane.NameColumnWidth - RowHorizontalMarginAndGap - RowMinActionsWidth - ValueActionsGap))
            : PropertiesExplorerViewModel.MaxValueColumnWidth;

        pane.ValueColumnWidth = Math.Clamp(_valueResizerStartWidth + deltaX, PropertiesExplorerViewModel.MinValueColumnWidth, maxLiveWidth);
        e.Handled = true;
    }

    private void OnValueColumnResizerPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDraggingValueResizer || ValueColumnResizer is null)
        {
            return;
        }

        _isDraggingValueResizer = false;
        ValueColumnResizer.Classes.Remove("dragging");
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnValueColumnResizerPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (!_isDraggingValueResizer || ValueColumnResizer is null)
        {
            return;
        }

        _isDraggingValueResizer = false;
        ValueColumnResizer.Classes.Remove("dragging");
    }

    private void OnScrollToEntryRequested(object? sender, PropertyEntry entry)
    {
        PropertyList?.ScrollIntoView(entry);
        QueueStickyHeaderSync();
    }

    private void OnPropertyListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ViewModel is not { } pane)
        {
            return;
        }

        if (IsInsideInteractiveEditor(e.Source as Visual))
        {
            return;
        }

        if (FindEntryFromSource(e.Source as Visual) is { CanDrillIn: true } entry)
        {
            pane.RequestOpenEntry(entry);
            e.Handled = true;
        }
    }

    private void OnPropertyListKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { SelectedEntry: { CanDrillIn: true } selected } pane)
        {
            return;
        }

        if (IsInsideInteractiveEditor(e.Source as Visual))
        {
            return;
        }

        if (e.Key is Key.Enter or Key.Right)
        {
            pane.RequestOpenEntry(selected);
            e.Handled = true;
        }
    }

    private static bool IsInsideInteractiveEditor(Visual? source)
    {
        if (source is null)
        {
            return false;
        }

        return source.GetSelfAndVisualAncestors().Any(v =>
            v is TextBox or CheckBox or ComboBox or Button or ToggleButton or AutoCompleteBox or Controls.FontFamilyPicker);
    }

    private static PropertyEntry? FindEntryFromSource(Visual? source)
    {
        return source?
            .GetSelfAndVisualAncestors()
            .OfType<ListBoxItem>()
            .Select(item => item.DataContext as PropertyEntry)
            .FirstOrDefault(e => e is not null);
    }
}
