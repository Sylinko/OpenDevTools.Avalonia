using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Common;

namespace OpenDevTools.Avalonia.Views;

/// <summary>
/// Base class for DevTools views that need lifecycle-safe subscriptions to a strongly typed ViewModel.
/// Subscriptions are active only while attached to the visual tree and matching the current DataContext.
/// </summary>
internal abstract class DevUserControl<TViewModel> : UserControl where TViewModel : class
{
    public TViewModel? ViewModel => DataContext as TViewModel;

    protected virtual DirectPropertyBase<TViewModel?>? ViewModelPropertyCore => null;

    private TViewModel? _subscribedViewModel;
    private CompositeDisposable? _viewModelSubscriptions;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachViewModel(ViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DetachViewModel();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == DataContextProperty)
        {
            OnDataContextChangedCore(change);
        }
    }

    protected virtual void OnViewModelAttached(TViewModel viewModel, CompositeDisposable subscriptions)
    {
    }

    protected virtual void OnViewModelDetached(TViewModel viewModel)
    {
    }

    private void OnDataContextChangedCore(AvaloniaPropertyChangedEventArgs e)
    {
        if (this.IsAttachedToVisualTree())
        {
            AttachViewModel(ViewModel);
        }
        else
        {
            DetachViewModel();
        }

        if (ViewModelPropertyCore is { } viewModelProperty)
        {
            RaisePropertyChanged(viewModelProperty, oldValue: e.OldValue as TViewModel, newValue: e.NewValue as TViewModel);
        }
    }

    private void AttachViewModel(TViewModel? viewModel)
    {
        if (ReferenceEquals(_subscribedViewModel, viewModel))
        {
            return;
        }

        DetachViewModel();

        if (viewModel is null)
        {
            return;
        }

        var subscriptions = new CompositeDisposable();
        _subscribedViewModel = viewModel;
        _viewModelSubscriptions = subscriptions;
        OnViewModelAttached(viewModel, subscriptions);
    }

    private void DetachViewModel()
    {
        var viewModel = _subscribedViewModel;
        var subscriptions = _viewModelSubscriptions;
        _subscribedViewModel = null;
        _viewModelSubscriptions = null;

        subscriptions?.Dispose();

        if (viewModel is not null)
        {
            OnViewModelDetached(viewModel);
        }
    }
}
