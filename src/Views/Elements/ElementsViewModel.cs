using System.Collections.ObjectModel;
using Avalonia.Controls.Diagnostics;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.LogicalTree;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Resources;
using OpenDevTools.Avalonia.Inspection.Styles;
using OpenDevTools.Avalonia.Inspection.Trees;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Screenshots;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Views.Elements;

internal enum ElementsDetailsTab
{
    Properties,
    Layout,
    Styles,
    Resources,
    Events,
}

internal sealed class ElementsViewModel : ActivatableViewModel
{
    private const int MaxSearchMatches = 1000;
    private const int MaxSearchTextPreviewLength = 120;

    private readonly DevToolsSession _session;
    private readonly Action<object>? _openInGlobalEventsAction;
    private readonly Func<IClipboard?>? _clipboardProvider;
    private readonly BoxModelAdorner _treeHoverAdorner = new();
    private readonly List<object> _searchMatches = [];
    private int _searchMatchIndex = -1;
    private bool _searchMatchesCapped;
    private ElementsTreeMode _treeMode;
    private ElementsDetailsTab _selectedDetailsTab;
    private PropertiesExplorerMode _preferredPropertiesMode;
    private ElementTreeNode? _rootNode;
    private ElementTreeNode? _selectedNode;
    private ElementLayoutViewModel? _currentLayout;
    private string _findStatusText = string.Empty;
    private bool _isSyncingSelection;
    private bool _isSyncingSettings;
    private bool _isValueFramesFrozen;
    private SourceLocation? _selectedSourceLocation;
    private PropertyPaneFilterState _savedPropertyFilterState = PropertyPaneFilterState.Default;
    private StylesFilterState _savedStylesFilterState = StylesFilterState.Default;
    private ElementResourcesFilterState _savedResourcesFilterState = ElementResourcesFilterState.Default;
    private ElementEventsFilterState _savedElementEventsFilterState = ElementEventsFilterState.Default;

    public ElementsViewModel(
        DevToolsSession session,
        Action<object>? openInGlobalEvents = null,
        Func<IClipboard?>? clipboardProvider = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _openInGlobalEventsAction = openInGlobalEvents;
        _clipboardProvider = clipboardProvider;

        _treeMode = _session.Settings.PreferredTreeMode;
        _preferredPropertiesMode = _session.Settings.PreferredPropertiesMode;

        TreeFilter = new FilterMatcher();
        TreeFilter.FilterChanged += OnTreeFilterChanged;
        LifetimeDisposables.Add(Disposable.Create(() => TreeFilter.FilterChanged -= OnTreeFilterChanged));

        SelectTreeModeCommand = new RelayCommand<ElementsTreeMode>(SetTreeMode);
        SelectDetailsTabCommand = new RelayCommand<ElementsDetailsTab>(tab => SelectedDetailsTab = tab);
        ToggleSearchCommand = new RelayCommand(ToggleSearch);
        FindNextCommand = new RelayCommand(() => StepSearchMatch(1), () => _searchMatches.Count > 0);
        FindPreviousCommand = new RelayCommand(() => StepSearchMatch(-1), () => _searchMatches.Count > 0);
        CopySelectorCommand = new RelayCommand(CopySelector, () => SelectedNode is not null);
        CopyIssueBundleForAiCommand = new RelayCommand(CopyIssueBundleForAi, () => SelectedNode is not null);
        CopyElementSnapshotForAiCommand = new RelayCommand(CopyElementSnapshotForAi, () => SelectedNode is not null);
        CopySubtreeForAiCommand = new RelayCommand(CopySubtreeForAi, () => SelectedNode is not null);
        CopyBindingErrorsForAiCommand = new RelayCommand(CopyBindingErrorsForAi, () => SelectedNode is not null);
        CopyScreenshotPngCommand = new RelayCommand(CopyScreenshotPng, () => SelectedNode?.Target is Control);
        CopyBundleAndSaveScreenshotCommand = new RelayCommand(CopyBundleAndSaveScreenshot, () => SelectedNode?.Target is Control);
        ExpandRecursivelyCommand = new RelayCommand(() => SelectedNode?.ExpandRecursively(), () => SelectedNode is not null);
        CollapseChildrenCommand = new RelayCommand(() => SelectedNode?.CollapseChildren(), () => SelectedNode is not null);
        CaptureNodeScreenshotCommand = new RelayCommand(CaptureScreenshot, () => SelectedNode?.Target is Control);
        BringIntoViewCommand = new RelayCommand(() => (SelectedNode?.Target as Control)?.BringIntoView(), () => SelectedNode?.Target is Control);
        FocusNodeCommand = new RelayCommand(() => (SelectedNode?.Target as IInputElement)?.Focus(), () => SelectedNode?.Target is IInputElement);
        GoToSourceCommand = new RelayCommand(GoToSource, () => CanGoToSource);
        CopySourcePathCommand = new RelayCommand(CopySourcePath, () => _selectedSourceLocation is not null);

        AiCopyFeedback = new CopyFeedbackState("Copy");
        LifetimeDisposables.Add(AiCopyFeedback);
        DetailsAiActions =
        [
            new AiCopyMenuAction("Copy Screenshot", DevIconKind.Camera, CopyScreenshotPng, () => SelectedNode?.Target is Control, Hint: "PNG"),
            new AiCopyMenuAction("Copy Diagnosis + Save PNG", DevIconKind.Camera, CopyBundleAndSaveScreenshot, () => SelectedNode?.Target is Control, Hint: "MD+PNG"),
            new AiCopyMenuAction("Copy Runtime Subtree", DevIconKind.HybridTree, CopySubtreeForAi, () => SelectedNode is not null, IsSeparatorBefore: true, Hint: "Tree"),
        ];

        _session.PickerService.VisualSelected += OnPickerVisualSelected;
        _session.PickerService.ValueFramesFreezeRequested += OnValueFramesFreezeRequested;
        LifetimeDisposables.Add(Disposable.Create(() => _session.PickerService.VisualSelected -= OnPickerVisualSelected));
        LifetimeDisposables.Add(Disposable.Create(() => _session.PickerService.ValueFramesFreezeRequested -= OnValueFramesFreezeRequested));
        LifetimeDisposables.SubscribePropertyChanged(_session.Settings, OnSettingsPropertyChanged);

        RebuildTree();

        if (_session.PickerService.SelectedVisual is { } existingVisual)
        {
            SelectTarget(existingVisual);
        }
        else if (_session.RootRegistry.HostTopLevels.Count > 0)
        {
            SelectTarget(_session.RootRegistry.HostTopLevels[0]);
        }

        IsViewActive = true;
    }

