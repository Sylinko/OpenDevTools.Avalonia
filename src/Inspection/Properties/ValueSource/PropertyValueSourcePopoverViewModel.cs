using System.Collections.ObjectModel;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Inspection.Properties.ValueSource;

internal sealed class PropertyValueSourcePopoverViewModel : ObservableObject, IDisposable
{
    private readonly PropertyPaneViewModel _pane;
    private readonly PropertiesExplorerViewModel _explorer;
    private readonly AvaloniaObject? _target;
    private readonly AvaloniaProperty? _property;
    private readonly IExpressionEditorViewModel[] _editors;

    private PropertyValueProvenance? _provenance;
    private PropertyExpressionRecipe? _lastRecipe;
    private ValueSourcePopoverTab _activeTab = ValueSourcePopoverTab.Source;
    private EditableExpressionKind _editableKind = EditableExpressionKind.Binding;
    private string? _editValidationError;
    private string? _actionErrorMessage;
    private bool _isPinnedWindow;
    private bool _isExecutingAction;
    private bool _isRefreshingProvenance;
    private bool _isDisposed;

    public PropertyValueSourcePopoverViewModel(PropertyPaneViewModel pane, PropertyEntry entry)
    {
        _pane = pane ?? throw new ArgumentNullException(nameof(pane));
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
        _explorer = pane.Explorer;
        _target = entry.Owner as AvaloniaObject;
        _property = entry.AvaloniaProperty;

        CopyXamlFeedback = new CopyFeedbackState("Copy");
        CopyProvenanceFeedback = new CopyFeedbackState("Copy for AI");

        DynamicResourceEditor = new DynamicResourceEditorViewModel(
            _target,
            _property,
            _explorer,
            OpenSourceLocation,
            ApplyRecipe,
            ClearValidationError);
        BindingEditor = new BindingEditorViewModel(_target, _property, ClearValidationError);
        TemplateBindingEditor = new TemplateBindingEditorViewModel(_target, _property, ClearValidationError);
        MultiBindingEditor = new MultiBindingEditorViewModel(_property, ClearValidationError);
        _editors = [DynamicResourceEditor, BindingEditor, TemplateBindingEditor, MultiBindingEditor];

        RefreshCommand = new RelayCommand(() => RefreshProvenance(refreshEntry: true, syncEditors: true, invalidateCatalogs: true));
        CloseCommand = new RelayCommand(() => CloseRequested?.Invoke(this, EventArgs.Empty));
        SwitchToSourceTabCommand = new RelayCommand(() => ActiveTab = ValueSourcePopoverTab.Source);
        SwitchToEditTabCommand = new RelayCommand(() => ActiveTab = ValueSourcePopoverTab.Edit, () => CanEdit);
        CopyExpressionCommand = new RelayCommand(CopyExpression, () => CanCopyExpression);
        CopyProvenanceForAiCommand = new RelayCommand(CopyProvenanceForAi, () => CanCopyProvenanceForAi);
        ClearLocalOverrideCommand = new RelayCommand(ClearLocalOverride, () => Entry.IsTemporarilyOverriddenByLocal);
        UpdateBindingTargetCommand = new RelayCommand(UpdateBindingTarget, () => Entry.CanUpdateBindingTarget);
        UpdateBindingSourceCommand = new RelayCommand(UpdateBindingSource, () => Entry.CanUpdateBindingSource);
        RevealInResourcesCommand = new RelayCommand(RevealInResources, () => CanRevealInResources);
        JumpToResourceHostCommand = new RelayCommand(JumpToResourceHost, () => CanJumpToResourceHost);
        JumpToTemplatedParentCommand = new RelayCommand(JumpToTemplatedParent, () => CanJumpToTemplatedParent);
        InspectTemplateParentPropertyCommand = new RelayCommand(InspectTemplateParentProperty, () => CanInspectTemplateParentProperty);
        InspectObservableCommand = new RelayCommand(InspectObservable, () => CanInspectObservable);
        GoToXamlHintSourceCommand = new RelayCommand(GoToXamlHintSource, () => CanGoToXamlHintSource);
        ApplyExpressionCommand = new RelayCommand(ApplyExpression, () => CanEdit);
        DetachCommand = new RelayCommand(DetachExpression, () => Entry.CanDetachBinding);
        ClearCommand = new RelayCommand(ClearPropertyValue, () => Entry.CanClearValue);

        RefreshProvenance(refreshEntry: false, syncEditors: false);
        _editableKind = DetermineDefaultEditableKind();
        foreach (var editor in _editors)
        {
            editor.SyncFromProvenance(_provenance, _lastRecipe, resetInputs: true);
        }

        Entry.PropertyChanged += OnEntryPropertyChanged;
        _explorer.MutationRecorder.EntriesChanged += OnMutationEntriesChanged;
    }

