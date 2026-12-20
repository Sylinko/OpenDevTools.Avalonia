namespace OpenDevTools.Avalonia.Common;

/// <summary>
/// Base class for ViewModels with explicit view-activation and disposal scopes.
/// Subscriptions registered in <see cref="LifetimeDisposables"/> live until <see cref="Dispose"/>;
/// subscriptions registered in <see cref="OnActivated"/> are automatically disposed on deactivation or disposal.
/// </summary>
internal abstract class ActivatableViewModel : ObservableObject, IDisposable
{
    private CompositeDisposable? _activationDisposables;
    private bool _isViewActive;

    protected CompositeDisposable LifetimeDisposables { get; } = new();

    protected bool IsDisposed { get; private set; }

    public bool IsViewActive
    {
        get => _isViewActive;
        set
        {
            if (IsDisposed || !SetProperty(ref _isViewActive, value))
            {
                return;
            }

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
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;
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
