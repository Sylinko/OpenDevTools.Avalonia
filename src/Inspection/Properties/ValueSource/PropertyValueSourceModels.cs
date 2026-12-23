using Avalonia.Data.Converters;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Inspection.Properties.ValueSource;

internal enum PropertyExpressionKind
{
    None,
    CompiledBinding,
    ReflectionBinding,
    Binding,
    DynamicResource,
    TemplateBinding,
    MultiBinding,
    IndexerBinding,
    Observable,
}

internal enum PropertyBindingNodeKind
{
    DataContext,
    ParentDataContext,
    Property,
    AvaloniaProperty,
    LogicalAncestor,
    VisualAncestor,
    NamedElement,
    TemplatedParent,
    LogicalNot,
    TypeCast,
    Indexer,
    Stream,
    MethodCommand,
    Transform,
    Source,
    Other,
}

internal sealed record PropertyValueSourceSummary(
    BindingPriority Priority,
    PropertyExpressionKind ExpressionKind,
    bool HasActiveExpression,
    bool HasBindingError,
    BindingErrorType ErrorType,
    string? ErrorMessage,
    bool IsRunning,
    bool IsOverriddenCurrentValue,
    bool IsTemporarilyOverriddenByLocal,
    string? ExpressionSummary,
    string? ExpressionXamlText,
    BindingMode? BindingMode,
    bool IsLocalBinding);

internal sealed record PropertyBindingNodeInfo(
    int Index,
    PropertyBindingNodeKind Kind,
    string SegmentText,
    object? Source,
    object? Value,
    Type? ValueType,
    bool IsUnsetValue,
    bool IsFailedNode,
    bool IsElementNode);

internal sealed record PropertyBindingDetails(
    PropertyExpressionKind Kind,
    string Path,
    string XamlText,
    BindingMode Mode,
    UpdateSourceTrigger UpdateSourceTrigger,
    TimeSpan Delay,
    IValueConverter? Converter,
    object? ConverterParameter,
    CultureInfo? ConverterCulture,
    string? StringFormat,
    object? FallbackValue,
    object? TargetNullValue,
    BindingErrorType ErrorType,
    string? ErrorMessage,
    bool IsRunning,
    bool IsLocalBinding,
    IReadOnlyList<PropertyBindingNodeInfo> Nodes,
    bool CanEditAsReflectionBinding,
    string? NonEditableReason);

internal sealed record PropertyMultiBindingChildInfo(
    int Index,
    PropertyExpressionKind Kind,
    string Summary,
    string? XamlText,
    object? CurrentValue,
    bool IsUnsetValue,
    BindingErrorType ErrorType,
    string? ErrorMessage,
    BindingBase? OriginalBinding,
    PropertyBindingDetails? BindingDetails);

internal sealed record PropertyMultiBindingDetails(
    string XamlText,
    string? StringFormat,
    IMultiValueConverter? Converter,
    object? ConverterParameter,
    CultureInfo? ConverterCulture,
    object? FallbackValue,
    object? TargetNullValue,
    BindingErrorType ErrorType,
    string? ErrorMessage,
    bool IsRunning,
    bool IsLocalBinding,
    IReadOnlyList<PropertyMultiBindingChildInfo> Children);

internal sealed record PropertyDynamicResourceDetails(
    object ResourceKey,
    string ResourceKeyText,
    string XamlText,
    ThemeVariant? ThemeVariant,
    object? ResolvedValue,
    bool IsResolved,
    bool IsLocalBinding,
    ResourceLookupMatch? ProviderMatch);

internal sealed record PropertyTemplateBindingDetails(
    AvaloniaProperty? SourceProperty,
    string PropertyDisplayName,
    string XamlText,
    BindingMode Mode,
    IValueConverter? Converter,
    object? ConverterParameter,
    CultureInfo? ConverterCulture,
    AvaloniaObject? TemplatedParent,
    bool IsLocalBinding);

