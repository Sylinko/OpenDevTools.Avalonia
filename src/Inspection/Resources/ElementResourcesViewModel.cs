using Avalonia.Input.Platform;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Properties.Collections;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Inspection.Resources;

internal enum ElementResourceScopeFilter
{
    All,
    Local,
    Ancestors,
    Application,
}

internal sealed record ElementResourcesFilterState(
    ElementResourceScopeFilter Scope,
    bool ShowShadowed,
    FilterMatcherState TextFilter)
{
    public static ElementResourcesFilterState Default { get; } = new(
        ElementResourceScopeFilter.All,
        false,
        FilterMatcherState.Default);
}

internal sealed class ElementResourceEntryViewModel
{
    private readonly Func<IClipboard?> _clipboardProvider;
    private readonly ISourceNavigationService? _sourceNavigator;
    private readonly Action<object>? _selectOwnerAction;
    private readonly Action<object, string>? _inspectValueAction;

    public ElementResourceEntryViewModel(
        InspectedResourceDefinition definition,
        Func<IClipboard?> clipboardProvider,
        ISourceNavigationService? sourceNavigator,
        Action<object>? selectOwnerAction,
        Action<object, string>? inspectValueAction)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        _clipboardProvider = clipboardProvider ?? throw new ArgumentNullException(nameof(clipboardProvider));
        _sourceNavigator = sourceNavigator;
        _selectOwnerAction = selectOwnerAction;
        _inspectValueAction = inspectValueAction;

        Key = definition.Key;
        KeyText = definition.KeyText;
        KeyDisplayText = definition.Key is Type keyType
            ? PropertyEntry.FormatTypeName(keyType)
            : definition.KeyText;
        KeyTypeText = definition.Key is Type
            ? "Type"
            : PropertyEntry.FormatTypeName(definition.Key.GetType());
        HasNonStringKey = definition.Key is not string;

        Value = definition.Value;
        ValueSummary = PropertyEntry.FormatValueSummary(definition.Value);
        ValueTypeText = definition.ValueType is { } valueType
            ? PropertyEntry.FormatTypeName(valueType)
            : "(null)";

        PreviewBrush = PropertyEntry.CreateColorPreviewBrush(definition.Value);
        HasColorPreview = PreviewBrush is not null;

        OwnerLabel = definition.OwnerLabel;
        MatchedThemeVariantText = definition.MatchedThemeVariant?.ToString() ?? string.Empty;
        CompactOwnerLabel = FormatCompactOwnerLabel(definition.OwnerLabel, definition.MatchedThemeVariant);

        ScopeTier = definition.ScopeTier;
        ScopeTierLabel = definition.ScopeTier switch
        {
            ResourceScopeTier.Local => "Local",
            ResourceScopeTier.Ancestor => "Ancestor",
            ResourceScopeTier.Application => "App",
            _ => definition.ScopeTier.ToString(),
        };
        IsLocalTier = definition.IsOwnedByTarget;
        GroupKey = $"{definition.HostDepth}|{CompactOwnerLabel}";
        GroupHeaderText = definition.IsOwnedByTarget
            ? $"Local ({CompactOwnerLabel})"
            : CompactOwnerLabel;

        IsShadowed = definition.IsShadowed;
        ShadowedByOwnerLabel = definition.ShadowedByOwnerLabel;
        ShadowedInfoText = definition.IsShadowed
            ? $"Shadowed by {definition.ShadowedByOwnerLabel}"
            : string.Empty;
        RowOpacity = definition.IsShadowed ? 0.62 : 1.0;

        SourceLocationDisplay = definition.SourceLocation?.DisplayText ?? string.Empty;
        CanGoToSource = definition.SourceLocation is { } location && _sourceNavigator?.CanOpen(location) is true;
        CanSelectOwner = definition.OwnerHost is Visual or StyledElement or Application && _selectOwnerAction is not null;
        CanInspectValue = definition.Value is not null &&
                          !PropertyEntry.IsLeafValueType(definition.Value.GetType()) &&
                          _inspectValueAction is not null;

        DynamicResourceXamlText = new DynamicResourceRecipe(definition.Key).FormatMarkupExtension();

