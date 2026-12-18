using Avalonia.Controls.Primitives;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Internals;

namespace ClassicDiagnostics.Avalonia.Services;

internal sealed class PopupFreezeService : ObservableObject, IDisposable
{
    private static readonly List<PopupFreezeService> ActiveServices = [];
    private static readonly HashSet<Popup> OpenPopups = [];
    private static bool s_isPopupHandlerRegistered;

    private readonly DevToolsRootRegistry _rootRegistry;
    private readonly HashSet<Popup> _frozenPopups = [];
    private bool _isFrozen;
    private bool _isDisposed;

    public PopupFreezeService(DevToolsRootRegistry rootRegistry)
    {
        _rootRegistry = rootRegistry ?? throw new ArgumentNullException(nameof(rootRegistry));

        EnsurePopupHandlerRegistered();
        ActiveServices.Add(this);
    }

    public bool IsFrozen
    {
        get => _isFrozen;
        set
        {
            if (!SetProperty(ref _isFrozen, value))
            {
                return;
            }

            if (value)
            {
                FreezeOpenHostPopups();
            }
            else
            {
                UnfreezeAllPopups();
            }

            RaisePropertyChanged(nameof(StatusLabel));
        }
    }

    public int FrozenPopupCount => _frozenPopups.Count;

    public string StatusLabel => _isFrozen
        ? _frozenPopups.Count > 0 ? $"Frozen ({_frozenPopups.Count})" : "Frozen"
        : "Normal";

    public void ToggleFreeze()
    {
        IsFrozen = !IsFrozen;
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        ActiveServices.Remove(this);
        UnfreezeAllPopups();
    }

    private void FreezeOpenHostPopups()
    {
        foreach (var popup in OpenPopups.ToArray())
        {
            if (popup.IsOpen)
            {
                TrackPopup(popup);
            }
            else
            {
                OpenPopups.Remove(popup);
            }
        }

        foreach (var popup in _rootRegistry.GetAllOpenHostPopups())
        {
            TrackPopup(popup);
        }

        RaisePropertyChanged(nameof(FrozenPopupCount));
        RaisePropertyChanged(nameof(StatusLabel));
    }

    private void UnfreezeAllPopups()
    {
        if (_frozenPopups.Count == 0)
        {
            return;
        }

        foreach (var popup in _frozenPopups)
        {
            AvaloniaInternals.DetachPopupClosing(popup, HandlePopupClosing);
        }

        _frozenPopups.Clear();
        RaisePropertyChanged(nameof(FrozenPopupCount));
        RaisePropertyChanged(nameof(StatusLabel));
    }

    private void TrackPopup(Popup popup)
    {
        if (_isDisposed || !IsFrozen || AvaloniaInternals.DoesBelongToDevTools(popup))
        {
            return;
        }

        if (_frozenPopups.Add(popup))
        {
            AvaloniaInternals.AttachPopupClosing(popup, HandlePopupClosing);
            RaisePropertyChanged(nameof(FrozenPopupCount));
            RaisePropertyChanged(nameof(StatusLabel));
        }
    }

    private void UntrackPopup(Popup popup)
    {
        if (_frozenPopups.Remove(popup))
        {
            AvaloniaInternals.DetachPopupClosing(popup, HandlePopupClosing);
            RaisePropertyChanged(nameof(FrozenPopupCount));
            RaisePropertyChanged(nameof(StatusLabel));
        }
    }

    private void HandlePopupClosing(object? sender, CancelEventArgs e)
    {
        if (IsFrozen)
        {
            e.Cancel = true;
        }
    }

    private static void EnsurePopupHandlerRegistered()
    {
        if (s_isPopupHandlerRegistered)
        {
            return;
        }

        s_isPopupHandlerRegistered = true;
        Popup.IsOpenProperty.Changed.AddClassHandler<Popup>(OnAnyPopupIsOpenChanged);
    }

    private static void OnAnyPopupIsOpenChanged(Popup popup, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.NewValue is not bool isOpen)
        {
            return;
        }

        if (isOpen)
        {
            OpenPopups.Add(popup);
        }
        else
        {
            OpenPopups.Remove(popup);
        }

        foreach (var service in ActiveServices)
        {
            if (isOpen && service.IsFrozen)
            {
                service.TrackPopup(popup);
            }
            else if (!isOpen)
            {
                service.UntrackPopup(popup);
            }
        }
    }
}