    public ObservableCollection<ElementTreeNode> RootNodes { get; } = [];

    public ObservableCollection<BreadcrumbSegment> Breadcrumbs { get; } = [];

    public FilterMatcher TreeFilter { get; }

    public ElementsTreeMode TreeMode
    {
        get => _treeMode;
        set => SetTreeMode(value);
    }

    public bool IsLogicalMode => _treeMode == ElementsTreeMode.Logical;

    public bool IsVisualMode => _treeMode == ElementsTreeMode.Visual;

    public bool IsHybridMode => _treeMode == ElementsTreeMode.Hybrid;

    public string TreeTitle => _treeMode switch
    {
        ElementsTreeMode.Visual => "Visual Tree",
        ElementsTreeMode.Hybrid => "Hybrid Tree",
        _ => "Logical Tree",
    };

    public ElementsDetailsTab SelectedDetailsTab
    {
        get => _selectedDetailsTab;
        set
        {
            if (SetProperty(ref _selectedDetailsTab, value))
            {
                RaisePropertyChanged(nameof(IsPropertiesTab));
                RaisePropertyChanged(nameof(IsLayoutTab));
                RaisePropertyChanged(nameof(IsStylesTab));
                RaisePropertyChanged(nameof(IsResourcesTab));
                RaisePropertyChanged(nameof(IsEventsTab));

                EnsureDetailsTabInitialized(value);

                if (CurrentResources is { } resourcesVm)
                {
                    resourcesVm.IsViewActive = IsViewActive && value == ElementsDetailsTab.Resources;
                }

                if (CurrentEvents is { } eventsVm)
                {
                    eventsVm.IsViewActive = IsViewActive && value == ElementsDetailsTab.Events;
                }
            }
        }
    }

    public bool IsPropertiesTab => _selectedDetailsTab == ElementsDetailsTab.Properties;

    public bool IsLayoutTab => _selectedDetailsTab == ElementsDetailsTab.Layout;

    public bool IsStylesTab => _selectedDetailsTab == ElementsDetailsTab.Styles;

    public bool IsResourcesTab => _selectedDetailsTab == ElementsDetailsTab.Resources;

    public bool IsEventsTab => _selectedDetailsTab == ElementsDetailsTab.Events;

