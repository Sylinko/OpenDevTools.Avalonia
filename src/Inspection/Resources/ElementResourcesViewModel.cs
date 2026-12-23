using Avalonia.Input.Platform;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;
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
        HasThemeVariant = definition.MatchedThemeVariant is not null;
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

    public string MatchedThemeVariantText { get; }

    public bool HasThemeVariant { get; }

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
            }
        }
    }

    public bool HasSelectedResource => _selectedResource is not null;

    public RelayCommand RefreshCommand { get; }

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

        Resources.ReplaceAll(filtered);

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
