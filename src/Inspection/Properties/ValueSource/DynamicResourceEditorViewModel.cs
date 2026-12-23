using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Inspection.Properties.ValueSource;

internal sealed class DynamicResourceEditorViewModel : ObservableObject, IExpressionEditorViewModel
{
    private readonly AvaloniaObject? _target;
    private readonly AvaloniaProperty? _property;
    private readonly PropertiesExplorerViewModel _explorer;
    private readonly Action<SourceLocation?> _openSourceAction;
    private readonly Action<PropertyExpressionRecipe> _applyRecipeAction;
    private readonly Action _clearValidationError;

    private List<ScopedResourceDisplayItem> _allScopedResources = [];
    private bool _catalogLoaded;
    private bool _isSyncingSelection;
    private bool _isResourceFilterActive;
    private object? _selectedScopedResourceKey;
    private string _resourceKeyInput = string.Empty;
    private bool _showOnlyCompatibleResources = true;
    private ScopedResourceDisplayItem? _selectedScopedResource;

    public DynamicResourceEditorViewModel(
        AvaloniaObject? target,
        AvaloniaProperty? property,
        PropertiesExplorerViewModel explorer,
        Action<SourceLocation?> openSourceAction,
        Action<PropertyExpressionRecipe> applyRecipeAction,
        Action clearValidationError)
    {
        _target = target;
        _property = property;
        _explorer = explorer;
        _openSourceAction = openSourceAction;
        _applyRecipeAction = applyRecipeAction;
        _clearValidationError = clearValidationError;

        SelectAndApplyCommand = new RelayCommand<ScopedResourceDisplayItem>(SelectAndApplyResource);
    }

    public EditableExpressionKind Kind => EditableExpressionKind.DynamicResource;

    public BulkObservableCollection<ScopedResourceDisplayItem> FilteredScopedResources { get; } = [];

    public bool HasScopedResources => FilteredScopedResources.Count > 0;

    public string ScopedResourcesEmptyText => _showOnlyCompatibleResources
        ? "No type-compatible resources match the current filter."
        : "No scoped resources match the current filter.";

    public string ResourceKeyInput
    {
        get => _resourceKeyInput;
        set
        {
            if (!SetProperty(ref _resourceKeyInput, value))
            {
                return;
            }

            _clearValidationError();
            if (_isSyncingSelection)
            {
                return;
            }

            var trimmed = value.Trim();
            if (_selectedScopedResourceKey is not null &&
                !string.Equals(_selectedScopedResourceKey.ToString(), trimmed, StringComparison.Ordinal))
            {
                _selectedScopedResourceKey = null;
            }

            _isResourceFilterActive = trimmed.Length > 0;
            ApplyFilter();
        }
    }

    public bool ShowOnlyCompatibleResources
    {
        get => _showOnlyCompatibleResources;
        set
        {
            if (SetProperty(ref _showOnlyCompatibleResources, value))
            {
                RaisePropertyChanged(nameof(ScopedResourcesEmptyText));
                ApplyFilter();
            }
        }
    }

    public ScopedResourceDisplayItem? SelectedScopedResource
    {
        get => _selectedScopedResource;
        set
        {
            if (!SetProperty(ref _selectedScopedResource, value) || _isSyncingSelection || value is null)
            {
                return;
            }

            _isSyncingSelection = true;
            try
            {
                _selectedScopedResourceKey = value.Key;
                _isResourceFilterActive = false;
                ResourceKeyInput = value.KeyText;
            }
            finally
            {
                _isSyncingSelection = false;
            }
        }
    }

    public RelayCommand<ScopedResourceDisplayItem> SelectAndApplyCommand { get; }

    public void SyncFromProvenance(
        PropertyValueProvenance? provenance,
        PropertyExpressionRecipe? lastRecipe,
        bool resetInputs)
    {
        if (!resetInputs || provenance?.DynamicResource is not { } dyn)
        {
            return;
        }

        _isSyncingSelection = true;
        try
        {
            _selectedScopedResourceKey = dyn.ResourceKey;
            _isResourceFilterActive = false;
            _resourceKeyInput = dyn.ResourceKeyText;
            RaisePropertyChanged(nameof(ResourceKeyInput));
        }
        finally
        {
            _isSyncingSelection = false;
        }

        if (_catalogLoaded)
        {
            SyncSelectedItemFromKey();
        }
    }

