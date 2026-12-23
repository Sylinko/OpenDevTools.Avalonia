using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia.Data.Converters;
using Avalonia.Data.Core;
using Avalonia.Data.Core.ExpressionNodes;
using Avalonia.Data.Core.ExpressionNodes.Reflection;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.PropertyStore;

namespace OpenDevTools.Avalonia.Internals;

internal static partial class AvaloniaInternals
{
    private const int MaxInheritanceWalkDepth = 64;

    // Cannot use [UnsafeAccessor]: BindingEntryBase<TValue, TSource> is generic with unknown runtime
    // type arguments, and net8.0 does not support generic [UnsafeAccessor].
    private static readonly ConcurrentDictionary<Type, PropertyInfo?> ObservableEntrySourcePropertyCache = new();

    private static class UnsafeFields
    {
        private delegate ref TValue? RefNullableFieldGetter<in TTarget, TValue>(TTarget target) where TValue : class;
        private delegate ref TValue RefValueFieldGetter<in TTarget, TValue>(TTarget target) where TValue : struct;

        private const int BitValueStoreLocalBindings = 1 << 0;
        private const int BitUntypedBindingError = 1 << 1;
        private const int BitBindingExpressionMode = 1 << 2;
        private const int BitBindingExpressionNodes = 1 << 3;
        private const int BitBindingExpressionSource = 1 << 4;
        private const int BitMultiBindingBindings = 1 << 5;
        private const int BitTemplateBindingProperty = 1 << 6;
        private const int BitTemplateBindingMode = 1 << 7;
        private const int BitTemplateBindingConverter = 1 << 8;
        private const int BitTemplateBindingConverterParameter = 1 << 9;
        private const int BitTemplateBindingConverterCulture = 1 << 10;
        private const int BitIndexerBindingMode = 1 << 11;
        private const int BitUntypedObservable = 1 << 12;
        private const int BitDynamicResourceKey = 1 << 13;
        private const int BitDynamicResourceHost = 1 << 14;
        private const int BitDynamicResourceProvider = 1 << 15;
        private const int BitDynamicResourceThemeVariant = 1 << 16;
        private const int BitDynamicResourceOverrideTheme = 1 << 17;
        private const int BitLogicalAncestorType = 1 << 18;
        private const int BitLogicalAncestorLevel = 1 << 19;
        private const int BitVisualAncestorType = 1 << 20;
        private const int BitVisualAncestorLevel = 1 << 21;
        private const int BitNamedElementName = 1 << 22;
        private const int BitMethodCommandName = 1 << 23;
        private const int BitReflectionTypeCastTargetType = 1 << 24;
        private const int BitStyleBaseChildren = 1 << 25;

        private static int s_unavailableMask;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsUnavailable(int bit) => (Volatile.Read(ref s_unavailableMask) & bit) != 0;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MarkUnavailable(int bit) => Interlocked.Or(ref s_unavailableMask, bit);

        private static TValue? TryReadRef<TTarget, TValue>(
            int bit,
            TTarget target,
            RefNullableFieldGetter<TTarget, TValue> getter)
            where TValue : class
        {
            if (IsUnavailable(bit))
            {
                return null;
            }

            try
            {
                return getter(target);
            }
            catch (MissingMemberException)
            {
                MarkUnavailable(bit);
                return null;
            }
        }