    public event EventHandler? CloseRequested;

    public bool IsPinnedWindow
    {
        get => _isPinnedWindow;
        internal set => SetProperty(ref _isPinnedWindow, value);
    }

    public PropertyEntry Entry { get; }

    public CopyFeedbackState CopyXamlFeedback { get; }

    public CopyFeedbackState CopyProvenanceFeedback { get; }

    public bool CanCopyProvenanceForAi => _provenance is not null && _explorer.AiExportService is not null;

    public RelayCommand CopyProvenanceForAiCommand { get; }

    public DynamicResourceEditorViewModel DynamicResourceEditor { get; }

    public BindingEditorViewModel BindingEditor { get; }

    public TemplateBindingEditorViewModel TemplateBindingEditor { get; }

    public MultiBindingEditorViewModel MultiBindingEditor { get; }

    public IExpressionEditorViewModel ActiveEditor => _editableKind switch
    {
        EditableExpressionKind.DynamicResource => DynamicResourceEditor,
        EditableExpressionKind.TemplateBinding => TemplateBindingEditor,
        EditableExpressionKind.MultiBinding => MultiBindingEditor,
        _ => BindingEditor,
    };

    public ValueSourcePopoverTab ActiveTab
    {
        get => _activeTab;
        set
        {
            if (SetProperty(ref _activeTab, value))
            {
                RaisePropertyChanged(nameof(SelectedTabOption));
                RaisePropertyChanged(nameof(IsSourceTab));
                RaisePropertyChanged(nameof(IsEditTab));
                RaisePropertyChanged(nameof(ShowDetachButton));
                RaisePropertyChanged(nameof(ShowClearButton));
                if (value == ValueSourcePopoverTab.Edit)
                {
                    ActiveEditor.EnsureCatalogLoaded();
                }
            }
        }
    }

    public object? SelectedTabOption
    {
        get => _activeTab;
        set
        {
            if (value is ValueSourcePopoverTab tab)
            {
                ActiveTab = tab;
            }
        }
    }

    public bool IsSourceTab => _activeTab == ValueSourcePopoverTab.Source;

    public bool IsEditTab => _activeTab == ValueSourcePopoverTab.Edit;

    public bool ShowDetachButton => IsSourceTab && Entry.CanDetachBinding;

    public bool ShowClearButton => IsSourceTab && Entry.CanClearValue;

    public EditableExpressionKind EditableKind
    {
        get => _editableKind;
        set
        {
            if (SetProperty(ref _editableKind, value))
            {
                EditValidationError = null;
                RaisePropertyChanged(nameof(SelectedEditableKindOption));
                RaisePropertyChanged(nameof(ActiveEditor));
                if (_activeTab == ValueSourcePopoverTab.Edit)
                {
                    ActiveEditor.EnsureCatalogLoaded();
                }
            }
        }
    }

    public object? SelectedEditableKindOption
    {
        get => _editableKind;
        set
        {
            if (value is EditableExpressionKind kind)
            {
                EditableKind = kind;
            }
        }
    }

    public bool CanEdit => _target is not null && _property is { IsReadOnly: false } && !Entry.IsReadOnly;

    public string ReadOnlyReason => _property switch
    {
        null => "This entry is not an Avalonia property and cannot accept expressions.",
        { IsReadOnly: true } => $"'{Entry.Name}' is a read-only Avalonia property.",
        _ => $"'{Entry.Name}' cannot be modified.",
    };

    public bool ShowStyleOverrideNotice =>
        CanEdit && Entry.Priority is BindingPriority.Style or BindingPriority.StyleTrigger or BindingPriority.Template;

    public string? BindingErrorMessage => _provenance?.Summary.ErrorMessage;

    public bool HasBindingErrorBanner => Entry.HasBindingError && !string.IsNullOrEmpty(BindingErrorMessage);

    public string? ActionErrorMessage
    {
        get => _actionErrorMessage;
        private set
        {
            if (SetProperty(ref _actionErrorMessage, value))
            {
                RaisePropertyChanged(nameof(HasActionError));
            }
        }
    }

    public bool HasActionError => !string.IsNullOrEmpty(_actionErrorMessage);

    public string? EditValidationError
    {
        get => _editValidationError;
        private set
        {
            if (SetProperty(ref _editValidationError, value))
            {
                RaisePropertyChanged(nameof(HasEditValidationError));
            }
        }
    }