internal sealed record PropertyObservableBindingDetails(
    string ObservableTypeName,
    object? ObservableInstance,
    bool IsLocalBinding);

internal sealed record PropertyInheritanceHop(
    AvaloniaObject Element,
    string ElementLabel,
    BindingPriority Priority,
    PropertyExpressionKind ExpressionKind,
    string? ExpressionSummary,
    object? Value,
    bool IsOrigin);

internal sealed record PropertyPrecedenceLayer(
    BindingPriority Priority,
    string SourceLabel,
    string? SelectorText,
    SourceLocation? SourceLocation,
    PropertyExpressionKind ExpressionKind,
    string? ExpressionText,
    object? Value,
    bool IsActive,
    bool IsWinning,
    bool IsDefaultValue);

internal sealed record PropertyXamlSourceHint(
    string AttributeName,
    string RawValue,
    bool IsMarkupExtension,
    SourceLocation SourceLocation);

internal sealed record PropertyValueProvenance(
    PropertyValueSourceSummary Summary,
    PropertyBindingDetails? Binding,
    PropertyMultiBindingDetails? MultiBinding,
    PropertyDynamicResourceDetails? DynamicResource,
    PropertyTemplateBindingDetails? TemplateBinding,
    PropertyObservableBindingDetails? Observable,
    IReadOnlyList<PropertyInheritanceHop> InheritanceChain,
    IReadOnlyList<PropertyPrecedenceLayer> PrecedenceStack,
    PropertyXamlSourceHint? XamlSourceHint);

internal sealed record ResourceLookupMatch(
    object Key,
    string KeyText,
    object? Value,
    Type? ValueType,
    IResourceDictionary? Dictionary,
    object? OwnerHost,
    string OwnerLabel,
    ThemeVariant? MatchedThemeVariant,
    SourceLocation? SourceLocation);

internal sealed record ScopedResourceEntry(
    object Key,
    string KeyText,
    object? Value,
    Type? ValueType,
    bool IsTypeCompatible,
    IResourceDictionary? Dictionary,
    string OwnerLabel,
    ThemeVariant? MatchedThemeVariant,
    SourceLocation? SourceLocation);

internal enum ResourceScopeTier
{
    Local,
    Ancestor,
    Application,
}

internal sealed record InspectedResourceDefinition(
    object Key,
    string KeyText,
    object? Value,
    Type? ValueType,
    IResourceDictionary? Dictionary,
    object? OwnerHost,
    string OwnerLabel,
    ResourceScopeTier ScopeTier,
    int HostDepth,
    bool IsOwnedByTarget,
    ThemeVariant? MatchedThemeVariant,
    SourceLocation? SourceLocation,
    bool IsShadowed,
    string? ShadowedByOwnerLabel);

internal sealed record ScopedResourcesSnapshot(
    ThemeVariant EffectiveThemeVariant,
    IReadOnlyList<InspectedResourceDefinition> Definitions);

internal sealed record PropertyExpressionSnapshot(
    PropertyExpressionKind Kind,
    string XamlText,
    string Summary,
    PropertyExpressionRecipe? Recipe)
{
    public bool CanReplay => Recipe is not null;

    public bool EquivalentTo(PropertyExpressionSnapshot? other)
    {
        return other is not null &&
               Kind == other.Kind &&
               string.Equals(XamlText, other.XamlText, StringComparison.Ordinal);
    }

    public static PropertyExpressionSnapshot FromRecipe(
        AvaloniaObject target,
        AvaloniaProperty property,
        PropertyExpressionRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(recipe);

        var summary = recipe.FormatMarkupExtension();
        var xamlText = recipe is MultiBindingRecipe multi
            ? multi.SerializeProperty(target.GetType().Name, property.Name, property.IsAttached, property.OwnerType).Text
            : summary;

        return new PropertyExpressionSnapshot(recipe.Kind, xamlText, summary, recipe);
    }
}
