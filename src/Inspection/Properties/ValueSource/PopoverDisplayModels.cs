namespace OpenDevTools.Avalonia.Inspection.Properties.ValueSource;

internal enum ValueSourcePopoverTab
{
    Source,
    Edit,
}

internal enum EditableExpressionKind
{
    DynamicResource,
    Binding,
    TemplateBinding,
    MultiBinding,
}

internal enum BindingSourceEditorMode
{
    DataContext,
    ElementName,
    Self,
    TemplatedParent,
    FindAncestor,
}

internal sealed class PreservedConverterState<TConverter> : ObservableObject
    where TConverter : class
{
    private readonly Action? _onChanged;
    private TConverter? _converter;
    private bool _keepPreserved = true;

    public PreservedConverterState(Action? onChanged = null)
    {
        _onChanged = onChanged;
    }

    public TConverter? Converter => _converter;

    public object? Parameter { get; private set; }

    public CultureInfo? Culture { get; private set; }

    public bool HasPreserved => _converter is not null;

    public string ConverterName => _converter is not null
        ? PropertyEntry.FormatTypeName(_converter.GetType())
        : string.Empty;

    public bool KeepPreserved
    {
        get => _keepPreserved;
        set
        {
            if (SetProperty(ref _keepPreserved, value))
            {
                _onChanged?.Invoke();
            }
        }
    }

    public void Sync(TConverter? converter, object? parameter, CultureInfo? culture)
    {
        var converterChanged = !ReferenceEquals(_converter, converter);
        _converter = converter;
        Parameter = converter is not null ? parameter : null;
        Culture = converter is not null ? culture : null;

        if (converter is null)
        {
            _keepPreserved = false;
        }
        else if (converterChanged)
        {
            _keepPreserved = true;
        }

        RaisePropertyChanged(nameof(HasPreserved));
        RaisePropertyChanged(nameof(ConverterName));
        RaisePropertyChanged(nameof(KeepPreserved));
    }

    public void Clear()
    {
        _converter = null;
        Parameter = null;
        Culture = null;
        _keepPreserved = false;
        RaisePropertyChanged(nameof(HasPreserved));
        RaisePropertyChanged(nameof(ConverterName));
        RaisePropertyChanged(nameof(KeepPreserved));
    }
}

internal sealed record PopoverKeyValueRow(
    string Label,
    string ValueText,
    RelayCommand? ActionCommand = null)
{
    public bool IsAction => ActionCommand is not null;

    public bool IsPlain => ActionCommand is null;
}

internal sealed record BindingNodeDisplayItem(
    string IndexText,
    string KindLabel,
    string SegmentText,
    string ValueText,
    string ValueTypeText,
    bool HasValueType,
    bool IsUnsetValue,
    bool IsFailedNode,
    bool CanSelectInTree,
    bool CanInspectValue,
    RelayCommand SelectInTreeCommand,
    RelayCommand InspectValueCommand);

internal sealed record MultiBindingChildDisplayItem(
    string IndexText,
    string KindLabel,
    string ExpressionText,
    string ValueText,
    bool HasError,
    string? ErrorMessage,
    IReadOnlyList<BindingNodeDisplayItem> Nodes,
    bool HasNodes);

internal sealed record InheritanceHopDisplayItem(
    string ElementLabel,
    string PriorityText,
    string? ExpressionSummary,
    bool HasExpressionSummary,
    string ValueText,
    bool IsOrigin,
    bool CanSelectElement,
    RelayCommand SelectElementCommand);

internal sealed record PrecedenceLayerDisplayItem(
    string SourceLabel,
    string? SelectorText,
    bool HasSelector,
    string ValueOrExpressionText,
    bool IsWinning,
    bool IsShadowed,
    string? SourceLocationDisplay,
    bool CanGoToSource,
    RelayCommand GoToSourceCommand);

internal sealed record ScopedResourceDisplayItem(
    object Key,
    string KeyText,
    string ValueSummary,
    string OwnerLabel,
    string? ThemeVariantText,
    bool HasThemeVariant,
    bool IsTypeCompatible,
    ISolidColorBrush? PreviewBrush,
    bool HasColorPreview,
    string SearchText,
    string? SourceLocationDisplay,
    bool CanGoToSource,
    RelayCommand GoToSourceCommand);

internal sealed record TemplatePropertyOption(
    AvaloniaProperty Property,
    string DisplayName,
    string TypeName,
    string CurrentValueSummary,
    bool HasCurrentValue,
    bool IsTypeCompatible,
    string SearchText);

internal interface IExpressionEditorViewModel
{
    EditableExpressionKind Kind { get; }

    void SyncFromProvenance(PropertyValueProvenance? provenance, PropertyExpressionRecipe? lastRecipe, bool resetInputs);

    void EnsureCatalogLoaded();

    void InvalidateCatalog();

    PropertyExpressionRecipe? TryBuildRecipe(out string? error);

    void ClearReferences();
}

internal static class PopoverValueFormatting
{
    public static bool TryParseOptionalPropertyValue(
        string text,
        Type targetType,
        out Optional<object?> value,
        out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            value = default;
            return true;
        }

        var trimmed = text.Trim();
        if (string.Equals(trimmed, "{x:Null}", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase))
        {
            value = new Optional<object?>(null);
            return true;
        }

        if (TypeInstantiationCatalog.TryCreateFromText(targetType, text, out var parsed, out error))
        {
            value = new Optional<object?>(parsed);
            return true;
        }

        value = default;
        return false;
    }

    public static string FormatEditableOptionalValue(Optional<object?> value)
    {
        if (!value.HasValue)
        {
            return string.Empty;
        }

        return value.Value switch
        {
            null => "{x:Null}",
            string s => s,
            var other => PropertyEntry.FormatValueSummary(other),
        };
    }

    public static string FormatOptionalValue(object? value)
    {
        if (ReferenceEquals(value, AvaloniaProperty.UnsetValue))
        {
            return "(unset)";
        }

        return PropertyEntry.FormatValueSummary(value);
    }

    public static string FormatExpressionKindLabel(PropertyExpressionKind kind) => kind switch
    {
        PropertyExpressionKind.CompiledBinding => "Compiled",
        PropertyExpressionKind.ReflectionBinding => "Reflection",
        PropertyExpressionKind.DynamicResource => "Resource",
        PropertyExpressionKind.TemplateBinding => "Template",
        PropertyExpressionKind.MultiBinding => "Multi",
        PropertyExpressionKind.IndexerBinding => "Indexer",
        PropertyExpressionKind.Observable => "Observable",
        _ => "Binding",
    };
}
