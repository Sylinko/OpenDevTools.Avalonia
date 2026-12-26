using System.Reflection;
using System.Text;
using Avalonia.Data.Converters;
using Avalonia.Data.Core;
using Avalonia.Data.Core.ExpressionNodes;
using Avalonia.Data.Core.ExpressionNodes.Reflection;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.PropertyStore;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Internals;

internal static partial class AvaloniaInternals
{
    private readonly record struct ResolvedPropertyState(
        ValueStore Store,
        AvaloniaPropertyValue Diagnostic,
        IDisposable? LocalBinding,
        object? WinningEntry,
        bool IsLocalBinding);

    public static PropertyValueSourceSummary GetPropertyValueSourceSummary(
        AvaloniaObject target,
        AvaloniaProperty property)
    {
        return GetPropertyValueSourceSnapshot(target, property, out _, out _);
    }

    public static PropertyValueSourceSummary GetPropertyValueSourceSnapshot(
        AvaloniaObject target,
        AvaloniaProperty property,
        out object? value,
        out string diagnosticText)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(property);

        var state = ResolvePropertyState(target, property);
        value = state.Diagnostic.Value;
        diagnosticText = state.Diagnostic.Diagnostic ?? string.Empty;
        return BuildSummaryFromState(target, property, state);
    }

    public static PropertyExpressionSnapshot? CaptureLocalExpressionSnapshot(
        AvaloniaObject target,
        AvaloniaProperty property,
        bool includeOverridden = false)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(property);

        var state = ResolvePropertyState(target, property);
        if (state.LocalBinding is null)
        {
            return null;
        }

        if (!includeOverridden && state.Diagnostic.IsOverriddenCurrentValue)
        {
            return null;
        }

        switch (state.LocalBinding)
        {
            case DynamicResourceExpression dynExpr:
                return CaptureDynamicResourceRecipe(dynExpr) is { } dynRecipe
                    ? PropertyExpressionSnapshot.FromRecipe(target, property, dynRecipe)
                    : new PropertyExpressionSnapshot(
                        PropertyExpressionKind.DynamicResource,
                        "{DynamicResource}",
                        "{DynamicResource}",
                        null);

            case TemplateBindingExpression tplExpr:
                return CaptureTemplateBindingRecipe(tplExpr) is { } tplRecipe
                    ? PropertyExpressionSnapshot.FromRecipe(target, property, tplRecipe)
                    : new PropertyExpressionSnapshot(
                        PropertyExpressionKind.TemplateBinding,
                        "{TemplateBinding}",
                        "{TemplateBinding}",
                        null);

            case BindingExpression bindingExpr:
            {
                if (CaptureBindingExpressionRecipe(target, property, bindingExpr) is { } bindingRecipe)
                {
                    var normalizedText = ExtractBindingRecipeCore(target, property, bindingExpr, normalizeDefaults: true)
                        .FormatMarkupExtension();
                    return new PropertyExpressionSnapshot(bindingRecipe.Kind, normalizedText, normalizedText, bindingRecipe);
                }

                var summary = BuildSummaryFromExpression(target, property, bindingExpr, state.Diagnostic, isLocalBinding: true);
                var xaml = summary.ExpressionXamlText ?? summary.ExpressionSummary ?? "{Binding}";
                var text = summary.ExpressionSummary ?? summary.ExpressionXamlText ?? "{Binding}";
                return new PropertyExpressionSnapshot(summary.ExpressionKind, xaml, text, null);
            }

            case MultiBindingExpression multiExpr:
            {
                if (CaptureMultiBindingRecipe(multiExpr) is { } multiRecipe)
                {
                    return PropertyExpressionSnapshot.FromRecipe(target, property, multiRecipe);
                }

                var summary = BuildSummaryFromExpression(target, property, multiExpr, state.Diagnostic, isLocalBinding: true);
                var xaml = summary.ExpressionXamlText ?? summary.ExpressionSummary ?? "MultiBinding";
                var text = summary.ExpressionSummary ?? summary.ExpressionXamlText ?? "MultiBinding";
                return new PropertyExpressionSnapshot(PropertyExpressionKind.MultiBinding, xaml, text, null);
            }

            case UntypedBindingExpressionBase otherExpr:
            {
                var summary = BuildSummaryFromExpression(target, property, otherExpr, state.Diagnostic, isLocalBinding: true);
                var xaml = summary.ExpressionXamlText ?? summary.ExpressionSummary ?? otherExpr.GetType().Name;
                var text = summary.ExpressionSummary ?? summary.ExpressionXamlText ?? otherExpr.GetType().Name;
                return new PropertyExpressionSnapshot(summary.ExpressionKind, xaml, text, null);
            }

            default:
            {
                var obsTypeName = DescribeObservableBindingEntry(state.LocalBinding, out _);
                return new PropertyExpressionSnapshot(PropertyExpressionKind.Observable, obsTypeName, obsTypeName, null);
            }
        }
    }

    public static PropertyInheritanceHop? FindInheritanceOrigin(
        AvaloniaObject target,
        AvaloniaProperty property)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(property);

        var hops = WalkInheritanceChain(target, property, originOnly: true);
        return hops.Count > 0 ? hops[0] : null;
    }

    public static PropertyValueProvenance GetPropertyValueProvenance(
        AvaloniaObject target,
        AvaloniaProperty property,
        ISourceLocator? sourceLocator = null,
        SourceSnippetReader? snippetReader = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(property);

        var state = ResolvePropertyState(target, property);
        var summary = BuildSummaryFromState(target, property, state);

        PropertyBindingDetails? bindingDetails = null;
        PropertyMultiBindingDetails? multiBindingDetails = null;
        PropertyDynamicResourceDetails? dynamicResourceDetails = null;
        PropertyTemplateBindingDetails? templateBindingDetails = null;
        PropertyObservableBindingDetails? observableDetails = null;

        switch (state.WinningEntry)
        {
            case BindingExpression bindingExpr:
                bindingDetails = BuildBindingDetails(target, property, bindingExpr, state.IsLocalBinding);
                break;
            case MultiBindingExpression multiExpr:
                multiBindingDetails = BuildMultiBindingDetails(multiExpr, state.IsLocalBinding);
                break;
            case DynamicResourceExpression dynExpr:
                dynamicResourceDetails = BuildDynamicResourceDetails(target, dynExpr, state.Diagnostic, state.IsLocalBinding, sourceLocator);
                break;
            case TemplateBindingExpression tplExpr:
                templateBindingDetails = BuildTemplateBindingDetails(target, tplExpr, state.IsLocalBinding);
                break;
            case UntypedObservableBindingExpression obsExpr:
            {
                var obsInstance = UnsafeFields.GetObservable(obsExpr);
                var obsTypeName = obsInstance?.GetType().Name ?? "IObservable";
                observableDetails = new PropertyObservableBindingDetails(obsTypeName, obsInstance, state.IsLocalBinding);
                break;
            }
            case not null:
            {
                var obsTypeName = DescribeObservableBindingEntry(state.WinningEntry, out var obsInstance);
                observableDetails = new PropertyObservableBindingDetails(obsTypeName, obsInstance, state.IsLocalBinding);
                break;
            }
        }

        var inheritanceChain = state.Diagnostic.Priority == BindingPriority.Inherited
            ? WalkInheritanceChain(target, property, originOnly: false)
            : [];
        var precedenceStack = BuildPrecedenceStack(
            target,
            state.Store,
            property,
            state.Diagnostic,
            state.LocalBinding,
            inheritanceChain,
            sourceLocator);
        var xamlSourceHint = TryReadXamlSourceHint(target, property, sourceLocator, snippetReader);

        return new PropertyValueProvenance(
            summary,
            bindingDetails,
            multiBindingDetails,
            dynamicResourceDetails,
            templateBindingDetails,
            observableDetails,
            inheritanceChain,
            precedenceStack,
            xamlSourceHint);
    }

    private static ResolvedPropertyState ResolvePropertyState(AvaloniaObject target, AvaloniaProperty property)
    {
        var diag = target.GetDiagnostic(property);
        var store = target.GetValueStore();
        var localBindings = UnsafeFields.GetLocalValueBindings(store);
        IDisposable? localBinding = null;
        localBindings?.TryGetValue(property.Id, out localBinding);

        var (winningEntry, isLocalBinding) = ResolveWinningEntry(store, property, diag.Priority, localBinding);
        return new ResolvedPropertyState(store, diag, localBinding, winningEntry, isLocalBinding);
    }

    private static PropertyValueSourceSummary BuildSummaryFromState(
        AvaloniaObject target,
        AvaloniaProperty property,
        ResolvedPropertyState state)
    {
        if (state.WinningEntry is UntypedBindingExpressionBase expr)
        {
            return BuildSummaryFromExpression(target, property, expr, state.Diagnostic, state.IsLocalBinding);
        }

        if (state.WinningEntry is not null)
        {
            var observableTypeName = DescribeObservableBindingEntry(state.WinningEntry, out _);
            return new PropertyValueSourceSummary(
                state.Diagnostic.Priority,
                PropertyExpressionKind.Observable,
                HasActiveExpression: true,
                HasBindingError: false,
                BindingErrorType.None,
                ErrorMessage: null,
                IsRunning: true,
                state.Diagnostic.IsOverriddenCurrentValue,
                state.Diagnostic.IsOverriddenCurrentValue,
                observableTypeName,
                ExpressionXamlText: null,
                BindingMode: null,
                state.IsLocalBinding);
        }

        return new PropertyValueSourceSummary(
            state.Diagnostic.Priority,
            PropertyExpressionKind.None,
            HasActiveExpression: false,
            HasBindingError: false,
            BindingErrorType.None,
            ErrorMessage: null,
            IsRunning: false,
            state.Diagnostic.IsOverriddenCurrentValue,
            state.Diagnostic.IsOverriddenCurrentValue,
            ExpressionSummary: null,
            ExpressionXamlText: null,
            BindingMode: null,
            IsLocalBinding: false);
    }

    private static (object? Entry, bool IsLocalBinding) ResolveWinningEntry(
        ValueStore store,
        AvaloniaProperty property,
        BindingPriority effectivePriority,
        IDisposable? localBinding)
    {
        // Trap A: When effective priority is LocalValue, NEVER fall through to Style frames via
        // BindingOperations.GetBindingExpressionBase — that returns shadowed Style expressions.
        if (effectivePriority == BindingPriority.LocalValue)
        {
            if (localBinding is not null)
            {
                return (localBinding, true);
            }

            var localFrameEntry = FindWinningFrameEntry(
                store,
                property,
                minPriority: null,
                exactPriority: BindingPriority.LocalValue,
                immediateOnly: false,
                expressionsOnly: false);
            if (IsExpressionOrObservableEntry(localFrameEntry))
            {
                return (localFrameEntry, true);
            }

            return (null, false);
        }

        // Trap B: Broken or pending local bindings report Priority == Unset (or fall back to
        // Inherited/Style) even while still attached.
        if (effectivePriority == BindingPriority.Unset)
        {
            if (localBinding is not null)
            {
                return (localBinding, true);
            }

            var pendingFrameEntry = FindWinningFrameEntry(
                store,
                property,
                minPriority: null,
                exactPriority: null,
                immediateOnly: false,
                expressionsOnly: false);
            if (IsExpressionOrObservableEntry(pendingFrameEntry))
            {
                return (pendingFrameEntry, false);
            }

            return (null, false);
        }

        if (localBinding is UntypedBindingExpressionBase localExpr &&
            effectivePriority is BindingPriority.Inherited or BindingPriority.Style)
        {
            var hasError = localExpr.ErrorType != BindingErrorType.None || !string.IsNullOrEmpty(ExtractErrorMessage(localExpr));
            var isUnresolvedDynamic = localExpr is DynamicResourceExpression &&
                TryGetExpressionValue(localExpr, out var dynVal) &&
                ReferenceEquals(dynVal, AvaloniaProperty.UnsetValue);
            if (hasError || isUnresolvedDynamic)
            {
                return (localBinding, true);
            }
        }

        // Trap C: Style/Trigger/Template/Animation winning entry.
        if (effectivePriority is BindingPriority.Animation
            or BindingPriority.StyleTrigger
            or BindingPriority.Template
            or BindingPriority.Style)
        {
            var winningFrameEntry = FindWinningFrameEntry(
                store,
                property,
                minPriority: effectivePriority,
                exactPriority: null,
                immediateOnly: false,
                expressionsOnly: false,
                skipUnsetEntries: true);
            if (IsExpressionOrObservableEntry(winningFrameEntry))
            {
                return (winningFrameEntry, false);
            }
        }

        return (null, false);
    }

    /// <summary>
    /// Walks <see cref="ValueStore.Frames"/> in reverse (highest-priority / latest-inserted frame first,
    /// matching Avalonia 12 evaluation order) and returns the winning entry for <paramref name="property"/>.
    /// </summary>
    private static IValueEntry? FindWinningFrameEntry(
        ValueStore store,
        AvaloniaProperty property,
        BindingPriority? minPriority,
        BindingPriority? exactPriority,
        bool immediateOnly,
        bool expressionsOnly,
        bool skipUnsetEntries = false)
    {
        IValueEntry? best = null;
        var bestPriority = BindingPriority.Unset;
        IValueEntry? unsetFallback = null;
        var unsetFallbackPriority = BindingPriority.Unset;
        var frames = store.Frames;

        for (var i = frames.Count - 1; i >= 0; i--)
        {
            var frame = frames[i];
            if (immediateOnly && frame is not ImmediateValueFrame)
            {
                continue;
            }

            if (exactPriority is { } exact)
            {
                if (frame.Priority != exact)
                {
                    continue;
                }
            }
            else if (minPriority is { } min && frame.Priority < min)
            {
                continue;
            }

            if (!frame.Contains(property) || !frame.IsActive())
            {
                continue;
            }

            if (best is not null && frame.Priority >= bestPriority)
            {
                continue;
            }

            if (!TryGetFrameEntry(frame, property, out var entry) || entry is null)
            {
                continue;
            }

            if (expressionsOnly && entry is not UntypedBindingExpressionBase)
            {
                continue;
            }

            if (skipUnsetEntries &&
                (!TryGetFrameEntryValue(entry, out var entryVal) || ReferenceEquals(entryVal, AvaloniaProperty.UnsetValue)))
            {
                if (unsetFallback is null || frame.Priority < unsetFallbackPriority)
                {
                    unsetFallback = entry;
                    unsetFallbackPriority = frame.Priority;
                }

                continue;
            }

            best = entry;
            bestPriority = frame.Priority;
        }

        return best ?? unsetFallback;
    }

    private static bool TryGetFrameEntry(ValueFrame frame, AvaloniaProperty property, out IValueEntry? entry)
    {
        var count = frame.EntryCount;
        for (var i = 0; i < count; i++)
        {
            var candidate = frame.GetEntry(i);
            if (ReferenceEquals(candidate.Property, property))
            {
                entry = candidate;
                return true;
            }
        }

        entry = null;
        return false;
    }

    private static bool IsExpressionOrObservableEntry(object? entry)
    {
        if (entry is null)
        {
            return false;
        }

        if (entry is UntypedBindingExpressionBase)
        {
            return true;
        }

        if (IsGenericBindingEntryBase(entry.GetType()))
        {
            return true;
        }

        var typeName = entry.GetType().Name;
        return typeName.StartsWith("LocalValueBindingObserver", StringComparison.Ordinal) ||
            typeName.StartsWith("DirectBindingObserver", StringComparison.Ordinal) ||
            typeName.StartsWith("DirectUntypedBindingObserver", StringComparison.Ordinal);
    }

    private static bool IsGenericBindingEntryBase(Type type)
    {
        var current = type;
        while (current is not null)
        {
            if (current.IsGenericType &&
                string.Equals(current.GetGenericTypeDefinition().FullName, "Avalonia.PropertyStore.BindingEntryBase`2", StringComparison.Ordinal))
            {
                return true;
            }

            current = current.BaseType;
        }

        return false;
    }

    private static PropertyValueSourceSummary BuildSummaryFromExpression(
        AvaloniaObject? target,
        AvaloniaProperty? property,
        UntypedBindingExpressionBase expr,
        AvaloniaPropertyValue diag,
        bool isLocalBinding)
    {
        var kind = ClassifyExpression(expr);
        var errorType = expr.ErrorType;
        var errorMessage = ExtractErrorMessage(expr);
        var hasError = errorType != BindingErrorType.None || !string.IsNullOrEmpty(errorMessage);
        var bindingMode = TryGetBindingMode(expr);
        var isTemporarilyOverridden = diag.IsOverriddenCurrentValue;

        if (!isTemporarilyOverridden &&
            isLocalBinding &&
            diag.Priority == BindingPriority.LocalValue &&
            !hasError &&
            bindingMode is not (BindingMode.TwoWay or BindingMode.OneWayToSource) &&
            TryGetExpressionValue(expr, out var exprValue) &&
            !ReferenceEquals(exprValue, AvaloniaProperty.UnsetValue) &&
            !AreValuesEquivalent(diag.Value, exprValue))
        {
            isTemporarilyOverridden = true;
        }

        var (summaryText, xamlText) = FormatExpressionSummaryAndXaml(expr, bindingMode, target, property);

        return new PropertyValueSourceSummary(
            diag.Priority,
            kind,
            HasActiveExpression: true,
            HasBindingError: hasError,
            errorType,
            errorMessage,
            expr.IsRunning,
            diag.IsOverriddenCurrentValue,
            isTemporarilyOverridden,
            summaryText,
            xamlText,
            bindingMode,
            isLocalBinding);
    }

    private static PropertyExpressionKind ClassifyExpression(UntypedBindingExpressionBase expr)
    {
        return expr switch
        {
            DynamicResourceExpression => PropertyExpressionKind.DynamicResource,
            TemplateBindingExpression => PropertyExpressionKind.TemplateBinding,
            MultiBindingExpression => PropertyExpressionKind.MultiBinding,
            IndexerBindingExpression => PropertyExpressionKind.IndexerBinding,
            UntypedObservableBindingExpression => PropertyExpressionKind.Observable,
            BindingExpression bindingExpr => ClassifyBindingExpression(bindingExpr),
            _ => PropertyExpressionKind.Binding,
        };
    }

    private static PropertyExpressionKind ClassifyBindingExpression(BindingExpression expr)
    {
        var nodes = UnsafeFields.GetNodes(expr);
        if (nodes is null || nodes.Count == 0)
        {
            return PropertyExpressionKind.Binding;
        }

        var hasCompiledNode = false;
        foreach (var node in nodes)
        {
            switch (node)
            {
                case DynamicPluginPropertyAccessorNode:
                case DynamicPluginStreamNode:
                case ReflectionIndexerNode:
                case ReflectionTypeCastNode:
                case ExpressionTreeIndexerNode:
                    return PropertyExpressionKind.ReflectionBinding;
                case PropertyAccessorNode:
                case MethodCommandNode:
                case FuncTransformNode:
                case ArrayIndexerNode:
                    hasCompiledNode = true;
                    break;
            }
        }

        return hasCompiledNode ? PropertyExpressionKind.CompiledBinding : PropertyExpressionKind.Binding;
    }

    private static BindingMode? TryGetBindingMode(UntypedBindingExpressionBase expr)
    {
        return expr switch
        {
            BindingExpression bindingExpr => UnsafeFields.GetMode(bindingExpr),
            TemplateBindingExpression tplExpr => UnsafeFields.GetMode(tplExpr),
            IndexerBindingExpression idxExpr => UnsafeFields.GetMode(idxExpr),
            _ => null,
        };
    }

    private static string? ExtractErrorMessage(UntypedBindingExpressionBase expr)
    {
        var error = UnsafeFields.GetError(expr);
        return error?.Exception.Message;
    }

    private static (string Summary, string? XamlText) FormatExpressionSummaryAndXaml(
        UntypedBindingExpressionBase expr,
        BindingMode? mode,
        AvaloniaObject? target = null,
        AvaloniaProperty? property = null)
    {
        switch (expr)
        {
            case DynamicResourceExpression dynExpr:
            {
                var key = UnsafeFields.GetResourceKey(dynExpr);
                if (key is null)
                {
                    return (dynExpr.Description, $"{{{dynExpr.Description}}}");
                }

                var keyText = key.ToString() ?? string.Empty;
                return (keyText, new DynamicResourceRecipe(key).FormatMarkupExtension());
            }
            case TemplateBindingExpression tplExpr:
            {
                var sourceProp = UnsafeFields.GetProperty(tplExpr);
                var propText = sourceProp is not null
                    ? PropertyExpressionRecipe.FormatPropertyName(sourceProp)
                    : tplExpr.Description;
                var xaml = sourceProp is not null
                    ? new TemplateBindingRecipe(sourceProp, mode ?? BindingMode.OneWay).FormatMarkupExtension()
                    : tplExpr.Description;
                return (propText, xaml);
            }
            case BindingExpression bindingExpr:
            {
                var recipe = ExtractBindingRecipeCore(target, property ?? bindingExpr.TargetProperty, bindingExpr, normalizeDefaults: true);
                var summary = string.IsNullOrEmpty(bindingExpr.Description) ? recipe.Path : bindingExpr.Description;
                return (summary, recipe.FormatMarkupExtension());
            }
            case MultiBindingExpression multiExpr:
            {
                var (stringFormat, innerConverter) = UnwrapStringFormatConverter(multiExpr.Converter);
                var summary = FormatMultiBindingSummary(multiExpr.Expressions.Length, stringFormat, innerConverter);
                return (summary, summary);
            }
            case IndexerBindingExpression idxExpr:
            {
                var desc = idxExpr.Description;
                return (desc, desc);
            }
            case UntypedObservableBindingExpression obsExpr:
            {
                var obs = UnsafeFields.GetObservable(obsExpr);
                var typeName = obs?.GetType().Name ?? "IObservable";
                return (typeName, null);
            }
            default:
            {
                var desc = expr.Description;
                return (desc, desc);
            }
        }
    }

    private static string FormatMultiBindingSummary(int count, string? stringFormat, IMultiValueConverter? innerConverter)
    {
        return new MultiBindingRecipe(new BindingBase[count], stringFormat, innerConverter).FormatMarkupExtension();
    }

    private static BindingMode GetDefaultBindingMode(AvaloniaObject? target, AvaloniaProperty? property)
    {
        if (property is null)
        {
            return BindingMode.OneWay;
        }

        return target is not null
            ? property.GetMetadata(target.GetType()).DefaultBindingMode
            : property.GetMetadata(property.OwnerType).DefaultBindingMode;
    }

    private static ReflectionBindingRecipe ExtractBindingRecipeCore(
        AvaloniaObject? target,
        AvaloniaProperty? property,
        BindingExpression expr,
        bool normalizeDefaults)
    {
        var kind = ClassifyBindingExpression(expr);
        var rawMode = UnsafeFields.GetMode(expr) ?? BindingMode.Default;
        var mode = normalizeDefaults && rawMode == GetDefaultBindingMode(target, property)
            ? BindingMode.Default
            : rawMode;
        var trigger = normalizeDefaults && expr.UpdateSourceTrigger == UpdateSourceTrigger.PropertyChanged
            ? UpdateSourceTrigger.Default
            : expr.UpdateSourceTrigger;

        var rawPath = expr.Description;
        var path = rawPath;
        object? explicitSource = null;
        RelativeSource? relativeSource = null;
        string? elementName = null;

        var nodes = UnsafeFields.GetNodes(expr);
        if (nodes is { Count: > 0 })
        {
            switch (nodes[0])
            {
                case VisualAncestorElementNode vis:
                    relativeSource = new RelativeSource(RelativeSourceMode.FindAncestor)
                    {
                        AncestorType = UnsafeFields.GetAncestorType(vis),
                        AncestorLevel = Math.Max(1, UnsafeFields.GetAncestorLevel(vis) + 1),
                        Tree = TreeType.Visual,
                    };
                    path = StripLeadingRootSegment(rawPath);
                    break;
                case LogicalAncestorElementNode log:
                    relativeSource = new RelativeSource(RelativeSourceMode.FindAncestor)
                    {
                        AncestorType = UnsafeFields.GetAncestorType(log),
                        AncestorLevel = Math.Max(1, UnsafeFields.GetAncestorLevel(log) + 1),
                        Tree = TreeType.Logical,
                    };
                    path = StripLeadingRootSegment(rawPath);
                    break;
                case TemplatedParentNode:
                    relativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent);
                    path = StripLeadingRootSegment(rawPath);
                    break;
                case NamedElementNode named:
                    elementName = UnsafeFields.GetName(named);
                    path = StripLeadingRootSegment(rawPath);
                    break;
                case DataContextNode or ParentDataContextNode or SourceNode:
                    break;
                default:
                    ExtractExplicitOrSelfSource(target, expr, out explicitSource, out relativeSource);
                    break;
            }
        }
        else
        {
            ExtractExplicitOrSelfSource(target, expr, out explicitSource, out relativeSource);
        }

        return new ReflectionBindingRecipe(
            path,
            mode,
            trigger,
            expr.StringFormat,
            PropertyExpressionRecipe.FromBindingValue(expr.FallbackValue),
            PropertyExpressionRecipe.FromBindingValue(expr.TargetNullValue),
            (int)Math.Round(expr.Delay.TotalMilliseconds),
            expr.Converter,
            expr.ConverterParameter,
            expr.ConverterCulture,
            explicitSource,
            relativeSource,
            elementName,
            WasConvertedFromCompiled: kind == PropertyExpressionKind.CompiledBinding);
    }

    private static void ExtractExplicitOrSelfSource(
        AvaloniaObject? target,
        BindingExpression expr,
        out object? explicitSource,
        out RelativeSource? relativeSource)
    {
        explicitSource = null;
        relativeSource = null;

        if (UnsafeFields.GetSource(expr) is not { } sourceRef ||
            !sourceRef.TryGetTarget(out var targetSource))
        {
            return;
        }

        if (target is not null && ReferenceEquals(targetSource, target))
        {
            relativeSource = new RelativeSource(RelativeSourceMode.Self);
        }
        else
        {
            explicitSource = targetSource;
        }
    }

    private static string StripLeadingRootSegment(string description)
    {
        if (string.IsNullOrEmpty(description) || description[0] is not ('$' or '#'))
        {
            return description;
        }

        var bracketDepth = 0;
        for (var i = 1; i < description.Length; i++)
        {
            var ch = description[i];
            if (ch == '[')
            {
                if (bracketDepth == 0 && description[0] == '#')
                {
                    return description[i..];
                }

                bracketDepth++;
            }
            else if (ch == ']' && bracketDepth > 0)
            {
                bracketDepth--;
            }
            else if (bracketDepth == 0 && ch == '.')
            {
                return description[(i + 1)..];
            }
        }

        return string.Empty;
    }

    private static PropertyBindingDetails BuildBindingDetails(
        AvaloniaObject? target,
        AvaloniaProperty? property,
        BindingExpression expr,
        bool isLocalBinding)
    {
        var kind = ClassifyBindingExpression(expr);
        var mode = UnsafeFields.GetMode(expr) ?? BindingMode.Default;
        var errorType = expr.ErrorType;
        var errorMessage = ExtractErrorMessage(expr);
        var nodes = BuildBindingNodes(expr, errorType);
        var (canEdit, nonEditableReason) = CheckBindingEditability(expr);

        var recipe = ExtractBindingRecipeCore(target, property ?? expr.TargetProperty, expr, normalizeDefaults: true);

        return new PropertyBindingDetails(
            kind,
            recipe.Path,
            recipe.FormatMarkupExtension(),
            mode,
            expr.UpdateSourceTrigger,
            expr.Delay,
            expr.Converter,
            expr.ConverterParameter,
            expr.ConverterCulture,
            expr.StringFormat,
            expr.FallbackValue,
            expr.TargetNullValue,
            errorType,
            errorMessage,
            expr.IsRunning,
            isLocalBinding,
            nodes,
            canEdit,
            nonEditableReason);
    }

    private static IReadOnlyList<PropertyBindingNodeInfo> BuildBindingNodes(
        BindingExpression expr,
        BindingErrorType errorType)
    {
        var rawNodes = UnsafeFields.GetNodes(expr);
        if (rawNodes is null || rawNodes.Count == 0)
        {
            return [];
        }

        var failedIndex = -1;
        if (errorType != BindingErrorType.None)
        {
            for (var i = 0; i < rawNodes.Count; i++)
            {
                if (ReferenceEquals(rawNodes[i].Value, AvaloniaProperty.UnsetValue))
                {
                    failedIndex = i;
                    break;
                }
            }

            if (failedIndex < 0)
            {
                failedIndex = rawNodes.Count - 1;
            }
        }

        var result = new List<PropertyBindingNodeInfo>(rawNodes.Count);
        for (var i = 0; i < rawNodes.Count; i++)
        {
            var node = rawNodes[i];
            var nodeKind = ClassifyExpressionNode(node);
            var rawVal = node.Value;
            var isUnset = ReferenceEquals(rawVal, AvaloniaProperty.UnsetValue);
            var cleanVal = isUnset ? null : rawVal;
            var segmentText = FormatExpressionNodeSegment(node, nodeKind);
            var isElementNode = cleanVal is AvaloniaObject ||
                node is VisualAncestorElementNode or LogicalAncestorElementNode or NamedElementNode or TemplatedParentNode;

            result.Add(new PropertyBindingNodeInfo(
                i,
                nodeKind,
                segmentText,
                node.Source,
                cleanVal,
                cleanVal?.GetType(),
                isUnset,
                IsFailedNode: i == failedIndex,
                isElementNode));
        }

        return result;
    }

    private static PropertyBindingNodeKind ClassifyExpressionNode(ExpressionNode node)
    {
        return node switch
        {
            DataContextNode => PropertyBindingNodeKind.DataContext,
            ParentDataContextNode => PropertyBindingNodeKind.ParentDataContext,
            AvaloniaPropertyAccessorNode => PropertyBindingNodeKind.AvaloniaProperty,
            PropertyAccessorNode or DynamicPluginPropertyAccessorNode => PropertyBindingNodeKind.Property,
            LogicalAncestorElementNode => PropertyBindingNodeKind.LogicalAncestor,
            VisualAncestorElementNode => PropertyBindingNodeKind.VisualAncestor,
            NamedElementNode => PropertyBindingNodeKind.NamedElement,
            TemplatedParentNode => PropertyBindingNodeKind.TemplatedParent,
            LogicalNotNode => PropertyBindingNodeKind.LogicalNot,
            ReflectionTypeCastNode => PropertyBindingNodeKind.TypeCast,
            ArrayIndexerNode or ReflectionIndexerNode or ExpressionTreeIndexerNode => PropertyBindingNodeKind.Indexer,
            StreamNode or DynamicPluginStreamNode => PropertyBindingNodeKind.Stream,
            MethodCommandNode => PropertyBindingNodeKind.MethodCommand,
            FuncTransformNode => PropertyBindingNodeKind.Transform,
            SourceNode => PropertyBindingNodeKind.Source,
            _ => PropertyBindingNodeKind.Other,
        };
    }

    private static string FormatExpressionNodeSegment(ExpressionNode node, PropertyBindingNodeKind kind)
    {
        var sb = new StringBuilder();
        try
        {
            node.BuildString(sb);
        }
        catch
        {
            // Fall through to structured fallback below.
        }

        if (sb.Length > 0)
        {
            var built = sb.ToString().Trim();
            if (built.Length > 0)
            {
                return built;
            }
        }

        return node switch
        {
            DataContextNode => "DataContext",
            ParentDataContextNode => "Parent.DataContext",
            TemplatedParentNode => "TemplatedParent",
            LogicalNotNode => "!",
            NamedElementNode named => UnsafeFields.GetName(named) is { } name ? $"#{name}" : "#Element",
            VisualAncestorElementNode vis => FormatAncestorSegment("$visualParent", UnsafeFields.GetAncestorType(vis), UnsafeFields.GetAncestorLevel(vis)),
            LogicalAncestorElementNode log => FormatAncestorSegment("$parent", UnsafeFields.GetAncestorType(log), UnsafeFields.GetAncestorLevel(log)),
            MethodCommandNode cmd => UnsafeFields.GetMethodName(cmd) ?? "Method",
            ReflectionTypeCastNode cast => UnsafeFields.GetTargetType(cast) is { } t ? $"({t.Name})" : "(cast)",
            PropertyAccessorNode prop => prop.PropertyName,
            DynamicPluginPropertyAccessorNode dynProp => dynProp.PropertyName,
            AvaloniaPropertyAccessorNode ap => ap.Property.Name,
            _ => kind.ToString(),
        };
    }

    private static string FormatAncestorSegment(string prefix, Type? ancestorType, int level)
    {
        var typeText = ancestorType?.Name ?? string.Empty;
        if (typeText.Length == 0)
        {
            return level > 0 ? $"{prefix}[{level}]" : prefix;
        }

        return level > 0 ? $"{prefix}[{typeText},{level}]" : $"{prefix}[{typeText}]";
    }

    private static (bool CanEdit, string? Reason) CheckBindingEditability(BindingExpression expr)
    {
        var nodes = UnsafeFields.GetNodes(expr);
        if (nodes is null)
        {
            return (true, null);
        }

        foreach (var node in nodes)
        {
            switch (node)
            {
                case FuncTransformNode:
                    return (false, "Contains a compiled transform delegate that cannot be represented as a reflection path.");
                case MethodCommandNode:
                    return (false, "Contains a compiled method command binding that cannot be represented as a reflection path.");
                case ReflectionTypeCastNode:
                    return (false, "Contains a type cast that requires a XAML type resolver and cannot be edited as a reflection path.");
                case AvaloniaPropertyAccessorNode { Property.IsAttached: true }:
                    return (false, "Contains an attached property accessor that requires a XAML type resolver and cannot be edited as a reflection path.");
            }
        }

        return (true, null);
    }

    private static PropertyMultiBindingDetails BuildMultiBindingDetails(
        MultiBindingExpression expr,
        bool isLocalBinding)
    {
        var rawBindings = UnsafeFields.GetBindings(expr);
        var childExprs = expr.Expressions;
        var count = Math.Max(rawBindings?.Length ?? 0, childExprs.Length);
        var children = new List<PropertyMultiBindingChildInfo>(count);

        for (var i = 0; i < count; i++)
        {
            var rawBinding = rawBindings is not null && i < rawBindings.Length ? rawBindings[i] : null;
            var childExpr = i < childExprs.Length ? childExprs[i] : null;

            if (childExpr is not null)
            {
                var childKind = ClassifyExpression(childExpr);
                var childMode = TryGetBindingMode(childExpr);
                var (summary, xaml) = FormatExpressionSummaryAndXaml(childExpr, childMode);
                var rawVal = TryGetExpressionValue(childExpr, out var childVal) ? childVal : AvaloniaProperty.UnsetValue;
                var isUnset = ReferenceEquals(rawVal, AvaloniaProperty.UnsetValue);
                var bindingDetails = childExpr is BindingExpression be
                    ? BuildBindingDetails(target: null, property: be.TargetProperty, be, isLocalBinding: false)
                    : null;

                children.Add(new PropertyMultiBindingChildInfo(
                    i,
                    childKind,
                    summary,
                    xaml,
                    isUnset ? null : rawVal,
                    isUnset,
                    childExpr.ErrorType,
                    ExtractErrorMessage(childExpr),
                    rawBinding,
                    bindingDetails));
            }
            else if (rawBinding is not null)
            {
                var xaml = PropertyExpressionRecipe.FormatBindingBaseSummary(rawBinding);
                children.Add(new PropertyMultiBindingChildInfo(
                    i,
                    ClassifyBindingBase(rawBinding),
                    xaml,
                    xaml,
                    CurrentValue: null,
                    IsUnsetValue: true,
                    BindingErrorType.None,
                    ErrorMessage: null,
                    rawBinding,
                    BindingDetails: null));
            }
        }

        var (stringFormat, innerConverter) = UnwrapStringFormatConverter(expr.Converter);
        var summaryText = FormatMultiBindingSummary(children.Count, stringFormat, innerConverter);

        return new PropertyMultiBindingDetails(
            summaryText,
            stringFormat,
            innerConverter,
            expr.ConverterParameter,
            expr.ConverterCulture,
            expr.FallbackValue,
            expr.TargetNullValue,
            expr.ErrorType,
            ExtractErrorMessage(expr),
            expr.IsRunning,
            isLocalBinding,
            children);
    }

    private static (string? StringFormat, IMultiValueConverter? InnerConverter) UnwrapStringFormatConverter(
        IMultiValueConverter? converter)
    {
        if (converter is StringFormatMultiValueConverter stringFormatConverter)
        {
            return (stringFormatConverter.Format, stringFormatConverter.Inner);
        }

        return (null, converter);
    }

    private static PropertyExpressionKind ClassifyBindingBase(BindingBase binding)
    {
        return binding switch
        {
            CompiledBinding => PropertyExpressionKind.CompiledBinding,
            ReflectionBinding => PropertyExpressionKind.ReflectionBinding,
            DynamicResourceExtension => PropertyExpressionKind.DynamicResource,
            TemplateBinding => PropertyExpressionKind.TemplateBinding,
            MultiBinding => PropertyExpressionKind.MultiBinding,
            _ => PropertyExpressionKind.Binding,
        };
    }

    private static PropertyDynamicResourceDetails BuildDynamicResourceDetails(
        AvaloniaObject target,
        DynamicResourceExpression expr,
        AvaloniaPropertyValue diag,
        bool isLocalBinding,
        ISourceLocator? sourceLocator)
    {
        var key = UnsafeFields.GetResourceKey(expr);
        var keyText = key?.ToString() ?? expr.Description;
        var themeVariant = UnsafeFields.GetThemeVariant(expr);
        var overrideTheme = UnsafeFields.GetOverrideThemeVariant(expr);
        var hasExprVal = TryGetExpressionValue(expr, out var rawVal) &&
            !ReferenceEquals(rawVal, AvaloniaProperty.UnsetValue);
        var xaml = key is not null
            ? new DynamicResourceRecipe(key).FormatMarkupExtension()
            : $"{{{expr.Description}}}";

        var searchRoot = (UnsafeFields.GetHost(expr) as AvaloniaObject) ?? target;
        var providerMatch = key is not null && (key is not string || keyText.Length > 0)
            ? ResourceScopeResolver.FindResourceProvider(searchRoot, key, overrideTheme ? themeVariant : null, sourceLocator)
            : null;

        var hasDiagVal = diag.Priority != BindingPriority.Unset &&
            !ReferenceEquals(diag.Value, AvaloniaProperty.UnsetValue);
        var isResolved = hasExprVal || providerMatch is not null || hasDiagVal;
        var resolvedVal = hasExprVal
            ? rawVal
            : providerMatch is not null
                ? providerMatch.Value
                : hasDiagVal
                    ? diag.Value
                    : null;

        if (providerMatch is null && key is not null && UnsafeFields.GetProvider(expr) is { } directProvider)
        {
            providerMatch = new ResourceLookupMatch(
                key,
                keyText,
                resolvedVal,
                resolvedVal?.GetType(),
                directProvider as IResourceDictionary,
                directProvider,
                directProvider.GetType().Name,
                themeVariant,
                SourceLocation: null);
        }

        return new PropertyDynamicResourceDetails(
            key ?? expr.Description,
            keyText,
            xaml,
            themeVariant,
            resolvedVal,
            isResolved,
            isLocalBinding,
            providerMatch);
    }

    private static PropertyTemplateBindingDetails BuildTemplateBindingDetails(
        AvaloniaObject target,
        TemplateBindingExpression expr,
        bool isLocalBinding)
    {
        var sourceProp = UnsafeFields.GetProperty(expr);
        var mode = UnsafeFields.GetMode(expr) ?? BindingMode.OneWay;
        var converter = UnsafeFields.GetConverter(expr);
        var converterParameter = UnsafeFields.GetConverterParameter(expr);
        var converterCulture = UnsafeFields.GetConverterCulture(expr);
        var templatedParent = (target as StyledElement)?.TemplatedParent;
        var displayName = sourceProp is not null
            ? PropertyExpressionRecipe.FormatPropertyName(sourceProp)
            : expr.Description;
        var xaml = sourceProp is not null
            ? new TemplateBindingRecipe(sourceProp, mode, converter, converterParameter, converterCulture).FormatMarkupExtension()
            : expr.Description;

        return new PropertyTemplateBindingDetails(
            sourceProp,
            displayName,
            xaml,
            mode,
            converter,
            converterParameter,
            converterCulture,
            templatedParent,
            isLocalBinding);
    }

    private static IReadOnlyList<PropertyInheritanceHop> WalkInheritanceChain(
        AvaloniaObject target,
        AvaloniaProperty property,
        bool originOnly)
    {
        var chain = new List<PropertyInheritanceHop>();
        var visited = new HashSet<AvaloniaObject>(ReferenceEqualityComparer.Instance);
        var current = target.InheritanceParent;

        for (var depth = 0; depth < MaxInheritanceWalkDepth && current is not null && visited.Add(current); depth++)
        {
            var hopDiag = current.GetDiagnostic(property);
            var isOrigin = hopDiag.Priority != BindingPriority.Inherited;

            if (!originOnly || isOrigin)
            {
                var hopSummary = GetPropertyValueSourceSummary(current, property);
                var val = ReferenceEquals(hopDiag.Value, AvaloniaProperty.UnsetValue) ? null : hopDiag.Value;
                chain.Add(new PropertyInheritanceHop(
                    current,
                    FormatElementLabel(current),
                    hopDiag.Priority,
                    hopSummary.ExpressionKind,
                    hopSummary.ExpressionSummary,
                    val,
                    isOrigin));
            }

            if (isOrigin)
            {
                break;
            }

            current = current.InheritanceParent;
        }

        return chain;
    }

    private static IReadOnlyList<PropertyPrecedenceLayer> BuildPrecedenceStack(
        AvaloniaObject target,
        ValueStore store,
        AvaloniaProperty property,
        AvaloniaPropertyValue diag,
        IDisposable? localBinding,
        IReadOnlyList<PropertyInheritanceHop> inheritanceChain,
        ISourceLocator? sourceLocator)
    {
        var rawLayers = new List<PropertyPrecedenceLayer>();
        var diagnosticFrames = BuildDiagnosticFrameMap(target, property);
        var localFrameCovered = false;

        // Walk frames in reverse so later / higher-priority frames within the same BindingPriority
        // stay ahead after stable sorting by Priority ascending.
        var frames = store.Frames;
        for (var i = frames.Count - 1; i >= 0; i--)
        {
            var frame = frames[i];
            if (!frame.Contains(property) || !TryGetFrameEntry(frame, property, out var entry) || entry is null)
            {
                continue;
            }

            var isActive = frame.IsActive();
            if (frame.Priority == BindingPriority.LocalValue)
            {
                localFrameCovered = true;
            }

            var (exprKind, exprText, value) = DescribeFrameEntry(entry);
            var sourceLabel = FormatPriorityLabel(frame.Priority);
            string? selectorText = null;
            SourceLocation? sourceLocation = null;

            if (frame is StyleInstance { Source: { } styleSource })
            {
                selectorText = FormatStyleSourceSelector(styleSource);
                sourceLocation = sourceLocator?.Locate(styleSource);
                sourceLabel = styleSource is ControlTheme ? "Theme" : "Style";
            }
            else if (diagnosticFrames.TryGetValue(frame.Priority, out var matchedDiag))
            {
                selectorText = matchedDiag.Selector;
                sourceLocation = sourceLocator?.Locate(matchedDiag.Source);
            }

            rawLayers.Add(new PropertyPrecedenceLayer(
                frame.Priority,
                sourceLabel,
                selectorText,
                sourceLocation,
                exprKind,
                exprText,
                value,
                isActive,
                IsWinning: false,
                IsDefaultValue: false));
        }

        var layers = rawLayers.OrderBy(static l => l.Priority).ToList();

        if (!localFrameCovered && (localBinding is not null || diag.Priority == BindingPriority.LocalValue))
        {
            var localKind = PropertyExpressionKind.None;
            string? localExprText = null;
            if (localBinding is UntypedBindingExpressionBase localExpr)
            {
                localKind = ClassifyExpression(localExpr);
                (_, localExprText) = FormatExpressionSummaryAndXaml(localExpr, TryGetBindingMode(localExpr));
            }
            else if (localBinding is not null)
            {
                localKind = PropertyExpressionKind.Observable;
                localExprText = DescribeObservableBindingEntry(localBinding, out _);
            }

            var localValue = diag.Priority == BindingPriority.LocalValue && !ReferenceEquals(diag.Value, AvaloniaProperty.UnsetValue)
                ? diag.Value
                : null;

            var insertIndex = 0;
            while (insertIndex < layers.Count && layers[insertIndex].Priority < BindingPriority.LocalValue)
            {
                insertIndex++;
            }

            layers.Insert(insertIndex, new PropertyPrecedenceLayer(
                BindingPriority.LocalValue,
                "Local",
                SelectorText: null,
                SourceLocation: null,
                localKind,
                localExprText,
                localValue,
                IsActive: true,
                IsWinning: false,
                IsDefaultValue: false));
        }

        if (inheritanceChain.Count > 0)
        {
            var origin = inheritanceChain[^1];
            if (origin.Priority != BindingPriority.Unset)
            {
                layers.Add(new PropertyPrecedenceLayer(
                    BindingPriority.Inherited,
                    "Inherited",
                    $"from {origin.ElementLabel}",
                    SourceLocation: null,
                    origin.ExpressionKind,
                    origin.ExpressionSummary,
                    origin.Value,
                    IsActive: true,
                    IsWinning: false,
                    IsDefaultValue: false));
            }
        }

        if (TryGetDefaultValue(target, property, out var defaultValue))
        {
            layers.Add(new PropertyPrecedenceLayer(
                BindingPriority.Unset,
                "Default",
                SelectorText: property.OwnerType.Name,
                SourceLocation: null,
                PropertyExpressionKind.None,
                ExpressionText: null,
                defaultValue,
                IsActive: true,
                IsWinning: false,
                IsDefaultValue: true));
        }

        var winningIndex = FindWinningLayerIndex(layers, diag.Priority);
        if (winningIndex >= 0)
        {
            layers[winningIndex] = layers[winningIndex] with { IsWinning = true };
        }

        return layers;
    }

    private static int FindWinningLayerIndex(List<PropertyPrecedenceLayer> layers, BindingPriority effectivePriority)
    {
        if (layers.Count == 0)
        {
            return -1;
        }

        if (effectivePriority == BindingPriority.Unset)
        {
            for (var i = 0; i < layers.Count; i++)
            {
                if (layers[i].IsDefaultValue)
                {
                    return i;
                }
            }

            return 0;
        }

        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            if (layer is { IsActive: true, IsDefaultValue: false } && layer.Priority == effectivePriority)
            {
                return i;
            }
        }

        for (var i = 0; i < layers.Count; i++)
        {
            if (layers[i].IsActive && !layers[i].IsDefaultValue)
            {
                return i;
            }
        }

        return 0;
    }

    private static Dictionary<BindingPriority, (object Source, string? Selector)> BuildDiagnosticFrameMap(
        AvaloniaObject target,
        AvaloniaProperty property)
    {
        var map = new Dictionary<BindingPriority, (object Source, string? Selector)>();
        if (target is not StyledElement styled)
        {
            return map;
        }

        var applied = styled.GetValueStoreDiagnostic().AppliedFrames;
        for (var i = applied.Count - 1; i >= 0; i--)
        {
            var frame = applied[i];
            if (!frame.IsActive || frame.Source is null || map.ContainsKey(frame.Priority))
            {
                continue;
            }

            foreach (var entry in frame.Values)
            {
                if (ReferenceEquals(entry.Property, property))
                {
                    map[frame.Priority] = (frame.Source, FormatStyleSourceSelector(frame.Source));
                    break;
                }
            }
        }

        return map;
    }

    private static (PropertyExpressionKind Kind, string? ExprText, object? Value) DescribeFrameEntry(IValueEntry entry)
    {
        var rawValue = TryGetFrameEntryValue(entry, out var entryValue) ? entryValue : AvaloniaProperty.UnsetValue;
        var cleanValue = ReferenceEquals(rawValue, AvaloniaProperty.UnsetValue) ? null : rawValue;

        if (entry is UntypedBindingExpressionBase expr)
        {
            var kind = ClassifyExpression(expr);
            var (_, xaml) = FormatExpressionSummaryAndXaml(expr, TryGetBindingMode(expr));
            return (kind, xaml, cleanValue);
        }

        if (IsGenericBindingEntryBase(entry.GetType()))
        {
            var obsName = DescribeObservableBindingEntry(entry, out _);
            return (PropertyExpressionKind.Observable, obsName, cleanValue);
        }

        return (PropertyExpressionKind.None, null, cleanValue);
    }

    private static string DescribeObservableBindingEntry(object entry, out object? observableInstance)
    {
        observableInstance = null;
        var type = entry.GetType();

        var sourceProp = ObservableEntrySourcePropertyCache.GetOrAdd(
            type,
            static t => t.GetProperty("Source", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
        if (sourceProp is not null)
        {
            try
            {
                observableInstance = sourceProp.GetValue(entry);
            }
            catch
            {
                observableInstance = null;
            }
        }

        if (observableInstance is not null)
        {
            return observableInstance.GetType().Name;
        }

        if (type.IsGenericType)
        {
            var args = type.GetGenericArguments();
            if (args.Length > 0)
            {
                return $"IObservable<{args[0].Name}>";
            }
        }

        return "IObservable";
    }

    private static bool TryGetDefaultValue(AvaloniaObject target, AvaloniaProperty property, out object? defaultValue)
    {
        if (property.IsDirect)
        {
            defaultValue = null;
            return false;
        }

        var metadata = property.GetMetadata(target.GetType());
        if (metadata is IStyledPropertyMetadata styledMeta)
        {
            defaultValue = styledMeta.DefaultValue;
            return true;
        }

        defaultValue = null;
        return false;
    }

    private static PropertyXamlSourceHint? TryReadXamlSourceHint(
        AvaloniaObject target,
        AvaloniaProperty property,
        ISourceLocator? sourceLocator,
        SourceSnippetReader? snippetReader)
    {
        if (sourceLocator is null || snippetReader is null)
        {
            return null;
        }

        var location = sourceLocator.Locate(target);
        if (location is not { IsLocalFile: true })
        {
            return null;
        }

        var snippet = snippetReader.ReadSnippet(location, contextLines: 0);
        if (snippet?.TargetStartTagText is not { } startTag)
        {
            return null;
        }

        var attrName = PropertyExpressionRecipe.FormatPropertyName(property);
        var peek = snippetReader.PeekAttribute(startTag, attrName);
        if (peek is null)
        {
            return null;
        }

        return new PropertyXamlSourceHint(peek.AttributeName, peek.RawValue, peek.IsMarkupExtension, location);
    }

    private static string FormatPriorityLabel(BindingPriority priority)
    {
        return priority switch
        {
            BindingPriority.LocalValue => "Local",
            BindingPriority.Style => "Style",
            BindingPriority.StyleTrigger => "Trigger",
            BindingPriority.Template => "Template",
            BindingPriority.Animation => "Animation",
            BindingPriority.Inherited => "Inherited",
            _ => priority.ToString(),
        };
    }

    private static string? FormatStyleSourceSelector(object source)
    {
        switch (source)
        {
            case Style style:
            {
                StyleBase? current = style;
                var selectors = new Stack<string>();
                while (current is not null)
                {
                    switch (current)
                    {
                        case Style { Selector: { } selector }:
                            selectors.Push(selector.ToString());
                            break;
                        case ControlTheme theme:
                            selectors.Push($"Theme {theme.TargetType?.Name}");
                            break;
                    }

                    current = current.Parent as StyleBase;
                }

                return string.Concat(selectors).Replace("^", string.Empty, StringComparison.Ordinal);
            }
            case ControlTheme controlTheme:
                return controlTheme.TargetType?.Name;
            default:
                return source.ToString();
        }
    }
}