        SearchText = $"{KeyDisplayText} {KeyText} {ValueSummary} {ValueTypeText} {OwnerLabel} {ScopeTierLabel} {MatchedThemeVariantText} {SourceLocationDisplay}";

        CopyKeyCommand = new RelayCommand(CopyKey, () => !string.IsNullOrEmpty(KeyText));
        CopyDynamicResourceCommand = new RelayCommand(CopyDynamicResource, () => !string.IsNullOrEmpty(DynamicResourceXamlText));
        CopyValueCommand = new RelayCommand(CopyValue, () => !string.IsNullOrEmpty(ValueSummary));
        InspectValueCommand = new RelayCommand(InspectValue, () => CanInspectValue);
        SelectOwnerCommand = new RelayCommand(SelectOwner, () => CanSelectOwner);
        GoToSourceCommand = new RelayCommand(GoToSource, () => CanGoToSource);
    }

    public InspectedResourceDefinition Definition { get; }

    public object Key { get; }

    public string KeyText { get; }

    public string KeyDisplayText { get; }

    public string KeyTypeText { get; }

    public bool HasNonStringKey { get; }

    public object? Value { get; }

    public string ValueSummary { get; }

    public string ValueTypeText { get; }

    public ISolidColorBrush? PreviewBrush { get; }

    public bool HasColorPreview { get; }

    public string OwnerLabel { get; }

    public string CompactOwnerLabel { get; }

    public ResourceScopeTier ScopeTier { get; }

    public string ScopeTierLabel { get; }

    public bool IsLocalTier { get; }

    public string GroupKey { get; }

    public string GroupHeaderText { get; }

    public bool IsFirstInGroup { get; internal set; }

    public bool IsFirstVisibleGroup { get; internal set; }

    public bool ShowGroupHeader => IsFirstInGroup;

    public string GroupCountText { get; internal set; } = string.Empty;

    public bool IsAlternateRow { get; internal set; }

    public string MatchedThemeVariantText { get; }

    public bool IsShadowed { get; }

    public string? ShadowedByOwnerLabel { get; }

    public string ShadowedInfoText { get; }

    public double RowOpacity { get; }

    public string SourceLocationDisplay { get; }

    public bool CanGoToSource { get; }

    public bool CanSelectOwner { get; }

    public bool CanInspectValue { get; }

    public string DynamicResourceXamlText { get; }

    public string SearchText { get; }

    public RelayCommand CopyKeyCommand { get; }

    public RelayCommand CopyDynamicResourceCommand { get; }

    public RelayCommand CopyValueCommand { get; }

    public RelayCommand InspectValueCommand { get; }

    public RelayCommand SelectOwnerCommand { get; }

    public RelayCommand GoToSourceCommand { get; }

    private void CopyKey() => CopyText(KeyText, "Failed to copy resource key.");

    private void CopyDynamicResource() => CopyText(DynamicResourceXamlText, "Failed to copy DynamicResource markup.");

    private void CopyValue() => CopyText(ValueSummary, "Failed to copy resource value.");

    private void CopyText(string text, string errorContext)
    {
        if (_clipboardProvider() is { } clipboard && !string.IsNullOrEmpty(text))
        {
            clipboard.SetTextAsync(text).Detach(errorContext);
        }
    }

    private void InspectValue()
    {
        if (CanInspectValue && Value is not null && _inspectValueAction is not null)
        {
            _inspectValueAction(Value, KeyDisplayText);
        }
    }

    private void SelectOwner()
    {
        if (CanSelectOwner && Definition.OwnerHost is not null && _selectOwnerAction is not null)
        {
            _selectOwnerAction(Definition.OwnerHost);
        }
    }

    private void GoToSource()
    {
        if (CanGoToSource && Definition.SourceLocation is { } location)
        {
            _sourceNavigator?.Open(location);
        }
    }

    private static string FormatCompactOwnerLabel(string ownerLabel, ThemeVariant? matchedThemeVariant)
    {
        var result = ownerLabel;
        if (matchedThemeVariant is not null)
        {
            var suffix = $" ({matchedThemeVariant})";
            if (result.EndsWith(suffix, StringComparison.Ordinal))
            {
                result = result[..^suffix.Length];
            }
        }

        if (string.Equals(result, "App.Resources", StringComparison.Ordinal))
        {
            return "App";
        }

        return result;
    }
}

