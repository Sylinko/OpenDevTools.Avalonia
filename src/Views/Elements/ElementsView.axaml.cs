using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Trees;

namespace OpenDevTools.Avalonia.Views.Elements;

internal partial class ElementsView : DevUserControl<ElementsViewModel>
{
    private ElementTreeNode? _lastHoveredTreeNode;

    public ElementsView()
    {
        InitializeComponent();
    }

    protected override void OnViewModelAttached(ElementsViewModel viewModel, CompositeDisposable subscriptions)
    {
        viewModel.ScrollToNodeRequested += OnScrollToNodeRequested;
        subscriptions.Add(Disposable.Create(() => viewModel.ScrollToNodeRequested -= OnScrollToNodeRequested));
        subscriptions.SubscribePropertyChanged(viewModel, OnViewModelPropertyChanged);
        if (ElementsSplitGrid is not null && ElementsSplitter is not null)
        {
            subscriptions.Add(SplitterPersistence.AttachColumnStarRatio(
                ElementsSplitGrid,
                leftColumnIndex: 0,
                rightColumnIndex: 2,
                ElementsSplitter,
                () => viewModel.Settings.ElementsTreePaneRatio,
                ratio => viewModel.Settings.ElementsTreePaneRatio = ratio));
        }
    }

    private void OnScrollToNodeRequested(object? sender, ElementTreeNode node)
    {
        Dispatcher.UIThread.Post(() => ScrollTreeNodeIntoView(node, remainingRetries: 1), DispatcherPriority.Loaded);
    }

    private void ScrollTreeNodeIntoView(ElementTreeNode node, int remainingRetries)
    {
        if (!ElementTree.IsAttachedToVisualTree())
        {
            return;
        }

        if (ElementTree.TreeContainerFromItem(node) is { } directContainer)
        {
            directContainer.BringIntoView();
            return;
        }

        // Realize ancestor containers top-down so virtualized/newly expanded targets can scroll into view.
        var chain = new Stack<ElementTreeNode>();
        for (var current = node; current is not null; current = current.Parent)
        {
            chain.Push(current);
        }

        while (chain.Count > 0)
        {
            var step = chain.Pop();
            if (step.Parent is not null)
            {
                step.Parent.IsExpanded = true;
            }

            ElementTree.UpdateLayout();
            if (ElementTree.TreeContainerFromItem(step) is { } container)
            {
                container.BringIntoView();
            }
        }

        if (ElementTree.TreeContainerFromItem(node) is { } finalContainer)
        {
            finalContainer.BringIntoView();
        }
        else if (remainingRetries > 0)
        {
            Dispatcher.UIThread.Post(() => ScrollTreeNodeIntoView(node, remainingRetries - 1), DispatcherPriority.Loaded);
        }
    }

    protected override void OnViewModelDetached(ElementsViewModel viewModel)
    {
        _lastHoveredTreeNode = null;
        viewModel.SetHoveredTreeNode(null);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ElementsViewModel.IsSearchOpen) && ViewModel?.IsSearchOpen is true)
        {
            FocusAndSelectSearchBox();
        }
    }

    public void OpenAndFocusSearch()
    {
        if (ViewModel is null)
        {
            return;
        }

        if (ViewModel.IsSearchOpen)
        {
            FocusAndSelectSearchBox();
        }
        else
        {
            ViewModel.IsSearchOpen = true;
        }
    }

    private void FocusAndSelectSearchBox()
    {
        Dispatcher.UIThread.Post(
            () =>
            {
                if (TreeSearchBox is { IsVisible: true } box)
                {
                    box.Focus();
                    box.SelectAll();
                }
            },
            DispatcherPriority.Loaded);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (e.Source is Visual sourceVisual)
            {
                foreach (var ancestor in sourceVisual.GetSelfAndVisualAncestors())
                {
                    if (ancestor is Properties.PropertiesView or StylesView or ElementResourcesView or ElementEventsView)
                    {
                        return;
                    }
                }
            }

            OpenAndFocusSearch();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.C &&
            e.KeyModifiers.HasFlag(KeyModifiers.Control) &&
            e.Source is not TextBox &&
            ViewModel.CopySelectorCommand.CanExecute(null))
        {
            ViewModel.CopySelectorCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnTreeSearchBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                {
                    if (ViewModel.FindPreviousCommand.CanExecute(null))
                    {
                        ViewModel.FindPreviousCommand.Execute(null);
                    }
                }
                else if (ViewModel.FindNextCommand.CanExecute(null))
                {
                    ViewModel.FindNextCommand.Execute(null);
                }

                e.Handled = true;
                break;

            case Key.Escape:
                ViewModel.IsSearchOpen = false;
                ElementTree.Focus();
                e.Handled = true;
                break;
        }
    }

    private void OnTreePointerMoved(object? sender, PointerEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        var hoveredNode = (e.Source as Visual)?
            .GetSelfAndVisualAncestors()
            .OfType<TreeViewItem>()
            .Select(item => item.DataContext as ElementTreeNode)
            .FirstOrDefault(node => node is not null);

        if (ReferenceEquals(hoveredNode, _lastHoveredTreeNode))
        {
            return;
        }

        _lastHoveredTreeNode = hoveredNode;
        ViewModel.SetHoveredTreeNode(hoveredNode);
    }

    private void OnTreePointerExited(object? sender, PointerEventArgs e)
    {
        _lastHoveredTreeNode = null;
        ViewModel?.SetHoveredTreeNode(null);
    }

    private void OnTreeContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        e.Handled = true;
        if (ViewModel is not { } vm)
        {
            return;
        }

        var item = (e.Source as Visual)?
            .GetSelfAndVisualAncestors()
            .OfType<TreeViewItem>()
            .FirstOrDefault();
        if (item?.DataContext is not ElementTreeNode node)
        {
            return;
        }

        vm.SelectedNode = node;
        if (ElementTree.Resources.TryGetResource("ElementNodeContextFlyout", null, out var resource) &&
            resource is MenuFlyout flyout)
        {
            flyout.ShowAt(ElementTree, showAtPointer: true);
        }
    }
}