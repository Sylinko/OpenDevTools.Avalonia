using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Diagnostics;
using Avalonia.Controls.Primitives;
using OpenDevTools.Avalonia.Internals;

namespace OpenDevTools.Avalonia.Services;

internal sealed class DevToolsRootRegistry : ObservableObject, IDisposable
{
    private static readonly List<DevToolsRootRegistry> ActiveRegistries = [];
    private static bool s_areWindowHandlersRegistered;

    private readonly Application _application;
    private readonly List<TopLevel> _hostTopLevels = [];
    private readonly HashSet<Window> _trackedWindows = [];
    private Control? _watchedSingleViewMainView;
    private bool _isDisposed;

    public DevToolsRootRegistry(Application application)
    {
        _application = application ?? throw new ArgumentNullException(nameof(application));

        EnsureWindowHandlersRegistered();
        ActiveRegistries.Add(this);
        SyncSingleViewWatcher();
        RefreshHostTopLevels();
    }

    public IReadOnlyList<TopLevel> HostTopLevels => _hostTopLevels;

    public int HostTopLevelCount => _hostTopLevels.Count;

    public event EventHandler? RootsChanged;

    public void RefreshHostTopLevels()
    {
        if (_isDisposed)
        {
            return;
        }

        SyncSingleViewWatcher();
        var updated = CollectHostTopLevels();
        if (AreSameTopLevelSequence(_hostTopLevels, updated))
        {
            return;
        }

        _hostTopLevels.Clear();
        _hostTopLevels.AddRange(updated);
        RaisePropertyChanged(nameof(HostTopLevels));
        RaisePropertyChanged(nameof(HostTopLevelCount));
        RootsChanged?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<Popup> GetAllOpenHostPopups()
    {
        var popups = new HashSet<Popup>();
        var result = new List<Popup>();

        foreach (var topLevel in _hostTopLevels)
        {
            CollectOpenPopups(topLevel, popups, result);
        }

        return result;
    }

    public IReadOnlyList<PopupRoot> GetActivePopupRoots()
    {
        var popupRoots = new List<PopupRoot>();
        var seen = new HashSet<PopupRoot>();

        foreach (var popup in GetAllOpenHostPopups())
        {
            if (AvaloniaInternals.GetPopupHost(popup) is PopupRoot popupRoot && seen.Add(popupRoot))
            {
                popupRoots.Add(popupRoot);
            }
        }

        return popupRoots;
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        DetachSingleViewWatcher();
        ActiveRegistries.Remove(this);
        _trackedWindows.Clear();
        _hostTopLevels.Clear();
    }

    private void SyncSingleViewWatcher()
    {
        var currentMainView = _application.ApplicationLifetime is ISingleViewApplicationLifetime singleView
            ? singleView.MainView
            : null;
        if (ReferenceEquals(_watchedSingleViewMainView, currentMainView))
        {
            return;
        }

        DetachSingleViewWatcher();
        if (currentMainView is not null)
        {
            _watchedSingleViewMainView = currentMainView;
            currentMainView.AttachedToVisualTree += OnSingleViewAttachmentChanged;
            currentMainView.DetachedFromVisualTree += OnSingleViewAttachmentChanged;
        }
    }

    private void DetachSingleViewWatcher()
    {
        if (_watchedSingleViewMainView is null)
        {
            return;
        }

        _watchedSingleViewMainView.AttachedToVisualTree -= OnSingleViewAttachmentChanged;
        _watchedSingleViewMainView.DetachedFromVisualTree -= OnSingleViewAttachmentChanged;
        _watchedSingleViewMainView = null;
    }

    private void OnSingleViewAttachmentChanged(object? sender, VisualTreeAttachmentEventArgs e)
    {
        RefreshHostTopLevels();
    }

    private List<TopLevel> CollectHostTopLevels()
    {
        var list = new List<TopLevel>();
        var seen = new HashSet<TopLevel>();

        void AddTopLevel(TopLevel? topLevel)
        {
            if (topLevel is not null && topLevel is not IDevToolsRoot && seen.Add(topLevel))
            {
                list.Add(topLevel);
            }
        }

        switch (_application.ApplicationLifetime)
        {
            case IClassicDesktopStyleApplicationLifetime desktop:
                foreach (var window in desktop.Windows)
                {
                    AddTopLevel(window);
                }

                break;

            case ISingleViewApplicationLifetime singleView:
                AddTopLevel(AvaloniaInternals.GetSingleViewTopLevel(singleView));
                break;
        }

        foreach (var trackedWindow in _trackedWindows)
        {
            AddTopLevel(trackedWindow);
        }

        return list;
    }

    private static void CollectOpenPopups(TopLevel root, HashSet<Popup> seen, List<Popup> result)
    {
        var queue = new Queue<Visual>();
        var visitedRoots = new HashSet<Visual> { root };
        queue.Enqueue(root);

        void TryAddPopup(Popup? popup)
        {
            if (popup is { IsOpen: true } &&
                !AvaloniaInternals.DoesBelongToDevTools(popup) &&
                seen.Add(popup))
            {
                result.Add(popup);
                if (AvaloniaInternals.GetPopupHost(popup) is PopupRoot nestedRoot && visitedRoots.Add(nestedRoot))
                {
                    queue.Enqueue(nestedRoot);
                }
            }
        }

        void ProcessProvider<T>(Control control, AvaloniaProperty<T> property)
        {
            if (control.GetValue(property) is IPopupHostProvider { PopupHost: Visual { Parent: Popup popup } })
            {
                TryAddPopup(popup);
            }
        }

        while (queue.Count > 0)
        {
            var currentRoot = queue.Dequeue();
            foreach (var control in currentRoot.GetSelfAndVisualDescendants().OfType<Control>())
            {
                if (control is Popup popup)
                {
                    TryAddPopup(popup);
                }

                ProcessProvider(control, Popup.ChildProperty);
                ProcessProvider(control, Control.ContextFlyoutProperty);
                ProcessProvider(control, Control.ContextMenuProperty);
                ProcessProvider(control, FlyoutBase.AttachedFlyoutProperty);
                ProcessProvider(control, ToolTipDiagnostics.ToolTipProperty);
                ProcessProvider(control, Button.FlyoutProperty);
            }
        }
    }

    private static bool AreSameTopLevelSequence(List<TopLevel> current, List<TopLevel> next)
    {
        if (current.Count != next.Count)
        {
            return false;
        }

        for (var i = 0; i < current.Count; i++)
        {
            if (!ReferenceEquals(current[i], next[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static void EnsureWindowHandlersRegistered()
    {
        if (s_areWindowHandlersRegistered)
        {
            return;
        }

        s_areWindowHandlersRegistered = true;
        Window.WindowOpenedEvent.AddClassHandler<Window>(OnAnyWindowOpened);
        Window.WindowClosedEvent.AddClassHandler<Window>(OnAnyWindowClosed);
    }

    private static void OnAnyWindowOpened(Window window, EventArgs _)
    {
        if (window is IDevToolsRoot)
        {
            return;
        }

        foreach (var activeRegistry in ActiveRegistries.ToArray())
        {
            if (activeRegistry._isDisposed)
            {
                continue;
            }

            activeRegistry._trackedWindows.Add(window);
            activeRegistry.RefreshHostTopLevels();
        }
    }

    private static void OnAnyWindowClosed(Window window, EventArgs _)
    {
        if (window is IDevToolsRoot)
        {
            return;
        }

        foreach (var activeRegistry in ActiveRegistries.ToArray())
        {
            if (activeRegistry._isDisposed)
            {
                continue;
            }

            activeRegistry._trackedWindows.Remove(window);
            activeRegistry.RefreshHostTopLevels();
        }
    }
}