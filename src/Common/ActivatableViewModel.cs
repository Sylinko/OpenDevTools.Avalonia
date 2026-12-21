namespace OpenDevTools.Avalonia.Common;

/// <summary>
/// Base class for ViewModels with explicit view-activation and disposal scopes.
/// Subscriptions registered in <see cref="LifetimeDisposables"/> live until <see cref="Dispose"/>;
/// subscriptions registered in <see cref="OnActivated"/> are automatically disposed on deactivation or disposal.
/// </summary>
internal abstract class ActivatableViewModel : ObservableObject, IDisposable
{
    private CompositeDisposable? _activationDisposables;
    private volatile bool _isViewActive;
    private volatile bool _isDisposed;

    protected CompositeDisposable LifetimeDisposables { get; } = new();

    protected bool IsDisposed => _isDisposed;

    public bool IsViewActive
    {
        get => _isViewActive;
        set
        {
            if (_isDisposed || _isViewActive == value)
            {
                return;
            }

            _isViewActive = value;
            RaisePropertyChanged();

            if (value)
            {
                var scope = new CompositeDisposable();
                _activationDisposables = scope;
                OnActivated(scope);
            }
            else
            {
                DeactivateCore();
            }
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        if (_isViewActive)
        {
            _isViewActive = false;
            DeactivateCore();
        }

        OnDisposing();
        LifetimeDisposables.Dispose();
    }

    protected virtual void OnActivated(CompositeDisposable activeDisposables)
    {
    }

    protected virtual void OnDeactivated()
    {
    }

    protected virtual void OnDisposing()
    {
    }

    private void DeactivateCore()
    {
        var scope = _activationDisposables;
        _activationDisposables = null;
        scope?.Dispose();
        OnDeactivated();
    }
}