internal sealed class ElementResourcesViewModel : ActivatableViewModel
{
    public const double DefaultKeyColumnWidth = 220.0;
    public const double MinKeyColumnWidth = 110.0;
    public const double MaxKeyColumnWidth = 480.0;

    private static readonly TimeSpan RefreshThrottleInterval = TimeSpan.FromMilliseconds(120);

    private readonly AvaloniaObject _target;
    private readonly DevToolsSession _session;
    private readonly Func<IClipboard?> _clipboardProvider;
    private readonly Action<object>? _selectOwnerAction;
    private readonly Action<object, string>? _inspectValueAction;
    private readonly LiveRefreshScheduler _refreshScheduler;
    private readonly List<ElementResourceEntryViewModel> _allEntries = [];

    private ElementResourceScopeFilter _scope;
    private bool _showShadowed;
    private bool _hasLoaded;
    private bool _suppressFilterChanged;
    private string _effectiveThemeVariantText = string.Empty;
    private string _summaryText = "0 resources";
    private string _emptyStateText = "Open Resources tab to inspect scoped resources";
    private ElementResourceEntryViewModel? _selectedResource;
    private PropertyEntry? _selectedResourceEditorEntry;
    private IPropertyEditorProvider? _selectedResourceEditorProvider;
    private IResourceDictionary? _selectedResourceEditorDictionary;
    private object? _selectedResourceEditorKey;
    private Type? _selectedResourceEditorType;
    private string _selectedResourceEditScopeNote = string.Empty;
    private string? _actionErrorMessage;
    private bool _isApplyingLocalEdit;

    public ElementResourcesViewModel(
        AvaloniaObject target,
        DevToolsSession session,
        Func<IClipboard?> clipboardProvider,
        Action<object>? selectOwnerAction = null,
        Action<object, string>? inspectValueAction = null,
        ElementResourcesFilterState? initialFilterState = null,
        bool isInitiallyActive = false)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _clipboardProvider = clipboardProvider ?? throw new ArgumentNullException(nameof(clipboardProvider));
        _selectOwnerAction = selectOwnerAction;
        _inspectValueAction = inspectValueAction;

        var state = initialFilterState ?? ElementResourcesFilterState.Default;
        _scope = state.Scope;
        _showShadowed = state.ShowShadowed;

        Filter = new FilterMatcher();
        Filter.ApplyState(state.TextFilter, notify: false);
        Filter.FilterChanged += OnFilterChanged;
        LifetimeDisposables.Add(Disposable.Create(() => Filter.FilterChanged -= OnFilterChanged));

        _refreshScheduler = new LiveRefreshScheduler(
            RefreshSnapshot,
            _session.RefreshHold,
            RefreshThrottleInterval,
            priority: DispatcherPriority.Background,
            canRefresh: () => IsViewActive && !IsDisposed);
        LifetimeDisposables.Add(_refreshScheduler);

        RefreshCommand = new RelayCommand(RefreshSnapshot);
        RevertSelectedResourceCommand = new RelayCommand(RevertSelectedResource, () => CanRevertSelectedResource);
        OverrideLocallyCommand = new RelayCommand(OverrideLocally, () => CanOverrideLocally);