    public void EnsureCatalogLoaded()
    {
        if (_catalogLoaded || _target is null || _property is null)
        {
            return;
        }

        _catalogLoaded = true;
        var entries = ResourceScopeResolver.EnumerateScopedResources(
            _target,
            _property.PropertyType,
            themeVariant: null,
            _explorer.SourceLocator);

        _allScopedResources = new List<ScopedResourceDisplayItem>(entries.Count);
        foreach (var entry in entries)
        {
            var capturedLoc = entry.SourceLocation;
            var canOpen = capturedLoc is not null && _explorer.SourceNavigator?.CanOpen(capturedLoc) is true;
            var previewBrush = PropertyEntry.CreateColorPreviewBrush(entry.Value);
            var valueSummary = PropertyEntry.FormatValueSummary(entry.Value);
            var themeText = entry.MatchedThemeVariant?.ToString();
            _allScopedResources.Add(new ScopedResourceDisplayItem(
                entry.Key,
                entry.KeyText,
                valueSummary,
                entry.OwnerLabel,
                themeText,
                !string.IsNullOrEmpty(themeText),
                entry.IsTypeCompatible,
                previewBrush,
                previewBrush is not null,
                $"{entry.KeyText} {entry.OwnerLabel} {valueSummary}",
                capturedLoc?.DisplayText,
                canOpen,
                new RelayCommand(() => _openSourceAction(capturedLoc), () => canOpen)));
        }

        ApplyFilter();
    }

    public void InvalidateCatalog()
    {
        _catalogLoaded = false;
        _allScopedResources.Clear();
    }

    public PropertyExpressionRecipe? TryBuildRecipe(out string? error)
    {
        error = null;
        var trimmed = _resourceKeyInput.Trim();
        if (trimmed.Length == 0)
        {
            error = "Resource key cannot be empty.";
            return null;
        }

        object key;
        if (_selectedScopedResourceKey is not null &&
            string.Equals(_selectedScopedResourceKey.ToString(), trimmed, StringComparison.Ordinal))
        {
            key = _selectedScopedResourceKey;
        }
        else if (_allScopedResources.FirstOrDefault(r => string.Equals(r.KeyText, trimmed, StringComparison.Ordinal)) is { } matched)
        {
            key = matched.Key;
        }
        else
        {
            key = trimmed;
        }

        return new DynamicResourceRecipe(key);
    }

    public void ClearReferences()
    {
        _allScopedResources.Clear();
        FilteredScopedResources.Clear();
        _selectedScopedResource = null;
        _selectedScopedResourceKey = null;
        _catalogLoaded = false;
    }

    private void SelectAndApplyResource(ScopedResourceDisplayItem? item)
    {
        if (item is null)
        {
            return;
        }

        _isSyncingSelection = true;
        try
        {
            _selectedScopedResourceKey = item.Key;
            _isResourceFilterActive = false;
            _resourceKeyInput = item.KeyText;
            _selectedScopedResource = item;
            RaisePropertyChanged(nameof(ResourceKeyInput));
            RaisePropertyChanged(nameof(SelectedScopedResource));
        }
        finally
        {
            _isSyncingSelection = false;
        }

        _applyRecipeAction(new DynamicResourceRecipe(item.Key));
    }

    private void ApplyFilter()
    {
        var filter = _isResourceFilterActive ? _resourceKeyInput.Trim() : string.Empty;
        var filtered = new List<ScopedResourceDisplayItem>(_allScopedResources.Count);
        foreach (var item in _allScopedResources)
        {
            if (_showOnlyCompatibleResources && !item.IsTypeCompatible)
            {
                continue;
            }

            if (filter.Length > 0 && !item.SearchText.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            filtered.Add(item);
        }

        _isSyncingSelection = true;
        try
        {
            FilteredScopedResources.ReplaceAll(filtered);
            RaisePropertyChanged(nameof(HasScopedResources));
            SyncSelectedItemFromKeyCore(filtered);
        }
        finally
        {
            _isSyncingSelection = false;
        }
    }

    private void SyncSelectedItemFromKey()
    {
        _isSyncingSelection = true;
        try
        {
            SyncSelectedItemFromKeyCore(FilteredScopedResources);
        }
        finally
        {
            _isSyncingSelection = false;
        }
    }

    private void SyncSelectedItemFromKeyCore(IReadOnlyList<ScopedResourceDisplayItem> items)
    {
        var next = _selectedScopedResourceKey is not null
            ? items.FirstOrDefault(r => Equals(r.Key, _selectedScopedResourceKey))
            : null;
        if (!ReferenceEquals(_selectedScopedResource, next))
        {
            _selectedScopedResource = next;
            RaisePropertyChanged(nameof(SelectedScopedResource));
        }
    }
}
