using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Inspection.Properties;

namespace ClassicDiagnostics.Avalonia.Views.Elements.Properties;

internal partial class PropertyPaneView : DevUserControl<PropertyPaneViewModel>
{
    private const double StickyHeaderHeight = 22.0;

    private ScrollViewer? _listScrollViewer;
    private bool _isDraggingResizer;
    private Point _resizerDragStart;
    private double _resizerStartWidth;
    private bool _isStickySyncQueued;

    public PropertyPaneView()
    {
        InitializeComponent();
        PropertyList.Loaded += OnPropertyListLoaded;
        PropertyList.Unloaded += OnPropertyListUnloaded;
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
        if (e.PropertyName == nameof(PropertyPaneViewModel.NameColumnWidth))
        {
            UpdateColumnResizerPosition();
        }
    }

    private void OnPropertyListLoaded(object? sender, EventArgs e)
    {
        DetachListScrollViewer();
        _listScrollViewer = PropertyList.FindDescendantOfType<ScrollViewer>();
        if (_listScrollViewer is not null)
        {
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
        if (ColumnResizer is null)
        {
            return;
        }

        var nameWidth = ViewModel?.NameColumnWidth ?? PropertiesExplorerViewModel.DefaultNameColumnWidth;
        var topMargin = StickyGroupHeader?.IsVisible is true ? GetStickyHeaderHeight() : 0.0;
        // Align the 7px hit strip centered over the 6px gap between Name (x = 6 + nameWidth) and Value.
        ColumnResizer.Margin = new Thickness(6.0 + nameWidth - 0.5, topMargin, 0, 0);
    }

    private void OnStickyGroupHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { } pane || StickyGroupHeader is null)
        {
            return;
        }

        if (!e.GetCurrentPoint(StickyGroupHeader).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var groups = pane.GetVisibleGroups();
        if (groups.Count == 0)
        {
            return;
        }

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var (title, count, firstEntry) in groups)
        {
            var captured = firstEntry;
            var menuItem = new MenuItem
            {
                Header = $"{title} ({count})",
            };
            menuItem.Click += (_, _) =>
            {
                PropertyList.ScrollIntoView(captured);
                QueueStickyHeaderSync();
            };
            menu.Items.Add(menuItem);
        }

        menu.ShowAt(StickyGroupHeader);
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