    public bool HasEditValidationError => !string.IsNullOrEmpty(_editValidationError);

    public bool CanCopyExpression => !string.IsNullOrEmpty(ExpressionCopyText);

    public string ExpressionCopyText
    {
        get
        {
            if (_lastRecipe is MultiBindingRecipe multiRecipe && _target is not null && _property is not null)
            {
                return multiRecipe.SerializeProperty(
                    _target.GetType().Name,
                    _property.Name,
                    _property.IsAttached,
                    _property.IsAttached ? _property.OwnerType : null).Text;
            }

            if (!string.IsNullOrEmpty(_provenance?.Summary.ExpressionXamlText))
            {
                return _provenance.Summary.ExpressionXamlText;
            }

            return _provenance?.Summary.ExpressionSummary ?? string.Empty;
        }
    }

    // --- Source Tab Sections ---
    public bool HasBindingDetails => _provenance?.Binding is not null;

    public string BindingKindLabel => _provenance?.Binding?.Kind.ToString() ?? "Binding";

    public string BindingXamlText => _provenance?.Binding?.XamlText ?? string.Empty;

    public ObservableCollection<PopoverKeyValueRow> BindingDetailRows { get; } = [];

    public ObservableCollection<BindingNodeDisplayItem> BindingNodes { get; } = [];

    public bool HasBindingNodes => BindingNodes.Count > 0;

    public bool HasDynamicResourceDetails => _provenance?.DynamicResource is not null;

    public bool DynamicResourceIsResolved => _provenance?.DynamicResource?.IsResolved is true;

    public string DynamicResourceStatusText => DynamicResourceIsResolved ? "Resolved" : "Unresolved";

    public ObservableCollection<PopoverKeyValueRow> DynamicResourceDetailRows { get; } = [];

    public bool CanRevealInResources => _provenance?.DynamicResource is not null && _explorer.CanRevealResource;

    public bool CanJumpToResourceHost =>
        _explorer.CanNavigateToElement &&
        _provenance?.DynamicResource?.ProviderMatch?.OwnerHost is Visual or StyledElement or Application;

    public bool HasTemplateBindingDetails => _provenance?.TemplateBinding is not null;

    public ObservableCollection<PopoverKeyValueRow> TemplateBindingDetailRows { get; } = [];

    public bool CanJumpToTemplatedParent =>
        _explorer.CanNavigateToElement &&
        _provenance?.TemplateBinding?.TemplatedParent is not null;

    public bool CanInspectTemplateParentProperty =>
        _explorer.CanNavigateToElement &&
        _provenance?.TemplateBinding is { TemplatedParent: not null, SourceProperty: not null };

    public bool HasMultiBindingDetails => _provenance?.MultiBinding is not null;

    public ObservableCollection<PopoverKeyValueRow> MultiBindingDetailRows { get; } = [];

    public ObservableCollection<MultiBindingChildDisplayItem> MultiBindingChildren { get; } = [];

    public bool HasObservableDetails => _provenance?.Observable is not null;

    public string ObservableTypeName => _provenance?.Observable?.ObservableTypeName ?? string.Empty;

    public bool CanInspectObservable => _provenance?.Observable?.ObservableInstance is not null;

    public bool HasInheritanceChain => InheritanceChain.Count > 0;

    public ObservableCollection<InheritanceHopDisplayItem> InheritanceChain { get; } = [];

    public bool HasXamlSourceHint => _provenance?.XamlSourceHint is not null;

    public string XamlHintRawValue => _provenance?.XamlSourceHint?.RawValue ?? string.Empty;

    public string XamlHintSourceDisplay => _provenance?.XamlSourceHint?.SourceLocation.DisplayText ?? string.Empty;

    public bool IsStaticResourceHint =>
        _provenance?.XamlSourceHint?.RawValue.Contains("StaticResource", StringComparison.OrdinalIgnoreCase) is true;

    public bool CanGoToXamlHintSource =>
        _provenance?.XamlSourceHint?.SourceLocation is { } loc &&
        _explorer.SourceNavigator?.CanOpen(loc) is true;

    public bool HasPrecedenceStack => PrecedenceStack.Count > 0;

    public ObservableCollection<PrecedenceLayerDisplayItem> PrecedenceStack { get; } = [];

    // --- Commands ---
    public RelayCommand RefreshCommand { get; }

    public RelayCommand CloseCommand { get; }

    public RelayCommand SwitchToSourceTabCommand { get; }

    public RelayCommand SwitchToEditTabCommand { get; }

    public string EditButtonToolTip => CanEdit ? "Edit or bind expression" : ReadOnlyReason;

    public RelayCommand CopyExpressionCommand { get; }

