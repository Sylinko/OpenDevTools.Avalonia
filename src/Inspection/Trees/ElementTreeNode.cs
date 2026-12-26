using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia.Controls.Diagnostics;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;

namespace OpenDevTools.Avalonia.Inspection.Trees;

internal sealed class ElementTreeNode : ObservableObject, IDisposable
{
    private readonly DevToolsRootRegistry _rootRegistry;
    private readonly LiveRefreshHoldService? _refreshHold;
    private readonly ElementTreeDirtyQueue _dirtyQueue;
    private readonly bool _ownsDirtyQueue;
    private readonly ObservableCollection<ElementTreeNode> _children = [];
    private readonly CompositeDisposable _subscriptions = new();
    private readonly List<IDisposable> _popupSubscriptions = [];
    private readonly List<PopupHostAttachment> _activePopupHosts = [];
    private string? _classesText;
    private bool _isEffectivelyHidden;
    private string? _visibilityBadgeText;
    private bool _isChildrenInitialized;
    private bool _isDisposed;

    public ElementTreeNode(
        object target,
        ElementTreeNode? parent,
        ElementsTreeMode mode,
        DevToolsRootRegistry rootRegistry,
        string? badgeOverride = null,
        LiveRefreshHoldService? refreshHold = null,
        ElementTreeDirtyQueue? dirtyQueue = null)
    {
        Target = target ?? throw new ArgumentNullException(nameof(target));
        Parent = parent;
        Mode = mode;
        _rootRegistry = rootRegistry ?? throw new ArgumentNullException(nameof(rootRegistry));
        _refreshHold = refreshHold;
        if (dirtyQueue is not null)
        {
            _dirtyQueue = dirtyQueue;
            _ownsDirtyQueue = false;
        }
        else
        {
            _dirtyQueue = new ElementTreeDirtyQueue(refreshHold);
            _ownsDirtyQueue = true;
        }

        TypeName = target is Application ? "App" : target.GetType().Name;
        ElementName = (target as StyledElement)?.Name;
        IsTemplatePart = mode == ElementsTreeMode.Hybrid && target is StyledElement { TemplatedParent: not null };

        BadgeText = badgeOverride ?? ComputeBadgeText(target, parent, IsTemplatePart);

        if (target is StyledElement styledElement)
        {
            UpdateClassesText(styledElement);
            _subscriptions.Add(
                AvaloniaInternals.SubscribeClassesChanged(
                    styledElement.Classes,
                    () => _dirtyQueue.RequestClasses(this)));
        }

        if (target is Visual visual)
        {
            UpdateVisibilityState(visual);
            visual.PropertyChanged += OnVisualVisibilityPropertyChanged;
            _subscriptions.Add(Disposable.Create(() => visual.PropertyChanged -= OnVisualVisibilityPropertyChanged));
        }
    }

    internal bool IsDisposed => _isDisposed;

    internal ElementTreeDirtyQueue DirtyQueue => _dirtyQueue;

    public object Target { get; }

    public ElementTreeNode? Parent { get; }

    public ElementsTreeMode Mode { get; }

    public bool IsTemplatePart { get; }

    public string TypeName { get; }

    public string? ElementName { get; }

    public string ElementNameDisplay => string.IsNullOrEmpty(ElementName) ? string.Empty : $"#{ElementName}";

    public bool HasElementName => !string.IsNullOrEmpty(ElementName);

    public string? ClassesText
    {
        get => _classesText;
        private set
        {
            if (SetProperty(ref _classesText, value))
            {
                RaisePropertyChanged(nameof(HasClasses));
            }
        }
    }

    public bool HasClasses => !string.IsNullOrEmpty(_classesText);

    public string? BadgeText { get; }

    public bool HasBadge => !string.IsNullOrEmpty(BadgeText);

    public bool IsEffectivelyHidden => _isEffectivelyHidden;

    public string? VisibilityBadgeText => _visibilityBadgeText;

    public bool HasVisibilityBadge => !string.IsNullOrEmpty(_visibilityBadgeText);

    public FontWeight LabelFontWeight => !IsTemplatePart && Target is TopLevel or ContextMenu or IPopupHost or Application ?
        FontWeight.SemiBold :
        FontWeight.Normal;

