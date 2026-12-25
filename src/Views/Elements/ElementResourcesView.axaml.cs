using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Resources;

namespace OpenDevTools.Avalonia.Views.Elements;

internal partial class ElementResourcesView : DevUserControl<ElementResourcesViewModel>
{
    private const double StickyHeaderHeight = 24.0;

    private readonly ColumnResizerDragHandler _keyResizerDrag = new();
    private ScrollViewer? _listScrollViewer;
    private double? _savedDetailHeight;
    private bool _isStickySyncQueued;

    public ElementResourcesView()
    {
        InitializeComponent();
        ResourceListBox.Loaded += OnResourceListLoaded;
        ResourceListBox.Unloaded += OnResourceListUnloaded;
    }

    public void FocusFilterBox()
    {
        ResourceFilterBox?.Focus();
        ResourceFilterBox?.SelectAll();
    }

    protected override void OnViewModelAttached(ElementResourcesViewModel viewModel, CompositeDisposable subscriptions)
    {
        viewModel.FocusEntryRequested += OnFocusEntryRequested;
        subscriptions.Add(Disposable.Create(() => viewModel.FocusEntryRequested -= OnFocusEntryRequested));
        subscriptions.SubscribePropertyChanged(viewModel, OnViewModelPropertyChanged);
        subscriptions.SubscribeCollectionChanged(viewModel.Resources, (_, _) => QueueStickyHeaderSync());
        SyncValueEditorControl(viewModel);
        UpdateDetailRowLayout(viewModel.HasSelectedResource);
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
        else if (e.PropertyName == nameof(ElementResourcesViewModel.HasSelectedResource))
        {
            UpdateDetailRowLayout(viewModel.HasSelectedResource);
        }
        else if (e.PropertyName is nameof(ElementResourcesViewModel.KeyColumnWidth) or nameof(ElementResourcesViewModel.HasNoResources))
        {
            UpdateColumnResizerPosition();
        }
    }

    private void UpdateDetailRowLayout(bool hasSelection)
    {
        if (RootGrid is null || RootGrid.RowDefinitions.Count <= 4)
        {
            return;
        }

        var detailRow = RootGrid.RowDefinitions[4];
        if (hasSelection)
        {
            detailRow.MinHeight = 96;
            detailRow.MaxHeight = 340;
            detailRow.Height = _savedDetailHeight is { } savedHeight
                ? new GridLength(savedHeight, GridUnitType.Pixel)
                : GridLength.Auto;
        }
        else
        {
            detailRow.MinHeight = 0;
            detailRow.Height = GridLength.Auto;
        }
    }

    private void OnDetailSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        if (RootGrid is null || RootGrid.RowDefinitions.Count <= 4)
        {
            return;
        }

        var detailRow = RootGrid.RowDefinitions[4];
        if (detailRow.Height.IsAbsolute && detailRow.Height.Value >= 96)
        {
            _savedDetailHeight = Math.Clamp(detailRow.Height.Value, 96, 340);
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
        GroupedListChromeHelper.UpdateStickyGroupHeader<ElementResourceEntryViewModel>(
            ResourceListBox,
            scrollViewer,
            StickyGroupHeader,
            StickyGroupHeaderText,
            StickyHeaderHeight,
            static entry => entry.GroupHeaderText,
            static entry => entry.IsFirstInGroup);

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

        GroupedListChromeHelper.ShowGroupJumpMenu(
            anchor,
            groups,
            target =>
            {
                ResourceListBox.ScrollIntoView(target);
                QueueStickyHeaderSync();
            });
        e.Handled = true;
    }

    private void OnColumnResizerPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { } vm || ColumnResizer is null)
        {
            return;
        }

        _keyResizerDrag.OnPointerPressed(
            this,
            ColumnResizer,
            e,
            vm.KeyColumnWidth,
            () => vm.KeyColumnWidth = ElementResourcesViewModel.DefaultKeyColumnWidth);
    }

    private void OnColumnResizerPointerMoved(object? sender, PointerEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        _keyResizerDrag.OnPointerMoved(this, e, width => vm.KeyColumnWidth = width);
    }

    private void OnColumnResizerPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (ColumnResizer is not null)
        {
            _keyResizerDrag.OnPointerReleased(ColumnResizer, e);
        }
    }

    private void OnColumnResizerPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (ColumnResizer is not null)
        {
            _keyResizerDrag.OnPointerCaptureLost(ColumnResizer);
        }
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
