using OpenDevTools.Avalonia.Inspection.Resources;

namespace OpenDevTools.Avalonia.Views.Elements;

internal partial class ElementResourcesView : DevUserControl<ElementResourcesViewModel>
{
    private const double StickyHeaderHeight = 24.0;

    private ScrollViewer? _listScrollViewer;
    private bool _isDraggingResizer;
    private Point _resizerDragStart;
    private double _resizerStartWidth;
    private bool _isStickySyncQueued;

    public ElementResourcesView()
    {
        InitializeComponent();
        ResourceListBox.Loaded += OnResourceListLoaded;
        ResourceListBox.Unloaded += OnResourceListUnloaded;
    }

    protected override void OnViewModelAttached(ElementResourcesViewModel viewModel, CompositeDisposable subscriptions)
    {
        viewModel.FocusEntryRequested += OnFocusEntryRequested;
        subscriptions.Add(Disposable.Create(() => viewModel.FocusEntryRequested -= OnFocusEntryRequested));
        subscriptions.SubscribePropertyChanged(viewModel, OnViewModelPropertyChanged);
        subscriptions.SubscribeCollectionChanged(viewModel.Resources, (_, _) => QueueStickyHeaderSync());
        SyncValueEditorControl(viewModel);
        UpdateColumnResizerPosition();
        QueueStickyHeaderSync();
    }

    protected override void OnViewModelDetached(ElementResourcesViewModel viewModel)
    {
        if (ResourceValueEditorHost is not null)
        {
            ResourceValueEditorHost.Child = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not ElementResourcesViewModel viewModel)
        {
            return;
        }

        if (e.PropertyName == nameof(ElementResourcesViewModel.SelectedResourceEditorEntry))
        {
            SyncValueEditorControl(viewModel);
        }
        else if (e.PropertyName is nameof(ElementResourcesViewModel.KeyColumnWidth) or nameof(ElementResourcesViewModel.HasNoResources))
        {
            UpdateColumnResizerPosition();
        }
    }

    private void SyncValueEditorControl(ElementResourcesViewModel viewModel)
    {
        if (ResourceValueEditorHost is not null)
        {
            ResourceValueEditorHost.Child = viewModel.CreateSelectedResourceEditorControl();
        }
    }

    private void OnResourceListLoaded(object? sender, EventArgs e)
    {
        DetachListScrollViewer();
        _listScrollViewer = ResourceListBox.FindDescendantOfType<ScrollViewer>();
        if (_listScrollViewer is not null)
        {
            _listScrollViewer.ScrollChanged += OnListScrollChanged;
        }

        UpdateColumnResizerPosition();
        QueueStickyHeaderSync();
    }

    private void OnResourceListUnloaded(object? sender, EventArgs e)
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

        var scrollViewer = _listScrollViewer ?? ResourceListBox.FindDescendantOfType<ScrollViewer>();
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
        var stickyHeight = StickyGroupHeader.Bounds.Height > 0 ? StickyGroupHeader.Bounds.Height : StickyHeaderHeight;

        foreach (var item in ResourceListBox.GetRealizedContainers().OfType<ListBoxItem>().OrderBy(i => i.TranslatePoint(default, scrollViewer)?.Y ?? double.MaxValue))
        {
            if (item.DataContext is not ElementResourceEntryViewModel entry)
            {
                continue;
            }

            if (item.TranslatePoint(default, scrollViewer) is not { } point)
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

    private void UpdateColumnResizerPosition()
    {
        if (ColumnResizer is null)
        {
            return;
        }

        var keyWidth = ViewModel?.KeyColumnWidth ?? ElementResourcesViewModel.DefaultKeyColumnWidth;
        var isEmpty = ViewModel is null or { HasNoResources: true };
        var topMargin = StickyGroupHeader?.IsVisible is true
            ? (StickyGroupHeader.Bounds.Height > 0 ? StickyGroupHeader.Bounds.Height : StickyHeaderHeight)
            : 0.0;

        ColumnResizer.IsVisible = !isEmpty;
        ColumnResizer.Margin = new Thickness(6.0 + keyWidth - 0.5, topMargin, 0, 0);
    }

    private void OnGroupHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        var anchor = sender as Control ?? StickyGroupHeader;
        if (anchor is null || !e.GetCurrentPoint(anchor).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var groups = vm.GetVisibleGroups();
        if (groups.Count == 0)
        {
            return;
        }

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        ElementResourceEntryViewModel? pendingJumpTarget = null;
        foreach (var (title, count, firstEntry) in groups)
        {
            var captured = firstEntry;
            var menuItem = new MenuItem { Header = $"{title} ({count})" };
            menuItem.Click += (_, _) => pendingJumpTarget = captured;
            menu.Items.Add(menuItem);
        }

        menu.Closed += (_, _) =>
        {
            if (pendingJumpTarget is not { } target)
            {
                return;
            }

            pendingJumpTarget = null;
            ResourceListBox.ScrollIntoView(target);
            QueueStickyHeaderSync();
        };

        menu.ShowAt(anchor);
        e.Handled = true;
    }

    private void OnColumnResizerPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { } vm || ColumnResizer is null || !e.GetCurrentPoint(ColumnResizer).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            vm.KeyColumnWidth = ElementResourcesViewModel.DefaultKeyColumnWidth;
            e.Handled = true;
            return;
        }

        _isDraggingResizer = true;
        _resizerDragStart = e.GetPosition(this);
        _resizerStartWidth = vm.KeyColumnWidth;
        ColumnResizer.Classes.Add("dragging");
        e.Pointer.Capture(ColumnResizer);
        e.Handled = true;
    }

    private void OnColumnResizerPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDraggingResizer || ViewModel is not { } vm)
        {
            return;
        }

        vm.KeyColumnWidth = _resizerStartWidth + (e.GetPosition(this).X - _resizerDragStart.X);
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

    private void OnFocusEntryRequested(object? sender, ElementResourceEntryViewModel entry)
    {
        Dispatcher.UIThread.Post(
            () =>
            {
                if (ReferenceEquals(ViewModel, sender) && ResourceListBox.IsAttachedToVisualTree())
                {
                    ResourceListBox.ScrollIntoView(entry);
                    QueueStickyHeaderSync();
                }
            },
            DispatcherPriority.Loaded);
    }
}