        private static TValue? TryReadValue<TTarget, TValue>(
            int bit,
            TTarget target,
            RefValueFieldGetter<TTarget, TValue> getter)
            where TValue : struct
        {
            if (IsUnavailable(bit))
            {
                return null;
            }

            try
            {
                return getter(target);
            }
            catch (MissingMemberException)
            {
                MarkUnavailable(bit);
                return null;
            }
        }

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_localValueBindings")]
        private static extern ref Dictionary<int, IDisposable>? ValueStoreLocalBindingsRef(ValueStore target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_error")]
        private static extern ref BindingError? UntypedBindingErrorRef(UntypedBindingExpressionBase target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_mode")]
        private static extern ref BindingMode BindingExpressionModeRef(BindingExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_nodes")]
        private static extern ref List<ExpressionNode>? BindingExpressionNodesRef(BindingExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_source")]
        private static extern ref WeakReference<object?>? BindingExpressionSourceRef(BindingExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_bindings")]
        private static extern ref BindingBase[]? MultiBindingBindingsRef(MultiBindingExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_property")]
        private static extern ref AvaloniaProperty? TemplateBindingPropertyRef(TemplateBindingExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_mode")]
        private static extern ref BindingMode TemplateBindingModeRef(TemplateBindingExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_converter")]
        private static extern ref IValueConverter? TemplateBindingConverterRef(TemplateBindingExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_converterParameter")]
        private static extern ref object? TemplateBindingConverterParameterRef(TemplateBindingExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_converterCulture")]
        private static extern ref CultureInfo? TemplateBindingConverterCultureRef(TemplateBindingExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_mode")]
        private static extern ref BindingMode IndexerBindingModeRef(IndexerBindingExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_observable")]
        private static extern ref IObservable<object?>? UntypedObservableRef(UntypedObservableBindingExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_resourceKey")]
        private static extern ref object? DynamicResourceKeyRef(DynamicResourceExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_host")]
        private static extern ref IResourceHost? DynamicResourceHostRef(DynamicResourceExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_provider")]
        private static extern ref IResourceProvider? DynamicResourceProviderRef(DynamicResourceExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_themeVariant")]
        private static extern ref ThemeVariant? DynamicResourceThemeVariantRef(DynamicResourceExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_overrideThemeVariant")]
        private static extern ref bool DynamicResourceOverrideThemeRef(DynamicResourceExpression target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_ancestorType")]
        private static extern ref Type? LogicalAncestorTypeRef(LogicalAncestorElementNode target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_ancestorLevel")]
        private static extern ref int LogicalAncestorLevelRef(LogicalAncestorElementNode target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_ancestorType")]
        private static extern ref Type? VisualAncestorTypeRef(VisualAncestorElementNode target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_ancestorLevel")]
        private static extern ref int VisualAncestorLevelRef(VisualAncestorElementNode target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_name")]
        private static extern ref string? NamedElementNameRef(NamedElementNode target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_methodName")]
        private static extern ref string? MethodCommandNameRef(MethodCommandNode target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_targetType")]
        private static extern ref Type? ReflectionTypeCastTargetTypeRef(ReflectionTypeCastNode target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_children")]
        private static extern ref StyleChildren? StyleBaseChildrenRef(StyleBase target);

        public static Dictionary<int, IDisposable>? GetLocalValueBindings(ValueStore target) =>
            TryReadRef(BitValueStoreLocalBindings, target, ValueStoreLocalBindingsRef);

        public static BindingError? GetError(UntypedBindingExpressionBase target) =>
            TryReadRef(BitUntypedBindingError, target, UntypedBindingErrorRef);

        public static BindingMode? GetMode(BindingExpression target) =>
            TryReadValue(BitBindingExpressionMode, target, BindingExpressionModeRef);

        public static List<ExpressionNode>? GetNodes(BindingExpression target) =>
            TryReadRef(BitBindingExpressionNodes, target, BindingExpressionNodesRef);

        public static WeakReference<object?>? GetSource(BindingExpression target) =>
            TryReadRef(BitBindingExpressionSource, target, BindingExpressionSourceRef);

        public static BindingBase[]? GetBindings(MultiBindingExpression target) =>
            TryReadRef(BitMultiBindingBindings, target, MultiBindingBindingsRef);

        public static AvaloniaProperty? GetProperty(TemplateBindingExpression target) =>
            TryReadRef(BitTemplateBindingProperty, target, TemplateBindingPropertyRef);

        public static BindingMode? GetMode(TemplateBindingExpression target) =>
            TryReadValue(BitTemplateBindingMode, target, TemplateBindingModeRef);

        public static IValueConverter? GetConverter(TemplateBindingExpression target) =>
            TryReadRef(BitTemplateBindingConverter, target, TemplateBindingConverterRef);

        public static object? GetConverterParameter(TemplateBindingExpression target) =>
            TryReadRef(BitTemplateBindingConverterParameter, target, TemplateBindingConverterParameterRef);

        public static CultureInfo? GetConverterCulture(TemplateBindingExpression target) =>
            TryReadRef(BitTemplateBindingConverterCulture, target, TemplateBindingConverterCultureRef);

        public static BindingMode? GetMode(IndexerBindingExpression target) =>
            TryReadValue(BitIndexerBindingMode, target, IndexerBindingModeRef);

        public static IObservable<object?>? GetObservable(UntypedObservableBindingExpression target) =>
            TryReadRef(BitUntypedObservable, target, UntypedObservableRef);

        public static object? GetResourceKey(DynamicResourceExpression target) =>
            TryReadRef(BitDynamicResourceKey, target, DynamicResourceKeyRef);

        public static IResourceHost? GetHost(DynamicResourceExpression target) =>
            TryReadRef(BitDynamicResourceHost, target, DynamicResourceHostRef);

        public static IResourceProvider? GetProvider(DynamicResourceExpression target) =>
            TryReadRef(BitDynamicResourceProvider, target, DynamicResourceProviderRef);

        public static ThemeVariant? GetThemeVariant(DynamicResourceExpression target) =>
            TryReadRef(BitDynamicResourceThemeVariant, target, DynamicResourceThemeVariantRef);

        public static bool GetOverrideThemeVariant(DynamicResourceExpression target) =>
            TryReadValue(BitDynamicResourceOverrideTheme, target, DynamicResourceOverrideThemeRef) ?? false;

        public static Type? GetAncestorType(LogicalAncestorElementNode target) =>
            TryReadRef(BitLogicalAncestorType, target, LogicalAncestorTypeRef);

        public static int GetAncestorLevel(LogicalAncestorElementNode target) =>
            TryReadValue(BitLogicalAncestorLevel, target, LogicalAncestorLevelRef) ?? 0;

        public static Type? GetAncestorType(VisualAncestorElementNode target) =>
            TryReadRef(BitVisualAncestorType, target, VisualAncestorTypeRef);

        public static int GetAncestorLevel(VisualAncestorElementNode target) =>
            TryReadValue(BitVisualAncestorLevel, target, VisualAncestorLevelRef) ?? 0;

        public static string? GetName(NamedElementNode target) =>
            TryReadRef(BitNamedElementName, target, NamedElementNameRef);

        public static string? GetMethodName(MethodCommandNode target) =>
            TryReadRef(BitMethodCommandName, target, MethodCommandNameRef);

        public static Type? GetTargetType(ReflectionTypeCastNode target) =>
            TryReadRef(BitReflectionTypeCastTargetType, target, ReflectionTypeCastTargetTypeRef);

        public static StyleChildren? GetStyleChildren(StyleBase target) =>
            TryReadRef(BitStyleBaseChildren, target, StyleBaseChildrenRef);
    }

    public static bool HasStyleChildren(StyleBase style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return UnsafeFields.GetStyleChildren(style) is { Count: > 0 };
    }

    public static AvaloniaObject? GetInheritanceParent(AvaloniaObject target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.InheritanceParent;
    }

    internal static string FormatElementLabel(object element)
    {
        if (element is Application)
        {
            return "App.Resources";
        }

        var typeName = element.GetType().Name;
        if (element is StyledElement styled && !string.IsNullOrEmpty(styled.Name))
        {
            return $"{typeName}#{styled.Name}";
        }

        return typeName;
    }

    private static bool TryGetExpressionValue(UntypedBindingExpressionBase expr, out object? value)
    {
        if (!expr.IsRunning)
        {
            value = AvaloniaProperty.UnsetValue;
            return false;
        }

        try
        {
            value = expr.GetValue();
            return true;
        }
        catch (InvalidOperationException)
        {
            value = AvaloniaProperty.UnsetValue;
            return false;
        }
    }

    private static bool TryGetFrameEntryValue(IValueEntry entry, out object? value)
    {
        if (entry is UntypedBindingExpressionBase expr)
        {
            return TryGetExpressionValue(expr, out value);
        }

        try
        {
            if (!entry.HasValue())
            {
                value = AvaloniaProperty.UnsetValue;
                return false;
            }

            value = entry.GetValue();
            return true;
        }
        catch (InvalidOperationException)
        {
            value = AvaloniaProperty.UnsetValue;
            return false;
        }
    }

    private static bool AreValuesEquivalent(object? left, object? right)
    {
        return ReferenceEquals(left, right) || Equals(left, right);
    }
}