    public double LabelOpacity => _isEffectivelyHidden ? 0.45 : (IsTemplatePart ? 0.68 : 1.0);

    public bool IsExpanded
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && value)
            {
                EnsureChildrenInitialized();
            }
        }
    }

    public bool IsSelected
    {
        get;
        set => SetProperty(ref field, value);
    }

    public ObservableCollection<ElementTreeNode> Children
    {
        get
        {
            EnsureChildrenInitialized();
            return _children;
        }
    }

    public void EnsureChildrenInitialized()
    {
        if (_isChildrenInitialized || _isDisposed)
        {
            return;
        }

        _isChildrenInitialized = true;

        if (Target is Application)
        {
            _rootRegistry.RootsChanged += OnRootsChanged;
            _subscriptions.Add(Disposable.Create(() => _rootRegistry.RootsChanged -= OnRootsChanged));
            ReconcileChildrenNow();
            return;
        }

        if (Mode is ElementsTreeMode.Logical or ElementsTreeMode.Hybrid && Target is ILogical logical)
        {
            _subscriptions.Add(
                AvaloniaInternals.SubscribeCollectionChanged(
                    logical.LogicalChildren,
                    OnChildSourceCollectionChanged));
        }

        if (Mode is ElementsTreeMode.Visual or ElementsTreeMode.Hybrid && Target is Visual visual)
        {
            _subscriptions.Add(
                AvaloniaInternals.SubscribeCollectionChanged(
                    AvaloniaInternals.GetVisualChildren(visual),
                    OnChildSourceCollectionChanged));

            SetupPopupHostTracking(visual, reconcileImmediately: false);
        }

        ReconcileChildrenNow();
    }

    public void ExpandRecursively()
    {
        IsExpanded = true;
        foreach (var child in Children)
        {
            child.ExpandRecursively();
        }
    }

    public void CollapseChildren()
    {
        if (!_isChildrenInitialized)
        {
            IsExpanded = false;
            return;
        }

        foreach (var child in _children)
        {
            child.CollapseChildren();
            child.IsExpanded = false;
        }
    }

    public string GetSearchText()
    {
        return $"{TypeName} {ElementNameDisplay} {ClassesText}";
    }

    public ElementTreeNode? FindOrExpandNodeForTarget(object target)
    {
        if (ReferenceEquals(Target, target))
        {
            return this;
        }

        if (Target is Application)
        {
            EnsureChildrenInitialized();
            var chain = BuildAncestorChain(target);
            var current = this;

            for (var i = chain.Count - 1; i >= 0; i--)
            {
                current.IsExpanded = true;
                current.EnsureChildrenInitialized();
                current._dirtyQueue.FlushReconcileForNode(current);

                var match = current.FindDirectChildByTarget(chain[i]);
                if (match is not null)
                {
                    current = match;
                }
            }

            if (ReferenceEquals(current.Target, target))
            {
                return current;
            }

            // Fallback in Logical mode when target is an internal template visual: return nearest logical node found.
            return ReferenceEquals(current, this) ? null : current;
        }

        return null;
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _dirtyQueue.Unregister(this);
        ClearPopupSubscriptions();
        _subscriptions.Dispose();

        foreach (var child in _children)
        {
            child.Dispose();
        }

        _children.Clear();
        if (_ownsDirtyQueue)
        {
            _dirtyQueue.Dispose();
        }
    }

    private ElementTreeNode? FindDirectChildByTarget(object target)
    {
        foreach (var child in _children)
        {
            if (ReferenceEquals(child.Target, target))
            {
                return child;
            }
        }

        return null;
    }

    private List<object> BuildAncestorChain(object target)
    {
        var chain = new List<object>();
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var current = (object?)target;

        while (current is not null && visited.Add(current))
        {
            if (ReferenceEquals(current, Target))
            {
                break;
            }

            chain.Add(current);

            if (Mode == ElementsTreeMode.Logical)
            {
                current = current switch
                {
                    ILogical { LogicalParent: { } logicalParent } => logicalParent,
                    PopupRoot popupRoot => popupRoot.Parent ?? AvaloniaInternals.GetPopupParentTopLevel(popupRoot),
                    Visual visual => visual.GetVisualParent(),
                    _ => null,
                };
            }
            else
            {
                current = current switch
                {
                    PopupRoot popupRoot => popupRoot.Parent ?? AvaloniaInternals.GetPopupParentTopLevel(popupRoot),
                    Visual visual => visual.GetVisualParent() ?? (visual as ILogical).LogicalParent,
                    ILogical logical => logical.LogicalParent,
                    _ => null,
                };
            }
        }

        return chain;
    }

    private void OnRootsChanged(object? sender, EventArgs e)
    {
        _dirtyQueue.RequestReconcile(this);
    }

    private void OnChildSourceCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _dirtyQueue.RequestReconcile(this);
    }

    internal void RefreshClassesNow()
    {
        if (!_isDisposed && Target is StyledElement styledElement)
        {
            UpdateClassesText(styledElement);
        }
    }

    internal void ReconcileChildrenNow()
    {
        if (_isDisposed || !_isChildrenInitialized)
        {
            return;
        }

        var desired = CollectDesiredChildren();
        var existingByTarget = new Dictionary<object, ElementTreeNode>(ReferenceEqualityComparer.Instance);
        foreach (var child in _children)
        {
            existingByTarget[child.Target] = child;
        }

        var desiredSet = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var childSpec in desired)
        {
            desiredSet.Add(childSpec.Target);
        }

        for (var i = _children.Count - 1; i >= 0; i--)
        {
            if (!desiredSet.Contains(_children[i].Target))
            {
                var removed = _children[i];
                _children.RemoveAt(i);
                removed.Dispose();
            }
        }

        for (var targetIndex = 0; targetIndex < desired.Count; targetIndex++)
        {
            var spec = desired[targetIndex];
            if (targetIndex < _children.Count && ReferenceEquals(_children[targetIndex].Target, spec.Target))
            {
                continue;
            }

            if (existingByTarget.TryGetValue(spec.Target, out var existing))
            {
                var currentIndex = _children.IndexOf(existing);
                if (currentIndex >= 0)
                {
                    _children.Move(currentIndex, targetIndex);
                    continue;
                }
            }

            var created = new ElementTreeNode(spec.Target, this, Mode, _rootRegistry, spec.Badge, _refreshHold, _dirtyQueue);
            _children.Insert(targetIndex, created);
        }
    }

    private List<ChildSpec> CollectDesiredChildren()
    {
        var desired = new List<ChildSpec>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);

        void TryAdd(object? candidate, string? badge = null)
        {
            if (candidate is null ||
                candidate is BoxModelAdorner ||
                AvaloniaInternals.DoesBelongToDevTools(candidate) ||
                !seen.Add(candidate))
            {
                return;
            }

            desired.Add(new ChildSpec(candidate, badge));
        }

        if (Target is Application)
        {
            foreach (var topLevel in _rootRegistry.HostTopLevels)
            {
                TryAdd(topLevel, topLevel is PopupRoot ? "popup" : "window");
            }

            return desired;
        }

        if (Mode == ElementsTreeMode.Logical)
        {
            if (Target is ILogical logical)
            {
                foreach (var child in logical.LogicalChildren)
                {
                    TryAdd(child);
                }
            }

            return desired;
        }

        if (Target is Visual visual)
        {
            foreach (var child in AvaloniaInternals.GetVisualChildren(visual))
            {
                TryAdd(child);
            }
        }

        if (Mode == ElementsTreeMode.Hybrid && Target is ILogical hybridLogical)
        {
            foreach (var child in hybridLogical.LogicalChildren)
            {
                TryAdd(child);
            }
        }

        foreach (var host in _activePopupHosts)
        {
            TryAdd(host.Root, host.Badge);
        }

        return desired;
    }

    private void SetupPopupHostTracking(Visual visual, bool reconcileImmediately = true)
    {
        void RefreshHostedPopups(bool reconcile = true)
        {
            ClearPopupSubscriptions();
            _activePopupHosts.Clear();

            if (visual is Popup popup)
            {
                SubscribeProvider(popup, "popup");
            }
            else if (visual is Control control)
            {
                TrackPopupProperty(control, Control.ContextMenuProperty, "context-menu", isContextMenu: true);
                TrackPopupProperty(control, Control.ContextFlyoutProperty, "flyout", isContextMenu: false);
                TrackPopupProperty(control, FlyoutBase.AttachedFlyoutProperty, "flyout", isContextMenu: false);
                TrackPopupProperty(control, ToolTipDiagnostics.ToolTipProperty, "tooltip", isContextMenu: false);
                TrackPopupProperty(control, Button.FlyoutProperty, "flyout", isContextMenu: false);
            }

            if (reconcile)
            {
                _dirtyQueue.RequestReconcile(this);
            }
        }

        void TrackPopupProperty<T>(Control control, AvaloniaProperty<T> property, string badge, bool isContextMenu)
        {
            var value = control.GetValue(property);
            if (isContextMenu && value is ContextMenu contextMenu)
            {
                _activePopupHosts.Add(new PopupHostAttachment(contextMenu, badge));
            }
            else if (value is IPopupHostProvider provider)
            {
                SubscribeProvider(provider, badge);
            }
        }

        void SubscribeProvider(IPopupHostProvider provider, string badge)
        {
            if (provider.PopupHost is Control hostControl)
            {
                _activePopupHosts.Add(new PopupHostAttachment(hostControl, badge));
            }

            void OnHostChanged(IPopupHost? _)
            {
                RefreshHostedPopups();
            }

            provider.PopupHostChanged += OnHostChanged;
            _popupSubscriptions.Add(Disposable.Create(() => provider.PopupHostChanged -= OnHostChanged));
        }

        if (visual is Control hostOwner)
        {
            void OnOwnerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
            {
                if (e.Property == Control.ContextMenuProperty ||
                    e.Property == Control.ContextFlyoutProperty ||
                    e.Property == FlyoutBase.AttachedFlyoutProperty ||
                    e.Property == ToolTipDiagnostics.ToolTipProperty ||
                    e.Property == Button.FlyoutProperty)
                {
                    RefreshHostedPopups();
                }
            }

            hostOwner.PropertyChanged += OnOwnerPropertyChanged;
            _subscriptions.Add(Disposable.Create(() => hostOwner.PropertyChanged -= OnOwnerPropertyChanged));
        }

        RefreshHostedPopups(reconcile: reconcileImmediately);
    }

    private void ClearPopupSubscriptions()
    {
        foreach (var subscription in _popupSubscriptions)
        {
            subscription.Dispose();
        }

        _popupSubscriptions.Clear();
    }

    private void UpdateClassesText(StyledElement element)
    {
        var nonPseudo = new List<string>();
        foreach (var className in element.Classes)
        {
            if (!className.StartsWith(':'))
            {
                nonPseudo.Add($".{className}");
            }
        }

        ClassesText = nonPseudo.Count > 0 ? string.Concat(nonPseudo) : null;
    }

    private void OnVisualVisibilityPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (!_isDisposed &&
            sender is Visual visual &&
            (e.Property == Visual.IsVisibleProperty || e.Property == Visual.OpacityProperty))
        {
            UpdateVisibilityState(visual);
        }
    }

    private void UpdateVisibilityState(Visual visual)
    {
        var nextHidden = !visual.IsVisible || visual.Opacity <= 0.001;
        var nextBadge = !visual.IsVisible
            ? "hidden"
            : visual.Opacity <= 0.001
                ? "opacity:0"
                : null;

        if (nextHidden == _isEffectivelyHidden && string.Equals(nextBadge, _visibilityBadgeText, StringComparison.Ordinal))
        {
            return;
        }

        _isEffectivelyHidden = nextHidden;
        _visibilityBadgeText = nextBadge;
        RaisePropertyChanged(nameof(IsEffectivelyHidden));
        RaisePropertyChanged(nameof(VisibilityBadgeText));
        RaisePropertyChanged(nameof(HasVisibilityBadge));
        RaisePropertyChanged(nameof(LabelOpacity));
    }

    private static string? ComputeBadgeText(object target, ElementTreeNode? parent, bool isTemplatePart)
    {
        if (target is PopupRoot)
        {
            return "popup";
        }

        if (target is TopLevel)
        {
            return "window";
        }

        if (isTemplatePart && parent is not { IsTemplatePart: true })
        {
            return "template";
        }

        return target is ScrollViewer ? "scroll" : null;
    }

    private readonly record struct ChildSpec(object Target, string? Badge);

    private readonly record struct PopupHostAttachment(object Root, string Badge);
}