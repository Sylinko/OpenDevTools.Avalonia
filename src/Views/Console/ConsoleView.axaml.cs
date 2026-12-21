using System.Collections.Specialized;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Internals;

namespace OpenDevTools.Avalonia.Views.Console;

internal partial class ConsoleView : DevUserControl<ConsoleViewModel>
{
    private const double BottomSnapThreshold = 8.0;
    private const double LayoutDeltaEpsilon = 0.5;
    private const double MinEstimatedRowHeight = 16.0;
    private const double MaxEstimatedRowHeight = 64.0;
    private const double DefaultEstimatedRowHeight = 24.0;

    private ScrollViewer? _listScrollViewer;
    private ScrollBar? _verticalScrollBar;
    private bool _isProgrammaticScroll;
    private bool _isScrollToEndPending;
    private bool _isUserDraggingVerticalScrollBar;
    private double _pendingPausedEvictionOffsetDelta;
    private bool _isPausedCompensationPending;

    public ConsoleView()
    {
        InitializeComponent();
        ConsoleList.TemplateApplied += OnConsoleListTemplateApplied;
        ConsoleList.ContainerPrepared += OnConsoleListContainerPrepared;
        ConsoleList.ContainerClearing += OnConsoleListContainerClearing;
        ConsoleList.AddHandler(PointerWheelChangedEvent, OnConsoleListPointerWheelChanged, RoutingStrategies.Tunnel);

        foreach (var toggle in new[]
                 {
                     PART_LevelVerbose,
                     PART_LevelDebug,
                     PART_LevelInformation,
                     PART_LevelWarning,
                     PART_LevelError,
                     PART_LevelFatal,
                 })
        {
            toggle.AddHandler(PointerPressedEvent, OnLevelTogglePointerPressed, RoutingStrategies.Tunnel);
        }
    }

