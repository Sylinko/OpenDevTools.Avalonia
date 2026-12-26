using Avalonia.Controls.Primitives;
using OpenDevTools.Avalonia.Internals;

namespace OpenDevTools.Avalonia.Services;

internal sealed class PopupFreezeService : ObservableObject, IDisposable
{
    private static readonly List<PopupFreezeService> ActiveServices = [];
    private static readonly List<WeakReference<Popup>> OpenPopups = [];
    private static bool s_isPopupHandlerRegistered;

    private readonly DevToolsRootRegistry _rootRegistry;
    private readonly Dictionary<Popup, TopLevel?> _frozenPopups = [];
    private readonly Dictionary<TopLevel, int> _ownerSubscriptions = [];
    private readonly HashSet<TopLevel> _trackedRegistryOwners = [];
    private bool _isFrozen;
    private bool _isDisposed;

    public PopupFreezeService(DevToolsRootRegistry rootRegistry)
    {
        _rootRegistry = rootRegistry ?? throw new ArgumentNullException(nameof(rootRegistry));

        EnsurePopupHandlerRegistered();
        ActiveServices.Add(this);
        _rootRegistry.RootsChanged += OnRootsChanged;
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
        _rootRegistry.RootsChanged -= OnRootsChanged;
        ActiveServices.Remove(this);
        if (ActiveServices.Count == 0)
        {
            OpenPopups.Clear();
        }

        UnfreezeAllPopups();
    }

