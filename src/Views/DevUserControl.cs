namespace OpenDevTools.Avalonia.Views;

/// <summary>
/// Base class for DevTools views that need lifecycle-safe subscriptions to a strongly typed ViewModel.
/// Subscriptions are active only while attached to the visual tree and matching the current ViewModel.
/// </summary>
internal abstract class DevUserControl<TViewModel> : UserControl where TViewModel : class
{
    // Intentionally per closed TViewModel so each concrete non-generic subclass inherits a strongly typed
    // ViewModelProperty; XAML only references the non-generic subclasses, never DevUserControl<TViewModel>.
    // ReSharper disable once StaticMemberInGenericType
#pragma warning disable AVP1002
    public static readonly DirectProperty<DevUserControl<TViewModel>, TViewModel?> ViewModelProperty =
        AvaloniaProperty.RegisterDirect<DevUserControl<TViewModel>, TViewModel?>(
            nameof(ViewModel),
            static o => o.ViewModel,
            static (o, v) => o.ViewModel = v);
#pragma warning restore AVP1002

    private bool _hasExplicitViewModel;
    private TViewModel? _explicitViewModel;
    private TViewModel? _effectiveViewModel;
    private TViewModel? _subscribedViewModel;
    private CompositeDisposable? _viewModelSubscriptions;
    private StyledElement? _boundContentRoot;

    public TViewModel? ViewModel
    {
        get => _effectiveViewModel;
        set
        {
            _hasExplicitViewModel = true;
            _explicitViewModel = value;
            UpdateEffectiveViewModel();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachViewModel(_effectiveViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DetachViewModel();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ContentProperty)
        {
            SyncContentDataContext();
        }
        else if (change.Property == DataContextProperty && !_hasExplicitViewModel)
        {
            UpdateEffectiveViewModel();
        }
    }

    protected virtual void OnViewModelAttached(TViewModel viewModel, CompositeDisposable subscriptions)
    {
    }

    protected virtual void OnViewModelDetached(TViewModel viewModel)
    {
    }

    private void UpdateEffectiveViewModel()
    {
        var next = _hasExplicitViewModel ? _explicitViewModel : DataContext as TViewModel;
        if (ReferenceEquals(_effectiveViewModel, next))
        {
            SyncContentDataContext();
            return;
        }

        var previous = _effectiveViewModel;
        _effectiveViewModel = next;
        SyncContentDataContext();
        RaisePropertyChanged(ViewModelProperty, previous, next);

        if (this.IsAttachedToVisualTree())
        {
            AttachViewModel(_effectiveViewModel);
        }
        else
        {
            DetachViewModel();
        }
    }

    private void SyncContentDataContext()
    {
        var contentRoot = Content as StyledElement;
        if (_boundContentRoot is not null && !ReferenceEquals(_boundContentRoot, contentRoot))
        {
            _boundContentRoot.ClearValue(DataContextProperty);
            _boundContentRoot = null;
        }

        if (contentRoot is null)
        {
            return;
        }

        _boundContentRoot = contentRoot;
        if (!contentRoot.IsSet(DataContextProperty) || !ReferenceEquals(contentRoot.DataContext, _effectiveViewModel))
        {
            contentRoot.DataContext = _effectiveViewModel;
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