    public void OpenAndFocusFind()
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        vm.IsFindBarOpen = true;
        Dispatcher.UIThread.Post(
            () =>
            {
                PART_FindTextBox.Focus();
                PART_FindTextBox.SelectAll();
            },
            DispatcherPriority.Input);
    }

    protected override void OnViewModelAttached(ConsoleViewModel viewModel, CompositeDisposable subscriptions)
    {
        base.OnViewModelAttached(viewModel, subscriptions);
        viewModel.ScrollToRowRequested += OnScrollToRowRequested;
        viewModel.ScrollToEndRequested += OnScrollToEndRequested;
        viewModel.Rows.CollectionChanged += OnRowsCollectionChanged;
        subscriptions.Add(
            Disposable.Create(() =>
            {
                viewModel.ScrollToRowRequested -= OnScrollToRowRequested;
                viewModel.ScrollToEndRequested -= OnScrollToEndRequested;
                viewModel.Rows.CollectionChanged -= OnRowsCollectionChanged;
            }));
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachListScrollViewer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachListScrollViewer();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Handled || ViewModel is not { } vm)
        {
            return;
        }

        if (e.Key == Key.Escape && vm.IsFindBarOpen)
        {
            vm.IsFindBarOpen = false;
            ConsoleList.Focus();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.L && e.KeyModifiers.HasFlag(KeyModifiers.Control) && !IsTextInputFocused(e.Source))
        {
            vm.ClearCommand.Execute(null);
            e.Handled = true;
        }
    }

    private static void OnConsoleListContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        AvaloniaInternals.MarkDevToolsSubtree(e.Container);
    }

    private static void OnConsoleListContainerClearing(object? sender, ContainerClearingEventArgs e)
    {
        AvaloniaInternals.MarkDevToolsSubtree(e.Container);
    }

    private void OnConsoleListTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        DetachListScrollViewer();
        BindScrollViewer(e.NameScope.Find<ScrollViewer>("PART_ScrollViewer"));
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

        BindScrollViewer(ConsoleList.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault());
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

        if (ViewModel is { IsAutoScrollEnabled: true, Rows.Count: > 0 })
        {
            OnScrollToEndRequested(this, EventArgs.Empty);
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
            _verticalScrollBar.AddHandler(PointerPressedEvent, OnVerticalScrollBarPointerPressed, RoutingStrategies.Tunnel);
            _verticalScrollBar.AddHandler(PointerReleasedEvent, OnVerticalScrollBarPointerReleased, RoutingStrategies.Tunnel);
            _verticalScrollBar.AddHandler(PointerCaptureLostEvent, OnVerticalScrollBarPointerCaptureLost, RoutingStrategies.Tunnel);
        }
    }

    private void DetachVerticalScrollBar()
    {
        if (_verticalScrollBar is not null)
        {
            _verticalScrollBar.RemoveHandler(PointerPressedEvent, OnVerticalScrollBarPointerPressed);
            _verticalScrollBar.RemoveHandler(PointerReleasedEvent, OnVerticalScrollBarPointerReleased);
            _verticalScrollBar.RemoveHandler(PointerCaptureLostEvent, OnVerticalScrollBarPointerCaptureLost);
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

    private void OnConsoleListPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (ViewModel is not { } vm || Math.Abs(e.Delta.Y) < 0.001)
        {
            return;
        }

        if (CanInnerScrollViewerConsume(e.Source as Visual, e.Delta.Y))
        {
            return;
        }

        if (e.Delta.Y > 0 && vm.IsAutoScrollEnabled)
        {
            vm.SetAutoScrollFromScrollGesture(false);
        }
        else if (e.Delta.Y < 0 && !vm.IsAutoScrollEnabled && _listScrollViewer is { } viewer)
        {
            var maxOffsetY = Math.Max(0.0, viewer.Extent.Height - viewer.Viewport.Height);
            if (viewer.Offset.Y >= maxOffsetY - BottomSnapThreshold)
            {
                vm.SetAutoScrollFromScrollGesture(true);
            }
        }
    }

    private bool CanInnerScrollViewerConsume(Visual? source, double deltaY)
    {
        var current = source;
        while (current is not null && !ReferenceEquals(current, ConsoleList))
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

    private void OnRowsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Remove ||
            e.OldItems is not { Count: > 0 } removed ||
            ViewModel is not { IsAutoScrollEnabled: false } vm ||
            _listScrollViewer is not { } viewer ||
            _isUserDraggingVerticalScrollBar)
        {
            return;
        }

        var priorCount = vm.Rows.Count + removed.Count;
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

        if (delta <= LayoutDeltaEpsilon ||
            _isUserDraggingVerticalScrollBar ||
            _listScrollViewer is not { } viewer ||
            ViewModel is not { IsAutoScrollEnabled: false })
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
        if (_listScrollViewer is not { } viewer || ViewModel is not { } vm)
        {
            return;
        }

        var maxOffsetY = Math.Max(0.0, viewer.Extent.Height - viewer.Viewport.Height);
        var extentOrViewportChanged = Math.Abs(e.ExtentDelta.Y) > LayoutDeltaEpsilon ||
            Math.Abs(e.ViewportDelta.Y) > LayoutDeltaEpsilon;

        if (vm.IsAutoScrollEnabled)
        {
            if (_isUserDraggingVerticalScrollBar && e.OffsetDelta.Y < -LayoutDeltaEpsilon)
            {
                vm.SetAutoScrollFromScrollGesture(false);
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
                vm.SetAutoScrollFromScrollGesture(false);
            }
        }
        else if (!_isProgrammaticScroll &&
                 e.OffsetDelta.Y > LayoutDeltaEpsilon &&
                 (!extentOrViewportChanged || _isUserDraggingVerticalScrollBar) &&
                 viewer.Offset.Y >= maxOffsetY - BottomSnapThreshold)
        {
            vm.SetAutoScrollFromScrollGesture(true);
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

    private void OnScrollToRowRequested(object? sender, ConsoleLogRowViewModel row)
    {
        if (ViewModel is { IsAutoScrollEnabled: true, Rows.Count: > 0 } vm &&
            !ReferenceEquals(vm.Rows[^1], row))
        {
            vm.SetAutoScrollFromScrollGesture(false);
        }

        _isProgrammaticScroll = true;
        try
        {
            ConsoleList.ScrollIntoView(row);
        }
        finally
        {
            _isProgrammaticScroll = false;
        }
    }

    private void OnScrollToEndRequested(object? sender, EventArgs e)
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
        if (ViewModel is not { IsAutoScrollEnabled: true, Rows.Count: > 0 } vm)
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
                ConsoleList.ScrollIntoView(vm.Rows[^1]);
            }
            finally
            {
                _isProgrammaticScroll = false;
            }
        }
    }

    private void OnLevelTogglePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string levelTag } ||
            ViewModel is not { } vm ||
            !e.KeyModifiers.HasFlag(KeyModifiers.Alt) ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (Enum.TryParse<DevToolsLogLevel>(levelTag, ignoreCase: true, out var level))
        {
            vm.SoloLevel(level);
            e.Handled = true;
        }
    }

    private void OnRowHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { DataContext: ConsoleLogRowViewModel row } border ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (IsInsideInteractiveChild(e.Source as Visual, border))
        {
            return;
        }

        var expanding = !row.IsExpanded;
        if (expanding && ViewModel is { IsAutoScrollEnabled: true } autoScrollVm)
        {
            autoScrollVm.SetAutoScrollFromScrollGesture(false);
        }

        row.IsExpanded = expanding;
        if (ViewModel is { } vm)
        {
            vm.SelectedRow = row;
        }

        e.Handled = true;
    }

    private void OnRowContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Border { DataContext: ConsoleLogRowViewModel row } border || ViewModel is not { } vm)
        {
            return;
        }

        vm.SelectedRow = row;
        var flyout = new MenuFlyout();
        flyout.Items.Add(
            CreateItem(
                row.IsExpanded ? "Collapse" : "Expand",
                row.IsExpanded ? DevIconKind.ChevronUp : DevIconKind.ChevronDown,
                () => row.IsExpanded = !row.IsExpanded));
        flyout.Items.Add(new Separator());
        flyout.Items.Add(CreateItem("Copy Message", DevIconKind.Copy, () => row.CopyMessageCommand.Execute(null)));
        flyout.Items.Add(CreateItem("Copy Entry", DevIconKind.Copy, () => row.CopyTextCommand.Execute(null)));
        flyout.Items.Add(CreateItem("Copy as JSON", DevIconKind.Braces, () => row.CopyJsonCommand.Execute(null)));
        flyout.Items.Add(CreateItem("Copy Timestamp (ISO)", DevIconKind.Copy, () => row.CopyTimestampCommand.Execute(null)));
        if (row.HasVisualSource)
        {
            flyout.Items.Add(new Separator());
            flyout.Items.Add(CreateItem("Locate Element", DevIconKind.Target, () => row.LocateElementCommand.Execute(null)));
        }

        flyout.Items.Add(new Separator());
        flyout.Items.Add(CreateItem($"Filter level: {row.Level}", DevIconKind.Filter, () => row.FilterLevelCommand.Execute(null)));
        flyout.Items.Add(CreateItem($"Exclude level: {row.Level}", DevIconKind.Ban, () => row.ExcludeLevelCommand.Execute(null)));
        flyout.Items.Add(CreateItem($"Filter source: {row.Record.Source}", DevIconKind.Filter, () => row.FilterSourceCommand.Execute(null)));
        flyout.Items.Add(CreateItem($"Exclude source: {row.Record.Source}", DevIconKind.Ban, () => row.ExcludeSourceCommand.Execute(null)));
        if (row is { HasCategory: true, Record.Category: { } category })
        {
            flyout.Items.Add(CreateItem($"Filter category: {category}", DevIconKind.Filter, () => row.FilterCategoryCommand.Execute(null)));
            flyout.Items.Add(CreateItem($"Exclude category: {category}", DevIconKind.Ban, () => row.ExcludeCategoryCommand.Execute(null)));
        }

        flyout.ShowAt(border, showAtPointer: true);
        e.Handled = true;
    }

    private void OnPropertyRowContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Border { DataContext: ConsolePropertyItemViewModel prop } border)
        {
            return;
        }

        var flyout = new MenuFlyout();
        flyout.Items.Add(CreateItem($"Filter {prop.Key}={prop.ValueDisplay}", DevIconKind.Filter, () => prop.FilterCommand.Execute(null)));
        flyout.Items.Add(CreateItem($"Exclude {prop.Key}={prop.ValueDisplay}", DevIconKind.Ban, () => prop.ExcludeCommand.Execute(null)));
        flyout.Items.Add(new Separator());
        flyout.Items.Add(CreateItem("Copy Value", DevIconKind.Copy, () => prop.CopyValueCommand.Execute(null)));
        flyout.ShowAt(border, showAtPointer: true);
        e.Handled = true;
    }

    private void OnFindTextBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                vm.FindPreviousCommand.Execute(null);
            }
            else
            {
                vm.FindNextCommand.Execute(null);
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            vm.IsFindBarOpen = false;
            ConsoleList.Focus();
            e.Handled = true;
        }
    }

    private void OnConsoleListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || IsTextInputFocused(e.Source) || ViewModel is not { } vm)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.PageUp:
            case Key.Up:
            case Key.Home:
                if (vm.IsAutoScrollEnabled)
                {
                    vm.SetAutoScrollFromScrollGesture(false);
                }

                return;
            case Key.End:
                if (!vm.IsAutoScrollEnabled)
                {
                    vm.SetAutoScrollFromScrollGesture(true);
                }

                OnScrollToEndRequested(this, EventArgs.Empty);
                return;
            case Key.L when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                vm.ClearCommand.Execute(null);
                e.Handled = true;
                return;
        }

        if (vm.SelectedRow is not { } row)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
            case Key.Space:
                var expanding = !row.IsExpanded;
                if (expanding && vm.IsAutoScrollEnabled)
                {
                    vm.SetAutoScrollFromScrollGesture(false);
                }

                row.IsExpanded = expanding;
                e.Handled = true;
                break;
            case Key.Right:
                if (!row.IsExpanded)
                {
                    if (vm.IsAutoScrollEnabled)
                    {
                        vm.SetAutoScrollFromScrollGesture(false);
                    }

                    row.IsExpanded = true;
                    e.Handled = true;
                }

                break;
            case Key.Left:
                if (row.IsExpanded)
                {
                    row.IsExpanded = false;
                    e.Handled = true;
                }

                break;
            case Key.C when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                row.CopyTextCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private static bool IsInsideInteractiveChild(Visual? source, Visual? boundary)
    {
        var current = source;
        while (current is not null && !ReferenceEquals(current, boundary))
        {
            if (current is Button or ToggleButton or TextBox)
            {
                return true;
            }

            current = current.GetVisualParent();
        }

        return false;
    }

    private static bool IsTextInputFocused(object? source) => source is TextBox;

    private static MenuItem CreateItem(string header, DevIconKind iconKind, Action action) =>
        new()
        {
            Header = header,
            Icon = new DevIcon { Kind = iconKind, Size = 12 },
            Command = new RelayCommand(action),
        };
}