        if (isInitiallyActive)
        {
            IsViewActive = true;
        }
    }

    public FilterMatcher Filter { get; }

    public BulkObservableCollection<ElementResourceEntryViewModel> Resources { get; } = [];

    public ElementResourceScopeFilter Scope
    {
        get => _scope;
        set
        {
            if (SetProperty(ref _scope, value) && _hasLoaded)
            {
                ApplyFilter();
            }
        }
    }

    public bool ShowShadowed
    {
        get => _showShadowed;
        set
        {
            if (SetProperty(ref _showShadowed, value) && _hasLoaded)
            {
                ApplyFilter();
            }
        }
    }

    public string EffectiveThemeVariantText
    {
        get => _effectiveThemeVariantText;
        private set => SetProperty(ref _effectiveThemeVariantText, value);
    }

    public double KeyColumnWidth
    {
        get;
        set => SetProperty(ref field, Math.Clamp(value, MinKeyColumnWidth, MaxKeyColumnWidth));
    } = DefaultKeyColumnWidth;

    public IReadOnlyList<(string Title, int Count, ElementResourceEntryViewModel FirstEntry)> GetVisibleGroups()
    {
        var groups = new List<(string Title, int Count, ElementResourceEntryViewModel FirstEntry)>();
        string? currentKey = null;
        string? currentTitle = null;
        ElementResourceEntryViewModel? currentFirst = null;
        var currentCount = 0;

        foreach (var entry in Resources)
        {
            if (currentKey is null || !string.Equals(entry.GroupKey, currentKey, StringComparison.Ordinal))
            {
                if (currentTitle is not null && currentFirst is not null)
                {
                    groups.Add((currentTitle, currentCount, currentFirst));
                }

                currentKey = entry.GroupKey;
                currentTitle = entry.GroupHeaderText;
                currentFirst = entry;
                currentCount = 1;
            }
            else
            {
                currentCount++;
            }
        }

        if (currentTitle is not null && currentFirst is not null)
        {
            groups.Add((currentTitle, currentCount, currentFirst));
        }

        return groups;
    }

    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    public bool HasNoResources => Resources.Count == 0;

    public string EmptyStateText
    {
        get => _emptyStateText;
        private set => SetProperty(ref _emptyStateText, value);
    }

    public ElementResourceEntryViewModel? SelectedResource
    {
        get => _selectedResource;
        set
        {
            if (SetProperty(ref _selectedResource, value))
            {
                RaisePropertyChanged(nameof(HasSelectedResource));
                RaisePropertyChanged(nameof(CanOverrideLocally));
                OverrideLocallyCommand.RaiseCanExecuteChanged();
                SyncSelectedResourceEditor(value);
            }
        }
    }

    public bool HasSelectedResource => _selectedResource is not null;

    public PropertyEntry? SelectedResourceEditorEntry => _selectedResourceEditorEntry;

    public bool CanEditSelectedResource =>
        _selectedResourceEditorEntry is not null && _selectedResourceEditorProvider is not null;

    public string SelectedResourceEditScopeNote => _selectedResourceEditScopeNote;

    public bool HasSelectedResourceEditScopeNote => !string.IsNullOrEmpty(_selectedResourceEditScopeNote);

    public bool CanRevertSelectedResource => _selectedResourceEditorEntry?.CanRevertSessionChange is true;

    public bool CanOverrideLocally =>
        _selectedResource is { IsLocalTier: false } &&
        _target is StyledElement { Resources.IsReadOnly: false };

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

    public RelayCommand RefreshCommand { get; }

    public RelayCommand RevertSelectedResourceCommand { get; }

    public RelayCommand OverrideLocallyCommand { get; }

    public Control? CreateSelectedResourceEditorControl()
    {
        if (_selectedResourceEditorEntry is not { } entry || _selectedResourceEditorProvider is null)
        {
            return null;
        }

        var context = new PropertyEditorContext(
            entry,
            Explorer: null,
            () => _selectedResource?.InspectValueCommand.Execute(null),
            value =>
            {
                _isApplyingLocalEdit = true;
                try
                {
                    var success = entry.TrySetValue(value, out var error);
                    if (success)
                    {
                        RaiseRevertStateChanged();
                        RefreshSnapshot();
                    }

                    return (success, error);
                }
                finally
                {
                    _isApplyingLocalEdit = false;
                }
            },
            ClipboardProvider: _clipboardProvider);

        return _selectedResourceEditorProvider.CreateInlineEditor(context);
    }

    public event EventHandler<ElementResourceEntryViewModel>? FocusEntryRequested;

    public ElementResourcesFilterState CaptureFilterState()
    {
        return new ElementResourcesFilterState(_scope, _showShadowed, Filter.CaptureState());
    }

    public void RefreshSnapshot()
    {
        if (IsDisposed)
        {
            return;
        }

        _refreshScheduler.CancelPending();
        _hasLoaded = true;
        var previousSelected = _selectedResource;

        var snapshot = ResourceScopeResolver.InspectScopedResources(
            _target,
            sourceLocator: _session.SourceLocator);

        EffectiveThemeVariantText = snapshot.EffectiveThemeVariant.ToString();

        _allEntries.Clear();
        foreach (var definition in snapshot.Definitions)
        {
            _allEntries.Add(new ElementResourceEntryViewModel(
                definition,
                _clipboardProvider,
                _session.SourceNavigationService,
                _selectOwnerAction,
                _inspectValueAction));
        }

        _allEntries.Sort(static (left, right) =>
        {
            var depthCompare = left.Definition.HostDepth.CompareTo(right.Definition.HostDepth);
            if (depthCompare != 0)
            {
                return depthCompare;
            }

            var ownerCompare = StringComparer.OrdinalIgnoreCase.Compare(left.CompactOwnerLabel, right.CompactOwnerLabel);
            if (ownerCompare != 0)
            {
                return ownerCompare;
            }

            var shadowedCompare = left.IsShadowed.CompareTo(right.IsShadowed);
            if (shadowedCompare != 0)
            {
                return shadowedCompare;
            }

            return StringComparer.OrdinalIgnoreCase.Compare(left.KeyDisplayText, right.KeyDisplayText);
        });

        ApplyFilter(previousSelected);
    }

    public void FocusResourceKey(object resourceKey)
    {
        if (IsDisposed)
        {
            return;
        }

        EnsureLoaded();

        var match = _allEntries.FirstOrDefault(e => Equals(e.Key, resourceKey) && !e.IsShadowed)
                    ?? _allEntries.FirstOrDefault(e => Equals(e.Key, resourceKey));
        if (match is null)
        {
            return;
        }

        if (!Resources.Contains(match))
        {
            var needsReapply = false;
            if (_scope != ElementResourceScopeFilter.All)
            {
                _scope = ElementResourceScopeFilter.All;
                RaisePropertyChanged(nameof(Scope));
                needsReapply = true;
            }

            if (match.IsShadowed && !_showShadowed)
            {
                _showShadowed = true;
                RaisePropertyChanged(nameof(ShowShadowed));
                needsReapply = true;
            }

            if (Filter.HasActiveFilter && !Filter.Matches(match.SearchText))
            {
                _suppressFilterChanged = true;
                try
                {
                    Filter.FilterText = string.Empty;
                }
                finally
                {
                    _suppressFilterChanged = false;
                }

                needsReapply = true;
            }

            if (needsReapply)
            {
                ApplyFilter(match);
            }
        }

        SelectedResource = match;
        FocusEntryRequested?.Invoke(this, match);
    }

    protected override void OnActivated(CompositeDisposable activeDisposables)
    {
        RefreshSnapshot();

        if (_target is StyledElement styled)
        {
            styled.ResourcesChanged += OnResourcesChanged;
            styled.ActualThemeVariantChanged += OnThemeVariantChanged;
            activeDisposables.Add(Disposable.Create(() =>
            {
                styled.ResourcesChanged -= OnResourcesChanged;
                styled.ActualThemeVariantChanged -= OnThemeVariantChanged;
            }));
        }
        else if (_target is IResourceHost host)
        {
            host.ResourcesChanged += OnResourcesChanged;
            activeDisposables.Add(Disposable.Create(() => host.ResourcesChanged -= OnResourcesChanged));
        }

        if (Application.Current is { } app && !ReferenceEquals(app, _target))
        {
            app.ResourcesChanged += OnResourcesChanged;
            app.ActualThemeVariantChanged += OnThemeVariantChanged;
            activeDisposables.Add(Disposable.Create(() =>
            {
                app.ResourcesChanged -= OnResourcesChanged;
                app.ActualThemeVariantChanged -= OnThemeVariantChanged;
            }));
        }

        _session.MutationRecorder.EntriesChanged += OnMutationEntriesChanged;
        activeDisposables.Add(Disposable.Create(() =>
            _session.MutationRecorder.EntriesChanged -= OnMutationEntriesChanged));
    }

    protected override void OnDisposing()
    {
        ClearSelectedResourceEditor();
    }

    private void OnMutationEntriesChanged(object? sender, EventArgs e)
    {
        if (_isApplyingLocalEdit || IsDisposed)
        {
            return;
        }

        _selectedResourceEditorEntry?.SyncSessionModifiedState();
        RaiseRevertStateChanged();
        _refreshScheduler.Request();
    }

    private void RevertSelectedResource()
    {
        if (_selectedResourceEditorEntry is not { } entry || !entry.CanRevertSessionChange)
        {
            return;
        }

        _isApplyingLocalEdit = true;
        try
        {
            entry.RevertSessionChange();
            RaiseRevertStateChanged();
            RefreshSnapshot();
        }
        finally
        {
            _isApplyingLocalEdit = false;
        }
    }

    private void OverrideLocally()
    {
        if (_selectedResource is not { IsLocalTier: false } selected ||
            _target is not StyledElement styledTarget)
        {
            return;
        }

        if (styledTarget.Resources.IsReadOnly)
        {
            ActionErrorMessage = "Local resource dictionary is read-only.";
            UpdateScopeNote($"Override failed: {ActionErrorMessage}");
            return;
        }

        var localValue = selected.Value is ISolidColorBrush solid
            ? new SolidColorBrush(solid.Color, solid.Opacity)
            : selected.Value;
        var ownerLabel = $"{AvaloniaInternals.FormatElementLabel(styledTarget)}.Resources";
        var keyToken = PropertyPathResolver.FormatDictionaryKeyToken(selected.Key);

        _isApplyingLocalEdit = true;
        try
        {
            var existedLocally = styledTarget.Resources.TryGetValue(selected.Key, out var oldLocalValue);
            styledTarget.Resources[selected.Key] = localValue;
            ActionErrorMessage = null;
            _session.MutationRecorder.RecordMutation(
                new PropertyMutationRecord(
                    styledTarget.Resources,
                    $"{ownerLabel}{keyToken}",
                    selected.KeyText,
                    null,
                    existedLocally ? oldLocalValue : null,
                    localValue,
                    DateTimeOffset.Now,
                    RootTarget: styledTarget,
                    EntryKind: PropertyEntryKind.DictionaryEntry,
                    MutationKind: existedLocally ? PropertyMutationKind.SetValue : PropertyMutationKind.DictionaryAdd,
                    DictionaryKey: selected.Key,
                    ResourceOwnerLabel: ownerLabel));

            RefreshSnapshot();
            FocusResourceKey(selected.Key);
            RaiseRevertStateChanged();
        }
        catch (Exception ex)
        {
            ActionErrorMessage = (ex.InnerException ?? ex).Message;
            UpdateScopeNote($"Override failed: {ActionErrorMessage}");
        }
        finally
        {
            _isApplyingLocalEdit = false;
        }
    }

    private void SyncSelectedResourceEditor(ElementResourceEntryViewModel? selected)
    {
        if (selected is null)
        {
            ClearSelectedResourceEditor();
            return;
        }

        var dictionary = selected.Definition.Dictionary;
        if (dictionary is null || dictionary.IsReadOnly)
        {
            SetEditorState(null, null, null, null, null, dictionary is null ? string.Empty : "Read-only resource dictionary");
            return;
        }

        var rawValueType = selected.Value?.GetType() ?? typeof(object);
        var editorValueType = typeof(IBrush).IsAssignableFrom(rawValueType)
            ? typeof(IBrush)
            : rawValueType;
        var scopeNote = selected.IsLocalTier
            ? "Edits local resource on this element"
            : $"Edits {selected.OwnerLabel} — updates all DynamicResource consumers";

        // Reuse the existing PropertyEntry when editing the same dictionary key and compatible value type
        // so open inline flyouts (such as DevColorPicker / BrushEditorView) stay alive across RefreshSnapshot().
        if (_selectedResourceEditorEntry is not null &&
            ReferenceEquals(_selectedResourceEditorDictionary, dictionary) &&
            Equals(_selectedResourceEditorKey, selected.Key) &&
            (_selectedResourceEditorType == editorValueType ||
             (_selectedResourceEditorType is not null && _selectedResourceEditorType.IsAssignableFrom(editorValueType)) ||
             (_isApplyingLocalEdit && selected.Value is null && _selectedResourceEditorType is { IsValueType: false })))
        {
            _selectedResourceEditorEntry.RefreshValue();
            _selectedResourceEditorEntry.SyncSessionModifiedState();
            UpdateScopeNote(scopeNote);
            RaiseRevertStateChanged();
            return;
        }

        var adapter = CollectionAdapterRegistry.TryCreate(dictionary);
        if (adapter is null)
        {
            SetEditorState(null, null, null, null, null, "Read-only resource");
            return;
        }

        var ownerLabel = selected.OwnerLabel;
        var keyToken = PropertyPathResolver.FormatDictionaryKeyToken(selected.Key);
        var rootTarget = selected.Definition.OwnerHost ?? _target;
        var entry = new PropertyEntry(
            dictionary,
            new PropertyEntryDescriptor(
                new PropertyEntryKey(PropertyEntryKind.DictionaryEntry, selected.KeyText),
                PropertyEntryKind.DictionaryEntry,
                selected.KeyText,
                "Resources",
                editorValueType,
                IsReadOnly: false,
                IsNonPublic: false,
                IsAttached: false,
                DictionaryKey: selected.Key,
                RootTarget: rootTarget,
                CollectionAdapter: adapter,
                CollectionKey: selected.Key,
                HasComplexKey: selected.HasNonStringKey,
                ResourceOwnerLabel: ownerLabel,
                ResourceThemeVariant: selected.Definition.MatchedThemeVariant),
            new PropertyEntryCallbacks(
                _ => $"{ownerLabel}{keyToken}",
                _session.MutationRecorder,
                _ => selected.InspectValueCommand.Execute(null),
                static _ => { },
                CopyTextRequested: text =>
                {
                    if (_clipboardProvider() is { } clipboard && !string.IsNullOrEmpty(text))
                    {
                        clipboard.SetTextAsync(text).Detach("Failed to copy resource value.");
                    }
                }));

        var provider = _session.EditorRegistry.Resolve(entry);
        if (!provider.SupportsEmbeddedInlineEdit)
        {
            SetEditorState(null, null, null, null, null, "Inspect value to edit complex resource");
            return;
        }

        SetEditorState(entry, provider, dictionary, selected.Key, editorValueType, scopeNote);
    }

    private void ClearSelectedResourceEditor()
    {
        SetEditorState(null, null, null, null, null, string.Empty);
    }

    private void SetEditorState(
        PropertyEntry? entry,
        IPropertyEditorProvider? provider,
        IResourceDictionary? dictionary,
        object? key,
        Type? valueType,
        string scopeNote)
    {
        var changed = !ReferenceEquals(_selectedResourceEditorEntry, entry) ||
                      !ReferenceEquals(_selectedResourceEditorProvider, provider);

        _selectedResourceEditorEntry = entry;
        _selectedResourceEditorProvider = provider;
        _selectedResourceEditorDictionary = dictionary;
        _selectedResourceEditorKey = key;
        _selectedResourceEditorType = valueType;
        UpdateScopeNote(scopeNote);

        if (changed)
        {
            RaisePropertyChanged(nameof(SelectedResourceEditorEntry));
            RaisePropertyChanged(nameof(CanEditSelectedResource));
        }

        RaiseRevertStateChanged();
    }

    private void UpdateScopeNote(string scopeNote)
    {
        if (SetProperty(ref _selectedResourceEditScopeNote, scopeNote, nameof(SelectedResourceEditScopeNote)))
        {
            RaisePropertyChanged(nameof(HasSelectedResourceEditScopeNote));
        }
    }

    private void RaiseRevertStateChanged()
    {
        RaisePropertyChanged(nameof(CanRevertSelectedResource));
        RevertSelectedResourceCommand.RaiseCanExecuteChanged();
    }

    private void EnsureLoaded()
    {
        if (!_hasLoaded)
        {
            RefreshSnapshot();
        }
    }

    private void OnResourcesChanged(object? sender, ResourcesChangedEventArgs e)
    {
        _refreshScheduler.Request();
    }

    private void OnThemeVariantChanged(object? sender, EventArgs e)
    {
        _refreshScheduler.Request();
    }

    private void OnFilterChanged(object? sender, EventArgs e)
    {
        if (!_suppressFilterChanged && _hasLoaded)
        {
            ApplyFilter();
        }
    }

    private void ApplyFilter(ElementResourceEntryViewModel? preferredSelection = null)
    {
        var previous = preferredSelection ?? _selectedResource;
        var filtered = new List<ElementResourceEntryViewModel>(_allEntries.Count);
        var shadowedCount = 0;

        foreach (var entry in _allEntries)
        {
            if (entry.IsShadowed)
            {
                shadowedCount++;
                if (!_showShadowed)
                {
                    continue;
                }
            }

            if (!MatchesScope(entry))
            {
                continue;
            }

            if (Filter.HasActiveFilter && !Filter.Matches(entry.SearchText))
            {
                continue;
            }

            filtered.Add(entry);
        }

        // Compute contiguous group headers, counts, and per-group zebra stripes.
        var i = 0;
        var isFirstVisible = true;
        while (i < filtered.Count)
        {
            var groupKey = filtered[i].GroupKey;
            var groupEnd = i + 1;
            while (groupEnd < filtered.Count && string.Equals(filtered[groupEnd].GroupKey, groupKey, StringComparison.Ordinal))
            {
                groupEnd++;
            }

            var groupCount = groupEnd - i;
            var countText = groupCount.ToString(CultureInfo.InvariantCulture);
            for (var j = i; j < groupEnd; j++)
            {
                var item = filtered[j];
                var isFirst = j == i;
                item.IsFirstInGroup = isFirst;
                item.IsFirstVisibleGroup = isFirst && isFirstVisible;
                item.GroupCountText = isFirst ? countText : string.Empty;
                item.IsAlternateRow = (j - i) % 2 == 1;
            }

            isFirstVisible = false;
            i = groupEnd;
        }

        Resources.ReplaceAll(filtered);

        var previousRef = _selectedResource;
        if (previous is not null)
        {
            SelectedResource = filtered.FirstOrDefault(e =>
                Equals(e.Key, previous.Key) &&
                string.Equals(e.OwnerLabel, previous.OwnerLabel, StringComparison.Ordinal) &&
                ReferenceEquals(e.Definition.Dictionary, previous.Definition.Dictionary) &&
                e.IsShadowed == previous.IsShadowed);
        }
        else
        {
            SelectedResource = null;
        }

        if (ReferenceEquals(previousRef, _selectedResource))
        {
            SyncSelectedResourceEditor(_selectedResource);
        }

        var visibleTotal = _showShadowed ? _allEntries.Count : _allEntries.Count - shadowedCount;
        if (_allEntries.Count == 0)
        {
            SummaryText = "0 resources";
            EmptyStateText = "No resources in scope";
        }
        else if (filtered.Count == visibleTotal &&
                 _scope == ElementResourceScopeFilter.All &&
                 !Filter.HasActiveFilter)
        {
            SummaryText = shadowedCount > 0
                ? $"{filtered.Count} resources ({shadowedCount} shadowed)"
                : $"{filtered.Count} resources";
            EmptyStateText = string.Empty;
        }
        else
        {
            SummaryText = shadowedCount > 0 && !_showShadowed
                ? $"{filtered.Count} / {visibleTotal} ({shadowedCount} shadowed)"
                : $"{filtered.Count} / {_allEntries.Count}";
            EmptyStateText = "No resources match the current filter";
        }

        RaisePropertyChanged(nameof(HasNoResources));
    }

    private bool MatchesScope(ElementResourceEntryViewModel entry)
    {
        return _scope switch
        {
            ElementResourceScopeFilter.Local => entry.Definition.IsOwnedByTarget,
            ElementResourceScopeFilter.Ancestors => entry.ScopeTier == ResourceScopeTier.Ancestor,
            ElementResourceScopeFilter.Application => entry.ScopeTier == ResourceScopeTier.Application,
            _ => true,
        };
    }
}
