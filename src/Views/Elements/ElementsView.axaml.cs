using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ClassicDiagnostics.Avalonia.Inspection.Trees;

namespace ClassicDiagnostics.Avalonia.Views.Elements;

internal partial class ElementsView : UserControl
{
    private ElementsViewModel? _subscribedViewModel;

    public ElementsView()
    {
        InitializeComponent();
    }

    public ElementsViewModel? ViewModel => DataContext as ElementsViewModel;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SubscribeToViewModel(DataContext as ElementsViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        UnsubscribeFromViewModel();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        SubscribeToViewModel(DataContext as ElementsViewModel);
    }

    private void SubscribeToViewModel(ElementsViewModel? viewModel)
    {
        if (ReferenceEquals(_subscribedViewModel, viewModel))
        {
            return;
        }

        UnsubscribeFromViewModel();

        if (viewModel is not null)
        {
            _subscribedViewModel = viewModel;
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void UnsubscribeFromViewModel()
    {
        if (_subscribedViewModel is null)
        {
            return;
        }

        _subscribedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _subscribedViewModel = null;
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ElementsViewModel.IsSearchOpen) && ViewModel?.IsSearchOpen == true)
        {
            FocusAndSelectSearchBox();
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
            DispatcherPriority.Input);
    }

    private void OnViewKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (ViewModel.IsSearchOpen)
            {
                FocusAndSelectSearchBox();
            }
            else
            {
                ViewModel.IsSearchOpen = true;
            }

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

        ViewModel.SetHoveredTreeNode(hoveredNode);
    }

    private void OnTreePointerExited(object? sender, PointerEventArgs e)
    {
        ViewModel?.SetHoveredTreeNode(null);
    }
}