    private void FreezeOpenHostPopups()
    {
        for (var i = OpenPopups.Count - 1; i >= 0; i--)
        {
            if (!OpenPopups[i].TryGetTarget(out var popup) || !popup.IsOpen)
            {
                OpenPopups.RemoveAt(i);
                continue;
            }

            TrackPopup(popup);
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
        if (_frozenPopups.Count == 0 && _ownerSubscriptions.Count == 0)
        {
            return;
        }

        foreach (var popup in _frozenPopups.Keys)
        {
            AvaloniaInternals.DetachPopupClosing(popup, HandlePopupClosing);
            popup.DetachedFromVisualTree -= OnPopupDetachedFromVisualTree;
        }

        foreach (var owner in _ownerSubscriptions.Keys)
        {
            owner.Closed -= OnOwnerTopLevelClosed;
        }

        _frozenPopups.Clear();
        _ownerSubscriptions.Clear();
        _trackedRegistryOwners.Clear();
        RaisePropertyChanged(nameof(FrozenPopupCount));
        RaisePropertyChanged(nameof(StatusLabel));
    }

    private void TrackPopup(Popup popup)
    {
        if (_isDisposed || !IsFrozen || AvaloniaInternals.DoesBelongToDevTools(popup))
        {
            return;
        }

        if (_frozenPopups.ContainsKey(popup))
        {
            return;
        }

        var owner = ResolvePopupOwnerTopLevel(popup);
        _frozenPopups[popup] = owner;
        AvaloniaInternals.AttachPopupClosing(popup, HandlePopupClosing);
        popup.DetachedFromVisualTree += OnPopupDetachedFromVisualTree;

        if (owner is not null)
        {
            if (_ownerSubscriptions.TryGetValue(owner, out var count))
            {
                _ownerSubscriptions[owner] = count + 1;
            }
            else
            {
                _ownerSubscriptions[owner] = 1;
                owner.Closed += OnOwnerTopLevelClosed;
            }

            if (_rootRegistry.HostTopLevels.Contains(owner))
            {
                _trackedRegistryOwners.Add(owner);
            }
        }

        RaisePropertyChanged(nameof(FrozenPopupCount));
        RaisePropertyChanged(nameof(StatusLabel));
    }

    private void UntrackPopup(Popup popup)
    {
        if (!_frozenPopups.Remove(popup, out var owner))
        {
            return;
        }

        AvaloniaInternals.DetachPopupClosing(popup, HandlePopupClosing);
        popup.DetachedFromVisualTree -= OnPopupDetachedFromVisualTree;

        if (owner is not null && _ownerSubscriptions.TryGetValue(owner, out var count))
        {
            if (count <= 1)
            {
                _ownerSubscriptions.Remove(owner);
                _trackedRegistryOwners.Remove(owner);
                owner.Closed -= OnOwnerTopLevelClosed;
            }
            else
            {
                _ownerSubscriptions[owner] = count - 1;
            }
        }

        RaisePropertyChanged(nameof(FrozenPopupCount));
        RaisePropertyChanged(nameof(StatusLabel));
    }

    private void HandlePopupClosing(object? sender, CancelEventArgs e)
    {
        if (!IsFrozen || _isDisposed || sender is not Popup popup)
        {
            return;
        }

        if (!_frozenPopups.TryGetValue(popup, out var owner))
        {
            return;
        }

        if (owner is not null &&
            (owner.PlatformImpl is null ||
             (_trackedRegistryOwners.Contains(owner) && !_rootRegistry.HostTopLevels.Contains(owner))))
        {
            UntrackPopup(popup);
            return;
        }

        e.Cancel = true;
    }

    private void OnRootsChanged(object? sender, EventArgs e)
    {
        if (_isDisposed || _frozenPopups.Count == 0)
        {
            return;
        }

        List<Popup>? stalePopups = null;
        foreach (var (popup, owner) in _frozenPopups)
        {
            if (!popup.IsOpen ||
                (owner is not null &&
                 (owner.PlatformImpl is null ||
                  (_trackedRegistryOwners.Contains(owner) && !_rootRegistry.HostTopLevels.Contains(owner)))))
            {
                stalePopups ??= [];
                stalePopups.Add(popup);
            }
        }

        if (stalePopups is null)
        {
            return;
        }

        foreach (var popup in stalePopups)
        {
            UntrackPopup(popup);
        }
    }

    private void OnOwnerTopLevelClosed(object? sender, EventArgs e)
    {
        if (_isDisposed || sender is not TopLevel closedOwner || _frozenPopups.Count == 0)
        {
            return;
        }

        List<Popup>? ownedPopups = null;
        foreach (var (popup, owner) in _frozenPopups)
        {
            if (ReferenceEquals(owner, closedOwner))
            {
                ownedPopups ??= [];
                ownedPopups.Add(popup);
            }
        }

        if (ownedPopups is null)
        {
            return;
        }

        foreach (var popup in ownedPopups)
        {
            UntrackPopup(popup);
        }
    }

    private void OnPopupDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Popup popup)
        {
            UntrackPopup(popup);
        }
    }

    private static TopLevel? ResolvePopupOwnerTopLevel(Popup popup)
    {
        if (TopLevel.GetTopLevel(popup) is { } topLevel)
        {
            return topLevel;
        }

        return AvaloniaInternals.GetPopupHost(popup) is PopupRoot popupRoot
            ? AvaloniaInternals.GetPopupParentTopLevel(popupRoot)
            : null;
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

        if (ActiveServices.Count == 0)
        {
            OpenPopups.Clear();
            return;
        }

        if (isOpen)
        {
            if (!AvaloniaInternals.DoesBelongToDevTools(popup))
            {
                AddOpenPopupWeak(popup);
            }
        }
        else
        {
            RemoveOpenPopupWeak(popup);
        }

        foreach (var service in ActiveServices.ToArray())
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

    private static void AddOpenPopupWeak(Popup popup)
    {
        for (var i = OpenPopups.Count - 1; i >= 0; i--)
        {
            if (!OpenPopups[i].TryGetTarget(out var existing) || !existing.IsOpen)
            {
                OpenPopups.RemoveAt(i);
                continue;
            }

            if (ReferenceEquals(existing, popup))
            {
                return;
            }
        }

        OpenPopups.Add(new WeakReference<Popup>(popup));
    }

    private static void RemoveOpenPopupWeak(Popup popup)
    {
        for (var i = OpenPopups.Count - 1; i >= 0; i--)
        {
            if (!OpenPopups[i].TryGetTarget(out var existing) || !existing.IsOpen || ReferenceEquals(existing, popup))
            {
                OpenPopups.RemoveAt(i);
            }
        }
    }
}