    public bool IsSearchOpen
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && !value)
            {
                TreeFilter.FilterText = string.Empty;
            }
        }
    }

    public string FindStatusText
    {
        get => _findStatusText;
        private set
        {
            if (SetProperty(ref _findStatusText, value))
            {
                RaisePropertyChanged(nameof(HasFindStatus));
            }
        }
    }

    public bool HasFindStatus => !string.IsNullOrEmpty(_findStatusText);

    public ElementTreeNode? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (!SetProperty(ref _selectedNode, value))
            {
                return;
            }

            OnSelectedNodeChanged(value);
        }
    }

    public bool HasSelection => _selectedNode is not null;

    public ElementStylesViewModel? CurrentStyles
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public ElementLayoutViewModel? CurrentLayout
    {
        get => _currentLayout;
        private set
        {
            if (SetProperty(ref _currentLayout, value))
            {
                RaisePropertyChanged(nameof(HasLayout));
            }
        }
    }

    public bool HasLayout => _selectedNode?.Target is Visual;

    public PropertiesExplorerViewModel? CurrentProperties
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public ElementResourcesViewModel? CurrentResources
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public ElementEventsViewModel? CurrentEvents
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public string SelectedTypeSummary => SelectedNode?.TypeName ?? "No element selected";

    public string SelectedSourceSummary =>
        _selectedSourceLocation?.DisplayText ?? "No XamlSourceInfo";

    public bool CanGoToSource =>
        _selectedSourceLocation is { } location && _session.SourceNavigationService.CanOpen(location);

    public string GoToSourceHeader =>
        _selectedSourceLocation is { } location
            ? $"Go to Source ({location.DisplayText})"
            : "Go to Source";

    public ICommand SelectTreeModeCommand { get; }

    public ICommand SelectDetailsTabCommand { get; }

    public ICommand ToggleSearchCommand { get; }

    public RelayCommand FindNextCommand { get; }

    public RelayCommand FindPreviousCommand { get; }

    public RelayCommand CopySelectorCommand { get; }

    public DevToolsSettingsService Settings => _session.Settings;

    public CopyFeedbackState AiCopyFeedback { get; }

    public IReadOnlyList<AiCopyMenuAction> DetailsAiActions { get; }

    public RelayCommand CopyIssueBundleForAiCommand { get; }

    public RelayCommand CopyElementSnapshotForAiCommand { get; }

    public RelayCommand CopySubtreeForAiCommand { get; }

    public RelayCommand CopyBindingErrorsForAiCommand { get; }

    public RelayCommand CopyScreenshotPngCommand { get; }

    public RelayCommand CopyBundleAndSaveScreenshotCommand { get; }

    public RelayCommand ExpandRecursivelyCommand { get; }

    public RelayCommand CollapseChildrenCommand { get; }

    public RelayCommand CaptureNodeScreenshotCommand { get; }

    public RelayCommand BringIntoViewCommand { get; }

    public RelayCommand FocusNodeCommand { get; }

    public RelayCommand GoToSourceCommand { get; }

    public RelayCommand CopySourcePathCommand { get; }

    public void SetTreeMode(ElementsTreeMode mode)
    {
        if (_treeMode == mode && _rootNode is not null)
        {
            return;
        }

        var previousTarget = SelectedNode?.Target;
        _treeMode = mode;
        RaisePropertyChanged(nameof(TreeMode));
        RaisePropertyChanged(nameof(IsLogicalMode));
        RaisePropertyChanged(nameof(IsVisualMode));
        RaisePropertyChanged(nameof(IsHybridMode));
        RaisePropertyChanged(nameof(TreeTitle));

        if (!_isSyncingSettings)
        {
            _isSyncingSettings = true;
            try
            {
                _session.Settings.PreferredTreeMode = mode;
            }
            finally
            {
                _isSyncingSettings = false;
            }
        }

        RebuildTree();

        if (previousTarget is not null)
        {
            SelectTarget(previousTarget);
        }
    }

    public event EventHandler<ElementTreeNode>? ScrollToNodeRequested;

    public void SelectTarget(object target)
    {
        if (_rootNode is null)
        {
            return;
        }

        var node = _rootNode.FindOrExpandNodeForTarget(target);
        if (node is null)
        {
            return;
        }

        _isSyncingSelection = true;
        try
        {
            SelectedNode = node;
        }
        finally
        {
            _isSyncingSelection = false;
        }

        ScrollToNodeRequested?.Invoke(this, node);
    }

    public void NavigateToElementAndProperty(object target, AvaloniaProperty? property = null)
    {
        if (IsDisposed)
        {
            return;
        }

        SelectTarget(target);
        if (property is not null && ReferenceEquals(SelectedNode?.Target, target))
        {
            NavigateToProperty(property);
        }
    }

    public void RevealResource(object target, object resourceKey)
    {
        if (IsDisposed)
        {
            return;
        }

        if (!ReferenceEquals(SelectedNode?.Target, target))
        {
            SelectTarget(target);
        }

        SelectedDetailsTab = ElementsDetailsTab.Resources;
        CurrentResources?.FocusResourceKey(resourceKey);
    }

    public void SetHoveredTreeNode(ElementTreeNode? node)
    {
        if (node?.Target is Visual visual)
        {
            var source = _session.SourceLocator.Locate(visual);
            _treeHoverAdorner.Attach(visual, source, 0, 0);
        }
        else
        {
            _treeHoverAdorner.Detach();
        }
    }

    public void RefreshImplementedInterfacesVisibility()
    {
        CurrentProperties?.RefreshImplementedInterfacesVisibility();
    }

    protected override void OnActivated(CompositeDisposable activeDisposables)
    {
        if (CurrentResources is { } resourcesVm)
        {
            resourcesVm.IsViewActive = _selectedDetailsTab == ElementsDetailsTab.Resources;
        }

        if (CurrentEvents is { } eventsVm)
        {
            eventsVm.IsViewActive = _selectedDetailsTab == ElementsDetailsTab.Events;
        }
    }

    protected override void OnDeactivated()
    {
        if (CurrentResources is { } resourcesVm)
        {
            resourcesVm.IsViewActive = false;
        }

        if (CurrentEvents is { } eventsVm)
        {
            eventsVm.IsViewActive = false;
        }

        _treeHoverAdorner.Detach();
    }

    protected override void OnDisposing()
    {
        _searchMatches.Clear();
        _searchMatchIndex = -1;
        _searchMatchesCapped = false;
        _treeHoverAdorner.Detach();
        DisposeCurrentDetails();
        _rootNode?.Dispose();
        _rootNode = null;
        RootNodes.Clear();
    }

    private void RebuildTree()
    {
        _treeHoverAdorner.Detach();
        _rootNode?.Dispose();
        RootNodes.Clear();

        _rootNode = new ElementTreeNode(_session.Application, null, _treeMode, _session.RootRegistry, refreshHold: _session.RefreshHold);
        _rootNode.EnsureChildrenInitialized();
        _rootNode.IsExpanded = true;
        RootNodes.Add(_rootNode);

        if (TreeFilter.HasActiveFilter)
        {
            RebuildSearchMatches();
        }
    }

    private void OnSelectedNodeChanged(ElementTreeNode? node)
    {
        _selectedSourceLocation = node is not null ? _session.SourceLocator.Locate(node.Target) : null;

        RaisePropertyChanged(nameof(HasSelection));
        RaisePropertyChanged(nameof(HasLayout));
        RaisePropertyChanged(nameof(SelectedTypeSummary));
        RaisePropertyChanged(nameof(SelectedSourceSummary));
        RaisePropertyChanged(nameof(CanGoToSource));
        RaisePropertyChanged(nameof(GoToSourceHeader));

        CopySelectorCommand.RaiseCanExecuteChanged();
        CopyIssueBundleForAiCommand.RaiseCanExecuteChanged();
        CopyElementSnapshotForAiCommand.RaiseCanExecuteChanged();
        CopySubtreeForAiCommand.RaiseCanExecuteChanged();
        CopyBindingErrorsForAiCommand.RaiseCanExecuteChanged();
        CopyScreenshotPngCommand.RaiseCanExecuteChanged();
        CopyBundleAndSaveScreenshotCommand.RaiseCanExecuteChanged();
        ExpandRecursivelyCommand.RaiseCanExecuteChanged();
        CollapseChildrenCommand.RaiseCanExecuteChanged();
        CaptureNodeScreenshotCommand.RaiseCanExecuteChanged();
        BringIntoViewCommand.RaiseCanExecuteChanged();
        FocusNodeCommand.RaiseCanExecuteChanged();
        GoToSourceCommand.RaiseCanExecuteChanged();
        CopySourcePathCommand.RaiseCanExecuteChanged();

        RebuildBreadcrumbs(node);
        DisposeCurrentDetails();
        EnsureDetailsTabInitialized(_selectedDetailsTab);

        if (node?.Target is Visual selectedVisual && !_isSyncingSelection)
        {
            _isSyncingSelection = true;
            try
            {
                _session.PickerService.SelectedVisual = selectedVisual;
            }
            finally
            {
                _isSyncingSelection = false;
            }
        }
    }

    private void EnsureDetailsTabInitialized(ElementsDetailsTab tab)
    {
        if (_selectedNode is null)
        {
            return;
        }

        switch (tab)
        {
            case ElementsDetailsTab.Properties:
                EnsureProperties();
                break;
            case ElementsDetailsTab.Layout:
                EnsureLayout();
                break;
            case ElementsDetailsTab.Styles:
                EnsureStyles();
                break;
            case ElementsDetailsTab.Resources:
                EnsureResources();
                break;
            case ElementsDetailsTab.Events:
                EnsureEvents();
                break;
        }
    }

    private void EnsureProperties()
    {
        if (CurrentProperties is not null || _selectedNode is not { Target: { } target } node)
        {
            return;
        }

        var rootLabel = string.IsNullOrEmpty(node.ElementName)
            ? node.TypeName
            : $"{node.TypeName}#{node.ElementName}";
        var clipboardTarget = target as AvaloniaObject;

        var properties = new PropertiesExplorerViewModel(
            target,
            rootLabel,
            _session.EditorRegistry,
            _session.MutationRecorder,
            _session.PinnedPropertyKeys,
            () => _session.Settings.ShowImplementedInterfaces,
            _preferredPropertiesMode,
            () => GetClipboard(clipboardTarget),
            _session.Settings.PropertyNameColumnWidth,
            _session.Settings.PropertyValueColumnWidth,
            _savedPropertyFilterState,
            _session.RefreshHold,
            _session.SourceLocator,
            _session.SourceNavigationService,
            _session.SourceSnippetReader,
            NavigateToElementAndProperty,
            RevealResource,
            _session.AiExportService);
        properties.ModeChanged += OnPropertiesModeChanged;
        properties.NameColumnWidthChanged += OnPropertiesNameColumnWidthChanged;
        properties.ValueColumnWidthChanged += OnPropertiesValueColumnWidthChanged;
        CurrentProperties = properties;
    }

    private void EnsureLayout()
    {
        if (CurrentLayout is not null || _selectedNode?.Target is not Visual visual)
        {
            return;
        }

        CurrentLayout = new ElementLayoutViewModel(visual, _session.MutationRecorder, _session.RefreshHold);
    }

    private void EnsureStyles()
    {
        if (CurrentStyles is not null || _selectedNode?.Target is not AvaloniaObject avaloniaObject)
        {
            return;
        }

        CurrentStyles = new ElementStylesViewModel(
            avaloniaObject,
            _session.SourceLocator,
            () => GetClipboard(avaloniaObject),
            NavigateToProperty,
            _session.MutationRecorder,
            _session.SourceNavigationService,
            _savedStylesFilterState,
            _session.RefreshHold,
            RevealResource)
        {
            FreezeFrames = _isValueFramesFrozen,
        };
    }

    private void EnsureResources()
    {
        if (CurrentResources is not null || _selectedNode?.Target is not AvaloniaObject avaloniaObject)
        {
            return;
        }

        CurrentResources = new ElementResourcesViewModel(
            avaloniaObject,
            _session,
            () => GetClipboard(avaloniaObject),
            SelectTarget,
            InspectResourceValueInProperties,
            _savedResourcesFilterState,
            isInitiallyActive: IsViewActive && _selectedDetailsTab == ElementsDetailsTab.Resources);
    }

    private void EnsureEvents()
    {
        if (CurrentEvents is not null || _selectedNode?.Target is not { } target)
        {
            return;
        }

        var clipboardTarget = target as AvaloniaObject;
        CurrentEvents = new ElementEventsViewModel(
            target,
            _session,
            () => GetClipboard(clipboardTarget),
            SelectTarget,
            _openInGlobalEventsAction,
            _savedElementEventsFilterState,
            isInitiallyActive: IsViewActive && _selectedDetailsTab == ElementsDetailsTab.Events);
    }

    private void RebuildBreadcrumbs(ElementTreeNode? node)
    {
        Breadcrumbs.Clear();
        if (node is null)
        {
            return;
        }

        var stack = new Stack<ElementTreeNode>();
        var current = node;
        while (current is not null)
        {
            stack.Push(current);
            current = current.Parent;
        }

        var index = 0;
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            var label = string.IsNullOrEmpty(item.ElementName) ? item.TypeName : $"{item.TypeName}#{item.ElementName}";
            Breadcrumbs.Add(
                new BreadcrumbSegment(
                    label,
                    index > 0,
                    ReferenceEquals(item, node),
                    new RelayCommand(() => SelectedNode = item)));
            index++;
        }
    }

    private void DisposeCurrentDetails()
    {
        if (CurrentProperties is { } properties)
        {
            _savedPropertyFilterState = properties.CaptureRootFilterState();
            properties.ModeChanged -= OnPropertiesModeChanged;
            properties.NameColumnWidthChanged -= OnPropertiesNameColumnWidthChanged;
            properties.ValueColumnWidthChanged -= OnPropertiesValueColumnWidthChanged;
            properties.Dispose();
            CurrentProperties = null;
        }

        if (CurrentStyles is { } styles)
        {
            _savedStylesFilterState = styles.CaptureFilterState();
            styles.Dispose();
            CurrentStyles = null;
        }

        CurrentLayout?.Dispose();
        CurrentLayout = null;

        if (CurrentResources is { } resourcesVm)
        {
            _savedResourcesFilterState = resourcesVm.CaptureFilterState();
            resourcesVm.Dispose();
            CurrentResources = null;
        }

        if (CurrentEvents is { } eventsVm)
        {
            _savedElementEventsFilterState = eventsVm.CaptureFilterState();
            eventsVm.Dispose();
            CurrentEvents = null;
        }
    }

    private void OnPropertiesModeChanged(object? sender, PropertiesExplorerMode mode)
    {
        _preferredPropertiesMode = mode;
        if (!_isSyncingSettings)
        {
            _isSyncingSettings = true;
            try
            {
                _session.Settings.PreferredPropertiesMode = mode;
            }
            finally
            {
                _isSyncingSettings = false;
            }
        }
    }

    private void OnPropertiesNameColumnWidthChanged(object? sender, double width)
    {
        if (_isSyncingSettings)
        {
            return;
        }

        _isSyncingSettings = true;
        try
        {
            _session.Settings.PropertyNameColumnWidth = width;
        }
        finally
        {
            _isSyncingSettings = false;
        }
    }

    private void OnPropertiesValueColumnWidthChanged(object? sender, double width)
    {
        if (_isSyncingSettings)
        {
            return;
        }

        _isSyncingSettings = true;
        try
        {
            _session.Settings.PropertyValueColumnWidth = width;
        }
        finally
        {
            _isSyncingSettings = false;
        }
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isSyncingSettings || IsDisposed)
        {
            return;
        }

        _isSyncingSettings = true;
        try
        {
            switch (e.PropertyName)
            {
                case nameof(DevToolsSettingsService.PreferredTreeMode):
                    SetTreeMode(_session.Settings.PreferredTreeMode);
                    break;
                case nameof(DevToolsSettingsService.PreferredPropertiesMode):
                    _preferredPropertiesMode = _session.Settings.PreferredPropertiesMode;
                    if (CurrentProperties is { } props && props.Mode != _preferredPropertiesMode)
                    {
                        props.Mode = _preferredPropertiesMode;
                    }

                    break;
                case nameof(DevToolsSettingsService.ShowImplementedInterfaces):
                    _session.Options.ShowImplementedInterfaces = _session.Settings.ShowImplementedInterfaces;
                    RefreshImplementedInterfacesVisibility();
                    break;
                case nameof(DevToolsSettingsService.PropertyNameColumnWidth):
                    if (CurrentProperties is { } currentProps)
                    {
                        currentProps.NameColumnWidth = _session.Settings.PropertyNameColumnWidth;
                    }

                    break;
                case nameof(DevToolsSettingsService.PropertyValueColumnWidth):
                    if (CurrentProperties is { } valueProps)
                    {
                        valueProps.ValueColumnWidth = _session.Settings.PropertyValueColumnWidth;
                    }

                    break;
            }
        }
        finally
        {
            _isSyncingSettings = false;
        }
    }

    private void NavigateToProperty(AvaloniaProperty property)
    {
        SelectedDetailsTab = ElementsDetailsTab.Properties;
        CurrentProperties?.NavigateToProperty(property);
    }

    private void InspectResourceValueInProperties(object value, string label)
    {
        SelectedDetailsTab = ElementsDetailsTab.Properties;
        if (CurrentProperties is { NavigationFrames.Count: > 0 } properties)
        {
            properties.OpenAuxiliaryTarget(properties.NavigationFrames[0], value, label);
        }
    }

    private void ToggleSearch()
    {
        IsSearchOpen = !IsSearchOpen;
    }

    private void OnTreeFilterChanged(object? sender, EventArgs e)
    {
        RebuildSearchMatches();
    }

    private void RebuildSearchMatches()
    {
        _searchMatches.Clear();
        _searchMatchIndex = -1;
        _searchMatchesCapped = false;

        if (!TreeFilter.HasActiveFilter || _rootNode is null)
        {
            FindStatusText = string.Empty;
            FindNextCommand.RaiseCanExecuteChanged();
            FindPreviousCommand.RaiseCanExecuteChanged();
            return;
        }

        CollectTargetMatches(_rootNode.Target);
        FindNextCommand.RaiseCanExecuteChanged();
        FindPreviousCommand.RaiseCanExecuteChanged();

        if (_searchMatches.Count == 0)
        {
            FindStatusText = "0 matches";
            return;
        }

        _searchMatchIndex = 0;
        SelectMatch(_searchMatches[0]);
    }

    private void CollectTargetMatches(object rootTarget)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<object>();
        stack.Push(rootTarget);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (!visited.Add(current) || current is BoxModelAdorner || AvaloniaInternals.DoesBelongToDevTools(current))
            {
                continue;
            }

            if (MatchesTarget(current))
            {
                _searchMatches.Add(current);
                if (_searchMatches.Count >= MaxSearchMatches)
                {
                    _searchMatchesCapped = true;
                    return;
                }
            }

            var children = new List<object>();
            CollectSearchChildren(current, children);
            for (var i = children.Count - 1; i >= 0; i--)
            {
                stack.Push(children[i]);
            }
        }
    }

    private void CollectSearchChildren(object current, List<object> children)
    {
        if (current is Application)
        {
            foreach (var topLevel in _session.RootRegistry.HostTopLevels)
            {
                children.Add(topLevel);
            }

            return;
        }

        if (_treeMode == ElementsTreeMode.Logical)
        {
            if (current is ILogical logical)
            {
                foreach (var child in logical.LogicalChildren)
                {
                    children.Add(child);
                }
            }

            return;
        }

        if (current is Visual visual)
        {
            foreach (var child in AvaloniaInternals.GetVisualChildren(visual))
            {
                children.Add(child);
            }
        }

        if (_treeMode == ElementsTreeMode.Hybrid && current is ILogical hybridLogical)
        {
            foreach (var child in hybridLogical.LogicalChildren)
            {
                children.Add(child);
            }
        }

        if (current is Popup popup && AvaloniaInternals.GetPopupHost(popup) is Control popupHost)
        {
            children.Add(popupHost);
        }
        else if (current is Control control)
        {
            AddHostedPopupRoot(control.ContextMenu, children);
            AddHostedPopupRoot(control.ContextFlyout, children);
            AddHostedPopupRoot(control.GetValue(FlyoutBase.AttachedFlyoutProperty), children);
            if (control is Button { Flyout: { } buttonFlyout })
            {
                AddHostedPopupRoot(buttonFlyout, children);
            }
        }
    }

    private static void AddHostedPopupRoot(object? provider, List<object> children)
    {
        if (provider is ContextMenu { IsOpen: true } menu)
        {
            children.Add(menu);
        }
        else if (provider is IPopupHostProvider { PopupHost: Control hostControl })
        {
            children.Add(hostControl);
        }
    }

    private bool MatchesTarget(object target)
    {
        var raw = TreeFilter.FilterText;
        var comparison = TreeFilter.UseCaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var styled = target as StyledElement;

        if (raw.StartsWith('#') && raw.Length > 1)
        {
            var term = raw[1..];
            var name = styled?.Name;
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            return TreeFilter.UseWholeWord
                ? string.Equals(name, term, comparison)
                : name.Contains(term, comparison);
        }

        if (raw.StartsWith('.') && raw.Length > 1)
        {
            var term = raw[1..];
            if (styled is null || styled.Classes.Count == 0)
            {
                return false;
            }

            foreach (var cls in styled.Classes)
            {
                if (TreeFilter.UseWholeWord
                    ? string.Equals(cls, term, comparison)
                    : cls.Contains(term, comparison))
                {
                    return true;
                }
            }

            return false;
        }

        var searchText = BuildTargetSearchText(target, styled);
        return TreeFilter.Matches(searchText);
    }

    private static string BuildTargetSearchText(object target, StyledElement? styled)
    {
        var typeName = target.GetType().Name;
        var name = styled?.Name;
        var classes = styled?.Classes;
        var dataContextType = styled?.DataContext?.GetType().Name;
        var previewText = target switch
        {
            TextBlock textBlock when !string.IsNullOrEmpty(textBlock.Text) => textBlock.Text.TruncateUtf16(MaxSearchTextPreviewLength),
            ContentControl { Content: string content } when !string.IsNullOrEmpty(content) => content.TruncateUtf16(MaxSearchTextPreviewLength),
            _ => null,
        };

        var sb = new System.Text.StringBuilder(typeName.Length + 48);
        sb.Append(typeName);
        if (!string.IsNullOrEmpty(name))
        {
            sb.Append(" #");
            sb.Append(name);
        }

        if (classes is { Count: > 0 })
        {
            sb.Append(' ');
            foreach (var cls in classes)
            {
                sb.Append('.');
                sb.Append(cls);
            }
        }

        if (!string.IsNullOrEmpty(dataContextType))
        {
            sb.Append(' ');
            sb.Append(dataContextType);
        }

        if (!string.IsNullOrEmpty(previewText))
        {
            sb.Append(' ');
            sb.Append(previewText);
        }

        return sb.ToString();
    }

    private void StepSearchMatch(int delta)
    {
        if (_searchMatches.Count == 0)
        {
            return;
        }

        _searchMatchIndex = (_searchMatchIndex + delta + _searchMatches.Count) % _searchMatches.Count;
        SelectMatch(_searchMatches[_searchMatchIndex]);
    }

    private void SelectMatch(object target)
    {
        if (_rootNode?.FindOrExpandNodeForTarget(target) is { } match)
        {
            SelectedNode = match;
            ScrollToNodeRequested?.Invoke(this, match);
        }

        var countText = _searchMatchesCapped ? $"{_searchMatches.Count}+" : _searchMatches.Count.ToString(CultureInfo.InvariantCulture);
        FindStatusText = $"{_searchMatchIndex + 1}/{countText}";
    }

    private void CopySelector()
    {
        if (SelectedNode is null)
        {
            return;
        }

        var parts = new Stack<string>();
        var current = SelectedNode;
        while (current is not null && current.Target is not Application)
        {
            var segment = current.TypeName;
            if (!string.IsNullOrEmpty(current.ElementName))
            {
                segment += $"#{current.ElementName}";
            }
            else if (!string.IsNullOrEmpty(current.ClassesText))
            {
                segment += current.ClassesText;
            }

            parts.Push(segment);
            current = current.Parent;
        }

        var selector = string.Join(" > ", parts);
        if (GetClipboard(SelectedNode.Target as AvaloniaObject) is { } clipboard && selector.Length > 0)
        {
            clipboard.SetTextAsync(selector).Detach("Failed to copy element selector.");
        }
    }

    private void CopyIssueBundleForAi()
    {
        if (SelectedNode?.Target is not { } target)
        {
            return;
        }

        var result = _session.AiExportService.ExportIssueBundle(target);
        AiCopyFeedback.CopyAiResultAsync(GetClipboard(target as AvaloniaObject), result, "Failed to copy Issue Bundle for AI.")
            .Detach("Failed to copy Issue Bundle for AI.");
    }

    private void CopyElementSnapshotForAi()
    {
        if (SelectedNode?.Target is not { } target)
        {
            return;
        }

        var result = _session.AiExportService.ExportElementSnapshot(target, includeLayoutAndStyles: true, includeSubtree: true);
        AiCopyFeedback.CopyAiResultAsync(GetClipboard(target as AvaloniaObject), result, "Failed to copy element snapshot for AI.")
            .Detach("Failed to copy element snapshot for AI.");
    }

    private void CopySubtreeForAi()
    {
        if (SelectedNode?.Target is not { } target)
        {
            return;
        }

        var result = _session.AiExportService.ExportElementSnapshot(target, includeLayoutAndStyles: false, includeSubtree: true);
        AiCopyFeedback.CopyAiResultAsync(GetClipboard(target as AvaloniaObject), result, "Failed to copy subtree summary for AI.")
            .Detach("Failed to copy subtree summary for AI.");
    }

    private void CopyBindingErrorsForAi()
    {
        if (SelectedNode?.Target is not { } target)
        {
            return;
        }

        var result = _session.AiExportService.ExportBindingErrors(target);
        AiCopyFeedback.CopyAiResultAsync(GetClipboard(target as AvaloniaObject), result, "Failed to copy binding errors for AI.")
            .Detach("Failed to copy binding errors for AI.");
    }

    private void CopyScreenshotPng()
    {
        if (SelectedNode?.Target is not Control control)
        {
            return;
        }

        CopyScreenshotPngAsync(control).Detach("Failed to copy control screenshot.");
    }

    private async Task CopyScreenshotPngAsync(Control control)
    {
        var clipboard = GetClipboard(control);
        var ok = await ScreenshotClipboardHelper.CopyControlScreenshotAsync(control, clipboard);
        if (ok && !IsDisposed)
        {
            AiCopyFeedback.TriggerCustom("Copied PNG", "Control screenshot copied to clipboard as PNG.");
        }
    }

    private void CopyBundleAndSaveScreenshot()
    {
        if (SelectedNode?.Target is not Control control)
        {
            return;
        }

        CopyBundleAndSaveScreenshotAsync(control).Detach("Failed to copy Issue Bundle with screenshot.");
    }

    private async Task CopyBundleAndSaveScreenshotAsync(Control control)
    {
        var screenshotPath = await ScreenshotClipboardHelper.SaveScreenshotToTempFileAsync(control);
        if (IsDisposed)
        {
            return;
        }

        var result = _session.AiExportService.ExportIssueBundle(control, screenshotPath);
        await AiCopyFeedback.CopyAiResultAsync(GetClipboard(control), result, "Failed to copy Issue Bundle with screenshot.");
    }

    private void CaptureScreenshot()
    {
        if (SelectedNode?.Target is Control control)
        {
            _session.Options.ScreenshotHandler.Take(control).Detach("Failed to capture control screenshot.");
        }
    }

    private void GoToSource()
    {
        if (_selectedSourceLocation is { } location)
        {
            _session.SourceNavigationService.Open(location);
        }
    }

    private void CopySourcePath()
    {
        if (_selectedSourceLocation is not { } location || GetClipboard(SelectedNode?.Target as AvaloniaObject) is not { } clipboard)
        {
            return;
        }

        var text = !string.IsNullOrEmpty(location.FilePath)
            ? (location.LineNumber > 0 ? $"{location.FilePath}:{location.LineNumber}" : location.FilePath)
            : location.DisplayText;
        clipboard.SetTextAsync(text).Detach("Failed to copy source path.");
    }

    private void OnPickerVisualSelected(Visual visual)
    {
        if (_isSyncingSelection)
        {
            return;
        }

        SelectTarget(visual);
    }

    private void OnValueFramesFreezeRequested(bool freeze)
    {
        _isValueFramesFrozen = freeze;
        if (CurrentStyles is not null)
        {
            CurrentStyles.FreezeFrames = freeze;
        }
    }

    private IClipboard? GetClipboard(AvaloniaObject? target)
    {
        if (_clipboardProvider is not null)
        {
            return _clipboardProvider();
        }

        var clipboard = target is Visual visual ? TopLevel.GetTopLevel(visual)?.Clipboard : null;
        return clipboard ?? _session.RootRegistry.HostTopLevels.FirstOrDefault()?.Clipboard;
    }

    internal sealed record BreadcrumbSegment(
        string Label,
        bool ShowSeparator,
        bool IsCurrent,
        ICommand SelectCommand
    );
}