using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using OpenDevTools.Avalonia.Internals;

namespace OpenDevTools.Avalonia.Inspection.Properties.ValueSource;

internal sealed class TemplateBindingEditorViewModel : ObservableObject, IExpressionEditorViewModel
{
    private static readonly BindingMode[] DefaultModes =
    [
        BindingMode.Default,
        BindingMode.OneWay,
        BindingMode.TwoWay,
        BindingMode.OneTime,
        BindingMode.OneWayToSource,
    ];

    private readonly AvaloniaObject? _target;
    private readonly AvaloniaProperty? _property;
    private readonly Action _clearValidationError;

    private List<TemplatePropertyOption> _allOptions = [];
    private bool _catalogLoaded;
    private bool _isSyncingSelection;
    private AvaloniaProperty? _selectedProperty;
    private string _filterText = string.Empty;
    private TemplatePropertyOption? _selectedTemplateProperty;
    private BindingMode _modeInput = BindingMode.OneWay;

    public TemplateBindingEditorViewModel(
        AvaloniaObject? target,
        AvaloniaProperty? property,
        Action clearValidationError)
    {
        _target = target;
        _property = property;
        _clearValidationError = clearValidationError;
        PreservedConverter = new PreservedConverterState<IValueConverter>();
    }

    public EditableExpressionKind Kind => EditableExpressionKind.TemplateBinding;

    public PreservedConverterState<IValueConverter> PreservedConverter { get; }

    public IReadOnlyList<BindingMode> Modes => DefaultModes;

    public string ParentSummary => (_target as StyledElement)?.TemplatedParent is { } parent
        ? AvaloniaInternals.FormatElementLabel(parent)
        : "No TemplatedParent (showing TemplatedControl properties)";

    public BulkObservableCollection<TemplatePropertyOption> FilteredTemplateProperties { get; } = [];

    public bool HasTemplateProperties => FilteredTemplateProperties.Count > 0;

    public string EmptyText => _allOptions.Count == 0
        ? "No template properties available."
        : "No properties match the current filter.";

    public string FilterText
    {
        get => _filterText;
        set
        {
            if (SetProperty(ref _filterText, value))
            {
                _clearValidationError();
                ApplyFilter();
            }
        }
    }

    public TemplatePropertyOption? SelectedTemplateProperty
    {
        get => _selectedTemplateProperty;
        set
        {
            if (SetProperty(ref _selectedTemplateProperty, value) && !_isSyncingSelection)
            {
                _selectedProperty = value?.Property;
                _clearValidationError();
            }
        }
    }

    public BindingMode ModeInput
    {
        get => _modeInput;
        set
        {
            if (SetProperty(ref _modeInput, value))
            {
                _clearValidationError();
            }
        }
    }

    public void SyncFromProvenance(
        PropertyValueProvenance? provenance,
        PropertyExpressionRecipe? lastRecipe,
        bool resetInputs)
    {
        if (lastRecipe is TemplateBindingRecipe tplRecipe)
        {
            PreservedConverter.Sync(tplRecipe.Converter, tplRecipe.ConverterParameter, tplRecipe.ConverterCulture);
            if (resetInputs)
            {
                _modeInput = tplRecipe.Mode;
                _selectedProperty = tplRecipe.Property;
                RaisePropertyChanged(nameof(ModeInput));
            }
        }
        else if (provenance?.TemplateBinding is { } tplDetails)
        {
            PreservedConverter.Sync(tplDetails.Converter, tplDetails.ConverterParameter, tplDetails.ConverterCulture);
            if (resetInputs)
            {
                _modeInput = tplDetails.Mode;
                _selectedProperty = tplDetails.SourceProperty;
                RaisePropertyChanged(nameof(ModeInput));
            }
        }
        else
        {
            PreservedConverter.Clear();
            if (resetInputs)
            {
                _selectedProperty = null;
            }
        }

        if (resetInputs && _catalogLoaded)
        {
            SyncSelectedOption();
        }
    }