    public RelayCommand ClearLocalOverrideCommand { get; }

    public RelayCommand UpdateBindingTargetCommand { get; }

    public RelayCommand UpdateBindingSourceCommand { get; }

    public RelayCommand RevealInResourcesCommand { get; }

    public RelayCommand JumpToResourceHostCommand { get; }

    public RelayCommand JumpToTemplatedParentCommand { get; }

    public RelayCommand InspectTemplateParentPropertyCommand { get; }

    public RelayCommand InspectObservableCommand { get; }

    public RelayCommand GoToXamlHintSourceCommand { get; }

    public RelayCommand ApplyExpressionCommand { get; }

    public RelayCommand DetachCommand { get; }

    public RelayCommand ClearCommand { get; }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        Entry.PropertyChanged -= OnEntryPropertyChanged;
        _explorer.MutationRecorder.EntriesChanged -= OnMutationEntriesChanged;
        CopyXamlFeedback.Dispose();
        CopyProvenanceFeedback.Dispose();
        _provenance = null;
        _lastRecipe = null;
        ClearDisplayCollections();
        foreach (var editor in _editors)
        {
            editor.ClearReferences();
        }
    }

    private void ClearValidationError() => EditValidationError = null;

    private void OnEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isDisposed || _isExecutingAction || _isRefreshingProvenance)
        {
            return;
        }

        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName is nameof(PropertyEntry.Value)
                or nameof(PropertyEntry.Priority)
                or nameof(PropertyEntry.ValueSourceSummary)
                or nameof(PropertyEntry.IsSessionModified)
                or nameof(PropertyEntry.CanRevertSessionChange)
                or nameof(PropertyEntry.ErrorMessage))
        {
            RefreshProvenance(refreshEntry: false, syncEditors: false);
        }
    }

    private void OnMutationEntriesChanged(object? sender, EventArgs e)
    {
        if (_isDisposed || _isExecutingAction || _isRefreshingProvenance)
        {
            return;
        }

        RefreshProvenance(refreshEntry: true, syncEditors: false, invalidateCatalogs: false);
    }

    private void RefreshProvenance(bool refreshEntry, bool syncEditors, bool invalidateCatalogs = false)
    {
        if (_isDisposed || _isRefreshingProvenance)
        {
            return;
        }

        _isRefreshingProvenance = true;
        try
        {
            if (refreshEntry)
            {
                Entry.RefreshValue();
            }

            if (invalidateCatalogs)
            {
                foreach (var editor in _editors)
                {
                    editor.InvalidateCatalog();
                }
            }

            ActionErrorMessage = null;
            _provenance = _target is not null && _property is not null
                ? AvaloniaInternals.GetPropertyValueProvenance(_target, _property, _explorer.SourceLocator, _explorer.SnippetReader)
                : null;
            _lastRecipe = _target is not null && _property is not null
                ? AvaloniaInternals.CaptureLocalExpressionRecipe(_target, _property)
                : null;

            RebuildSourceCollections();
            RaiseProvenanceChanged();

            foreach (var editor in _editors)
            {
                editor.SyncFromProvenance(_provenance, _lastRecipe, resetInputs: syncEditors);
            }

            if (invalidateCatalogs && _activeTab == ValueSourcePopoverTab.Edit)
            {
                ActiveEditor.EnsureCatalogLoaded();
            }
        }
        finally
        {
            _isRefreshingProvenance = false;
        }
    }

    private void ClearDisplayCollections()
    {
        BindingDetailRows.Clear();
        BindingNodes.Clear();
        DynamicResourceDetailRows.Clear();
        TemplateBindingDetailRows.Clear();
        MultiBindingDetailRows.Clear();
        MultiBindingChildren.Clear();
        InheritanceChain.Clear();
        PrecedenceStack.Clear();
    }

    private void RebuildSourceCollections()
    {
        ClearDisplayCollections();

        if (_provenance?.Binding is { } bd)
        {
            BindingDetailRows.Add(new PopoverKeyValueRow("Mode", bd.Mode.ToString()));
            BindingDetailRows.Add(new PopoverKeyValueRow("Trigger", bd.UpdateSourceTrigger.ToString()));
            if (bd.Delay > TimeSpan.Zero)
            {
                BindingDetailRows.Add(new PopoverKeyValueRow("Delay", $"{(int)Math.Round(bd.Delay.TotalMilliseconds)} ms"));
            }

            if (!string.IsNullOrEmpty(bd.StringFormat))
            {
                BindingDetailRows.Add(new PopoverKeyValueRow("StringFormat", bd.StringFormat));
            }

            if (!ReferenceEquals(bd.FallbackValue, AvaloniaProperty.UnsetValue))
            {
                BindingDetailRows.Add(new PopoverKeyValueRow("FallbackValue", PopoverValueFormatting.FormatOptionalValue(bd.FallbackValue)));
            }

            if (!ReferenceEquals(bd.TargetNullValue, AvaloniaProperty.UnsetValue))
            {
                BindingDetailRows.Add(new PopoverKeyValueRow("TargetNullValue", PopoverValueFormatting.FormatOptionalValue(bd.TargetNullValue)));
            }

            if (bd.Converter is { } converter)
            {
                BindingDetailRows.Add(new PopoverKeyValueRow(
                    "Converter",
                    PropertyEntry.FormatTypeName(converter.GetType()),
                    new RelayCommand(() => CloseAndOpenAuxiliaryTarget(converter, PropertyEntry.FormatTypeName(converter.GetType())))));
            }

            foreach (var item in BuildNodeDisplayItems(bd.Nodes))
            {
                BindingNodes.Add(item);
            }
        }

        if (_provenance?.DynamicResource is { } dyn)
        {
            DynamicResourceDetailRows.Add(new PopoverKeyValueRow("Key", dyn.ResourceKeyText));
            DynamicResourceDetailRows.Add(new PopoverKeyValueRow("Provider", dyn.ProviderMatch?.OwnerLabel ?? "(provider not found)"));
            if (dyn.ThemeVariant is { } themeVariant)
            {
                DynamicResourceDetailRows.Add(new PopoverKeyValueRow("Theme", themeVariant.ToString()));
            }

            if (dyn.ProviderMatch?.SourceLocation is { } loc && _explorer.SourceNavigator?.CanOpen(loc) is true)
            {
                DynamicResourceDetailRows.Add(new PopoverKeyValueRow(
                    "Source",
                    loc.DisplayText,
                    new RelayCommand(() => OpenSourceLocation(loc))));
            }
        }

        if (_provenance?.TemplateBinding is { } tb)
        {
            TemplateBindingDetailRows.Add(new PopoverKeyValueRow("Source property", tb.PropertyDisplayName));
            TemplateBindingDetailRows.Add(new PopoverKeyValueRow("Mode", tb.Mode.ToString()));
            TemplateBindingDetailRows.Add(new PopoverKeyValueRow(
                "TemplatedParent",
                tb.TemplatedParent is { } parent ? AvaloniaInternals.FormatElementLabel(parent) : "(none)"));
            if (tb.Converter is { } converter)
            {
                TemplateBindingDetailRows.Add(new PopoverKeyValueRow(
                    "Converter",
                    PropertyEntry.FormatTypeName(converter.GetType()),
                    new RelayCommand(() => CloseAndOpenAuxiliaryTarget(converter, PropertyEntry.FormatTypeName(converter.GetType())))));
            }
        }

        if (_provenance?.MultiBinding is { } mb)
        {
            if (!string.IsNullOrEmpty(mb.StringFormat))
            {
                MultiBindingDetailRows.Add(new PopoverKeyValueRow("StringFormat", mb.StringFormat));
            }

            if (!ReferenceEquals(mb.FallbackValue, AvaloniaProperty.UnsetValue))
            {
                MultiBindingDetailRows.Add(new PopoverKeyValueRow("FallbackValue", PopoverValueFormatting.FormatOptionalValue(mb.FallbackValue)));
            }

            if (!ReferenceEquals(mb.TargetNullValue, AvaloniaProperty.UnsetValue))
            {
                MultiBindingDetailRows.Add(new PopoverKeyValueRow("TargetNullValue", PopoverValueFormatting.FormatOptionalValue(mb.TargetNullValue)));
            }

            if (mb.Converter is { } converter)
            {
                MultiBindingDetailRows.Add(new PopoverKeyValueRow(
                    "Converter",
                    PropertyEntry.FormatTypeName(converter.GetType()),
                    new RelayCommand(() => CloseAndOpenAuxiliaryTarget(converter, PropertyEntry.FormatTypeName(converter.GetType())))));
            }

            foreach (var child in mb.Children)
            {
                var childNodes = child.BindingDetails is { Nodes.Count: > 0 } details
                    ? BuildNodeDisplayItems(details.Nodes)
                    : [];
                MultiBindingChildren.Add(new MultiBindingChildDisplayItem(
                    $"[{child.Index}]",
                    PopoverValueFormatting.FormatExpressionKindLabel(child.Kind),
                    child.XamlText ?? child.Summary,
                    child.IsUnsetValue ? "(unset)" : PropertyEntry.FormatValueSummary(child.CurrentValue),
                    child.ErrorType != BindingErrorType.None || !string.IsNullOrEmpty(child.ErrorMessage),
                    child.ErrorMessage,
                    childNodes,
                    childNodes.Count > 0));
            }
        }

        if (_provenance is { InheritanceChain.Count: > 0 } provWithInheritance)
        {
            foreach (var hop in provWithInheritance.InheritanceChain)
            {
                var capturedElement = hop.Element;
                InheritanceChain.Add(new InheritanceHopDisplayItem(
                    hop.ElementLabel,
                    hop.Priority.ToString(),
                    hop.ExpressionSummary,
                    !string.IsNullOrEmpty(hop.ExpressionSummary),
                    PropertyEntry.FormatValueSummary(hop.Value),
                    hop.IsOrigin,
                    _explorer.CanNavigateToElement,
                    new RelayCommand(() => CloseAndNavigateToElement(capturedElement, _property), () => _explorer.CanNavigateToElement)));
            }
        }

        if (_provenance is { PrecedenceStack.Count: > 0 } provWithStack)
        {
            foreach (var layer in provWithStack.PrecedenceStack)
            {
                var capturedLoc = layer.SourceLocation;
                var canOpen = capturedLoc is not null && _explorer.SourceNavigator?.CanOpen(capturedLoc) is true;
                var text = !string.IsNullOrEmpty(layer.ExpressionText)
                    ? layer.ExpressionText
                    : PropertyEntry.FormatValueSummary(layer.Value);
                PrecedenceStack.Add(new PrecedenceLayerDisplayItem(
                    layer.SourceLabel,
                    layer.SelectorText,
                    !string.IsNullOrEmpty(layer.SelectorText),
                    text,
                    layer.IsWinning,
                    layer.IsActive && !layer.IsWinning,
                    capturedLoc?.DisplayText,
                    canOpen,
                    new RelayCommand(() => OpenSourceLocation(capturedLoc), () => canOpen)));
            }
        }
    }

    private IReadOnlyList<BindingNodeDisplayItem> BuildNodeDisplayItems(IReadOnlyList<PropertyBindingNodeInfo> nodes)
    {
        var items = new List<BindingNodeDisplayItem>(nodes.Count);
        foreach (var node in nodes)
        {
            var nodeElement = node.IsElementNode ? node.Value as AvaloniaObject : null;
            var canSelectInTree = nodeElement is not null && _explorer.CanNavigateToElement;
            var nodeValue = node.Value;
            var canInspectValue = nodeValue is not null && !PropertyEntry.IsLeafValueType(nodeValue.GetType());
            var segmentText = node.SegmentText;

            items.Add(new BindingNodeDisplayItem(
                $"[{node.Index}]",
                node.Kind.ToString(),
                segmentText,
                node.IsUnsetValue ? "(unset)" : PropertyEntry.FormatValueSummary(nodeValue),
                node.ValueType is { } vt ? PropertyEntry.FormatTypeName(vt) : string.Empty,
                node.ValueType is not null,
                node.IsUnsetValue,
                node.IsFailedNode,
                canSelectInTree,
                canInspectValue,
                new RelayCommand(
                    () =>
                    {
                        if (nodeElement is not null)
                        {
                            CloseAndNavigateToElement(nodeElement, property: null);
                        }
                    },
                    () => canSelectInTree),
                new RelayCommand(
                    () =>
                    {
                        if (nodeValue is not null)
                        {
                            CloseAndOpenAuxiliaryTarget(nodeValue, segmentText);
                        }
                    },
                    () => canInspectValue)));
        }

        return items;
    }

    private EditableExpressionKind DetermineDefaultEditableKind()
    {
        if (_provenance?.DynamicResource is not null)
        {
            return EditableExpressionKind.DynamicResource;
        }

        if (_provenance?.TemplateBinding is not null)
        {
            return EditableExpressionKind.TemplateBinding;
        }

        if (_provenance?.MultiBinding is not null)
        {
            return EditableExpressionKind.MultiBinding;
        }

        if (_provenance?.Binding is not null || _provenance?.Observable is not null)
        {
            return EditableExpressionKind.Binding;
        }

        if (_property is not null)
        {
            var effective = Nullable.GetUnderlyingType(_property.PropertyType) ?? _property.PropertyType;
            if (typeof(IBrush).IsAssignableFrom(effective) ||
                effective == typeof(Color) ||
                effective == typeof(Thickness) ||
                effective == typeof(CornerRadius) ||
                effective == typeof(FontFamily) ||
                effective == typeof(ControlTheme))
            {
                return EditableExpressionKind.DynamicResource;
            }
        }

        return EditableExpressionKind.Binding;
    }

    private void ApplyExpression()
    {
        if (!CanEdit)
        {
            return;
        }

        var recipe = ActiveEditor.TryBuildRecipe(out var validationError);
        if (recipe is null)
        {
            EditValidationError = validationError ?? "Invalid expression.";
            return;
        }

        ApplyRecipe(recipe);
    }

    private void ApplyRecipe(PropertyExpressionRecipe recipe)
    {
        _isExecutingAction = true;
        try
        {
            if (!Entry.TryApplyExpression(recipe, out var applyError))
            {
                EditValidationError = applyError ?? "Failed to apply expression.";
                return;
            }

            EditValidationError = null;
            _pane.NotifyEntryValueSourceMutated();
            RefreshProvenance(refreshEntry: false, syncEditors: true);
        }
        finally
        {
            _isExecutingAction = false;
        }
    }

    private void ClearLocalOverride()
    {
        _isExecutingAction = true;
        try
        {
            if (!Entry.TryRestoreBindingTarget())
            {
                ActionErrorMessage = Entry.ErrorMessage;
                return;
            }

            _pane.NotifyEntryValueSourceMutated();
            RefreshProvenance(refreshEntry: false, syncEditors: false);
        }
        finally
        {
            _isExecutingAction = false;
        }
    }

    private void UpdateBindingTarget()
    {
        ExecuteEntryAction(Entry.UpdateBindingTargetCommand, syncEditors: false);
    }

    private void UpdateBindingSource()
    {
        ExecuteEntryAction(Entry.UpdateBindingSourceCommand, syncEditors: false);
    }

    private void DetachExpression()
    {
        if (!Entry.CanDetachBinding)
        {
            return;
        }

        _isExecutingAction = true;
        try
        {
            Entry.DetachBinding(keepCurrentValue: true);
            CompleteEntryAction(syncEditors: true);
        }
        finally
        {
            _isExecutingAction = false;
        }
    }

    private void ClearPropertyValue()
    {
        if (!Entry.CanClearValue)
        {
            return;
        }

        _isExecutingAction = true;
        try
        {
            Entry.ClearValue();
            CompleteEntryAction(syncEditors: true);
        }
        finally
        {
            _isExecutingAction = false;
        }
    }

    private void ExecuteEntryAction(RelayCommand command, bool syncEditors)
    {
        if (!command.CanExecute(null))
        {
            return;
        }

        _isExecutingAction = true;
        try
        {
            command.Execute(null);
            CompleteEntryAction(syncEditors);
        }
        finally
        {
            _isExecutingAction = false;
        }
    }

    private void CompleteEntryAction(bool syncEditors)
    {
        var error = Entry.ErrorMessage;
        _pane.NotifyEntryValueSourceMutated();
        RefreshProvenance(refreshEntry: false, syncEditors);
        ActionErrorMessage = error;
    }

    private void CopyExpression()
    {
        var text = ExpressionCopyText;
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        CopyXamlFeedback.CopyAsync(_explorer.ClipboardProvider?.Invoke(), text, "Failed to copy property expression.")
            .Detach("Failed to copy property expression.");
    }

    private void CopyProvenanceForAi()
    {
        if (_provenance is null || _explorer.AiExportService is not { } aiExport)
        {
            return;
        }

        var result = aiExport.ExportPropertyProvenance(Entry, _provenance);
        CopyProvenanceFeedback.CopyAiResultAsync(_explorer.ClipboardProvider?.Invoke(), result, "Failed to copy property provenance.")
            .Detach("Failed to copy property provenance.");
    }

    private void RevealInResources()
    {
        if (_provenance?.DynamicResource?.ResourceKey is not { } resourceKey || !_explorer.CanRevealResource)
        {
            return;
        }

        var explorer = _explorer;
        var target = _pane.Target;
        if (!_isPinnedWindow)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        explorer.RevealResource(target, resourceKey);
    }

    private void JumpToResourceHost()
    {
        if (_provenance?.DynamicResource?.ProviderMatch?.OwnerHost is { } host and (Visual or StyledElement or Application))
        {
            CloseAndNavigateToElement(host, property: null);
        }
    }

    private void JumpToTemplatedParent()
    {
        if (_provenance?.TemplateBinding?.TemplatedParent is { } parent)
        {
            CloseAndNavigateToElement(parent, property: null);
        }
    }

    private void InspectTemplateParentProperty()
    {
        if (_provenance?.TemplateBinding is { TemplatedParent: { } parent, SourceProperty: { } sourceProp })
        {
            CloseAndNavigateToElement(parent, sourceProp);
        }
    }

    private void InspectObservable()
    {
        if (_provenance?.Observable?.ObservableInstance is { } obs)
        {
            CloseAndOpenAuxiliaryTarget(obs, _provenance.Observable.ObservableTypeName);
        }
    }

    private void GoToXamlHintSource()
    {
        OpenSourceLocation(_provenance?.XamlSourceHint?.SourceLocation);
    }

    private void OpenSourceLocation(SourceLocation? location)
    {
        if (location is not null && _explorer.SourceNavigator?.CanOpen(location) is true)
        {
            _explorer.SourceNavigator.Open(location);
        }
    }

    private void CloseAndNavigateToElement(object target, AvaloniaProperty? property)
    {
        var explorer = _explorer;
        if (!explorer.CanNavigateToElement)
        {
            return;
        }

        if (!_isPinnedWindow)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        explorer.NavigateToElement(target, property);
    }

    private void CloseAndOpenAuxiliaryTarget(object target, string label)
    {
        var explorer = _explorer;
        var pane = _pane.IsDisposed ? explorer.CurrentFrame : _pane;
        if (pane is null)
        {
            return;
        }

        if (!_isPinnedWindow)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        explorer.OpenAuxiliaryTarget(pane, target, label);
    }

    private void RaiseProvenanceChanged()
    {
        RaisePropertyChanged(nameof(BindingErrorMessage));
        RaisePropertyChanged(nameof(HasBindingErrorBanner));
        RaisePropertyChanged(nameof(ShowStyleOverrideNotice));
        RaisePropertyChanged(nameof(CanCopyExpression));
        RaisePropertyChanged(nameof(ExpressionCopyText));
        RaisePropertyChanged(nameof(HasBindingDetails));
        RaisePropertyChanged(nameof(BindingKindLabel));
        RaisePropertyChanged(nameof(BindingXamlText));
        RaisePropertyChanged(nameof(HasBindingNodes));
        RaisePropertyChanged(nameof(HasDynamicResourceDetails));
        RaisePropertyChanged(nameof(DynamicResourceIsResolved));
        RaisePropertyChanged(nameof(DynamicResourceStatusText));
        RaisePropertyChanged(nameof(CanRevealInResources));
        RaisePropertyChanged(nameof(CanJumpToResourceHost));
        RaisePropertyChanged(nameof(HasTemplateBindingDetails));
        RaisePropertyChanged(nameof(CanJumpToTemplatedParent));
        RaisePropertyChanged(nameof(CanInspectTemplateParentProperty));
        RaisePropertyChanged(nameof(HasMultiBindingDetails));
        RaisePropertyChanged(nameof(HasObservableDetails));
        RaisePropertyChanged(nameof(ObservableTypeName));
        RaisePropertyChanged(nameof(CanInspectObservable));
        RaisePropertyChanged(nameof(HasInheritanceChain));
        RaisePropertyChanged(nameof(HasXamlSourceHint));
        RaisePropertyChanged(nameof(XamlHintRawValue));
        RaisePropertyChanged(nameof(XamlHintSourceDisplay));
        RaisePropertyChanged(nameof(IsStaticResourceHint));
        RaisePropertyChanged(nameof(CanGoToXamlHintSource));
        RaisePropertyChanged(nameof(HasPrecedenceStack));

        SwitchToEditTabCommand.RaiseCanExecuteChanged();
        CopyExpressionCommand.RaiseCanExecuteChanged();
        RaisePropertyChanged(nameof(CanCopyProvenanceForAi));
        CopyProvenanceForAiCommand.RaiseCanExecuteChanged();
        ClearLocalOverrideCommand.RaiseCanExecuteChanged();
        UpdateBindingTargetCommand.RaiseCanExecuteChanged();
        UpdateBindingSourceCommand.RaiseCanExecuteChanged();
        RevealInResourcesCommand.RaiseCanExecuteChanged();
        JumpToResourceHostCommand.RaiseCanExecuteChanged();
        JumpToTemplatedParentCommand.RaiseCanExecuteChanged();
        InspectTemplateParentPropertyCommand.RaiseCanExecuteChanged();
        InspectObservableCommand.RaiseCanExecuteChanged();
        GoToXamlHintSourceCommand.RaiseCanExecuteChanged();
        ApplyExpressionCommand.RaiseCanExecuteChanged();
        RaisePropertyChanged(nameof(ShowDetachButton));
        RaisePropertyChanged(nameof(ShowClearButton));
        DetachCommand.RaiseCanExecuteChanged();
        ClearCommand.RaiseCanExecuteChanged();
    }
}