    public void EnsureCatalogLoaded()
    {
        if (_catalogLoaded || _property is null)
        {
            return;
        }

        _catalogLoaded = true;
        var parent = (_target as StyledElement)?.TemplatedParent;
        var ownerType = parent?.GetType() ?? typeof(TemplatedControl);
        var seen = new HashSet<AvaloniaProperty>();
        var targetPropType = Nullable.GetUnderlyingType(_property.PropertyType) ?? _property.PropertyType;
        var list = new List<TemplatePropertyOption>();

        void AddCandidate(AvaloniaProperty candidate)
        {
            if (!seen.Add(candidate))
            {
                return;
            }

            var candidateType = Nullable.GetUnderlyingType(candidate.PropertyType) ?? candidate.PropertyType;
            var isCompatible = targetPropType.IsAssignableFrom(candidateType) ||
                targetPropType == typeof(object) ||
                targetPropType == typeof(string) ||
                (typeof(IBrush).IsAssignableFrom(targetPropType) && candidateType == typeof(Color));

            var currentValueSummary = string.Empty;
            var hasCurrentValue = false;
            if (parent is not null)
            {
                try
                {
                    var diag = parent.GetDiagnostic(candidate);
                    if (diag.Priority != BindingPriority.Unset && !ReferenceEquals(diag.Value, AvaloniaProperty.UnsetValue))
                    {
                        currentValueSummary = PropertyEntry.FormatValueSummary(diag.Value);
                        hasCurrentValue = true;
                    }
                }
                catch
                {
                    currentValueSummary = string.Empty;
                    hasCurrentValue = false;
                }
            }

            var displayName = PropertyExpressionRecipe.FormatPropertyName(candidate);
            var typeName = PropertyEntry.FormatTypeName(candidate.PropertyType);
            list.Add(new TemplatePropertyOption(
                candidate,
                displayName,
                typeName,
                currentValueSummary,
                hasCurrentValue,
                isCompatible,
                $"{displayName} {typeName}"));
        }

        foreach (var prop in AvaloniaPropertyRegistry.Instance.GetRegistered(ownerType))
        {
            AddCandidate(prop);
        }

        foreach (var prop in AvaloniaPropertyRegistry.Instance.GetRegisteredAttached(ownerType))
        {
            AddCandidate(prop);
        }

        list.Sort(static (left, right) =>
        {
            var compat = right.IsTypeCompatible.CompareTo(left.IsTypeCompatible);
            return compat != 0 ? compat : StringComparer.OrdinalIgnoreCase.Compare(left.DisplayName, right.DisplayName);
        });

        _allOptions = list;
        ApplyFilter();
    }

    public void InvalidateCatalog()
    {
        _catalogLoaded = false;
        _allOptions.Clear();
    }

    public PropertyExpressionRecipe? TryBuildRecipe(out string? error)
    {
        error = null;
        if (_selectedTemplateProperty is not { } option)
        {
            error = "Select a source property for TemplateBinding.";
            return null;
        }

        return new TemplateBindingRecipe(
            option.Property,
            _modeInput,
            PreservedConverter.KeepPreserved ? PreservedConverter.Converter : null,
            PreservedConverter.KeepPreserved ? PreservedConverter.Parameter : null,
            PreservedConverter.KeepPreserved ? PreservedConverter.Culture : null);
    }

    public void ClearReferences()
    {
        PreservedConverter.Clear();
        _allOptions.Clear();
        FilteredTemplateProperties.Clear();
        _selectedTemplateProperty = null;
        _selectedProperty = null;
        _catalogLoaded = false;
    }

    private void ApplyFilter()
    {
        var filter = _filterText.Trim();
        var filtered = new List<TemplatePropertyOption>(_allOptions.Count);
        foreach (var option in _allOptions)
        {
            if (filter.Length > 0 && !option.SearchText.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            filtered.Add(option);
        }

        _isSyncingSelection = true;
        try
        {
            FilteredTemplateProperties.ReplaceAll(filtered);
            RaisePropertyChanged(nameof(HasTemplateProperties));
            RaisePropertyChanged(nameof(EmptyText));
            SyncSelectedOptionCore(filtered);
        }
        finally
        {
            _isSyncingSelection = false;
        }
    }

    private void SyncSelectedOption()
    {
        _isSyncingSelection = true;
        try
        {
            SyncSelectedOptionCore(FilteredTemplateProperties);
        }
        finally
        {
            _isSyncingSelection = false;
        }
    }

    private void SyncSelectedOptionCore(IReadOnlyList<TemplatePropertyOption> items)
    {
        var next = _selectedProperty is not null
            ? items.FirstOrDefault(o => ReferenceEquals(o.Property, _selectedProperty))
            : null;
        if (!ReferenceEquals(_selectedTemplateProperty, next))
        {
            _selectedTemplateProperty = next;
            RaisePropertyChanged(nameof(SelectedTemplateProperty));
        }
    }
}
