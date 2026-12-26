using Avalonia.Data.Core;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.PropertyStore;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;

namespace OpenDevTools.Avalonia.Internals;

internal static partial class AvaloniaInternals
{
    public static PropertyExpressionRecipe? CaptureLocalExpressionRecipe(
        AvaloniaObject target,
        AvaloniaProperty property)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(property);

        var store = target.GetValueStore();
        var localBindings = UnsafeFields.GetLocalValueBindings(store);
        object? candidate;
        if (localBindings is not null && localBindings.TryGetValue(property.Id, out var localBinding))
        {
            candidate = localBinding;
        }
        else
        {
            var diag = target.GetDiagnostic(property);
            if (diag.Priority == BindingPriority.LocalValue)
            {
                return null;
            }

            candidate = FindWinningFrameEntry(
                store,
                property,
                minPriority: diag.Priority == BindingPriority.Unset ? null : diag.Priority,
                exactPriority: null,
                immediateOnly: true,
                expressionsOnly: true);
        }

        return candidate switch
        {
            DynamicResourceExpression dynExpr => CaptureDynamicResourceRecipe(dynExpr),
            TemplateBindingExpression tplExpr => CaptureTemplateBindingRecipe(tplExpr),
            BindingExpression bindingExpr => CaptureBindingExpressionRecipe(target, property, bindingExpr),
            MultiBindingExpression multiExpr => CaptureMultiBindingRecipe(multiExpr),
            _ => null,
        };
    }

    public static bool TryApplyExpression(
        AvaloniaObject target,
        AvaloniaProperty property,
        PropertyExpressionRecipe recipe,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(recipe);

        error = null;
        if (property.IsReadOnly)
        {
            error = $"Property '{property.Name}' is read-only.";
            return false;
        }

        try
        {
            var binding = recipe.ToBindingBase();
            AttachNameScopeIfNeeded(target, binding);

            var store = target.GetValueStore();
            var localBindings = UnsafeFields.GetLocalValueBindings(store);
            IDisposable? previousLocalBinding = null;
            localBindings?.TryGetValue(property.Id, out previousLocalBinding);
            var previousTpl = FindWinningFrameEntry(
                store,
                property,
                minPriority: null,
                exactPriority: BindingPriority.Template,
                immediateOnly: true,
                expressionsOnly: true) as TemplateBindingExpression;

            // Bind first so invalid syntax throws before disposing the control's live binding.
            target.Bind(property, binding);

            if (recipe is TemplateBindingRecipe)
            {
                previousLocalBinding?.Dispose();
                if (previousTpl is not null)
                {
                    var currentTpl = FindWinningFrameEntry(
                        store,
                        property,
                        minPriority: null,
                        exactPriority: BindingPriority.Template,
                        immediateOnly: true,
                        expressionsOnly: true) as TemplateBindingExpression;
                    if (!ReferenceEquals(currentTpl, previousTpl))
                    {
                        previousTpl.Dispose();
                    }
                }
            }
            else if (previousTpl is not null)
            {
                previousTpl.Dispose();
            }

            return true;
        }
        catch (Exception ex)
        {
            error = (ex.InnerException ?? ex).Message;
            return false;
        }
    }

    public static void DetachLocalExpression(
        AvaloniaObject target,
        AvaloniaProperty property,
        bool keepCurrentValue)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(property);

        var hadValue = false;
        object? capturedValue = null;
        if (keepCurrentValue)
        {
            var current = target.GetValue(property);
            if (!ReferenceEquals(current, AvaloniaProperty.UnsetValue))
            {
                capturedValue = current;
                hadValue = true;
            }
        }

        DisposeLocalAndTemplateBindingsIfPresent(target.GetValueStore(), property);

        if (keepCurrentValue && hadValue && !property.IsReadOnly)
        {
            target.SetValue(property, capturedValue);
        }
        else if (property is { IsDirect: false, IsReadOnly: false })
        {
            target.ClearValue(property);
        }
    }

    public static void ClearValueAndDetachLocalBindings(
        AvaloniaObject target,
        AvaloniaProperty property)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(property);

        if (property.IsReadOnly)
        {
            return;
        }

        DisposeLocalAndTemplateBindingsIfPresent(target.GetValueStore(), property);
        target.ClearValue(property);
    }

    public static bool TryUpdateBindingTarget(
        AvaloniaObject target,
        AvaloniaProperty property)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(property);

        var state = ResolvePropertyState(target, property);
        if (state.WinningEntry is not BindingExpressionBase expr)
        {
            return false;
        }

        if (expr is UntypedBindingExpressionBase { IsRunning: false })
        {
            return false;
        }

        try
        {
            expr.UpdateTarget();
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        if (expr is UntypedBindingExpressionBase untypedExpr &&
            TryGetExpressionValue(untypedExpr, out var exprValue))
        {
            if (state.IsLocalBinding)
            {
                if (!ReferenceEquals(exprValue, AvaloniaProperty.UnsetValue) &&
                    !property.IsReadOnly &&
                    (state.Diagnostic.IsOverriddenCurrentValue || !AreValuesEquivalent(target.GetValue(property), exprValue)))
                {
                    target.SetValue(property, exprValue);
                }
            }
            else if (state.Diagnostic.IsOverriddenCurrentValue && property is { IsReadOnly: false, IsDirect: false })
            {
                // ClearValue resets EffectiveValue.IsOverridenCurrentValue and re-evaluates against the real current entry.
                target.ClearValue(property);
            }
        }

        return true;
    }

    public static bool TryUpdateBindingSource(
        AvaloniaObject target,
        AvaloniaProperty property)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(property);

        var state = ResolvePropertyState(target, property);
        if (state.WinningEntry is not BindingExpressionBase expr)
        {
            return false;
        }

        if (expr is UntypedBindingExpressionBase { IsRunning: false })
        {
            return false;
        }

        try
        {
            expr.UpdateSource();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static DynamicResourceRecipe? CaptureDynamicResourceRecipe(DynamicResourceExpression expr)
    {
        return UnsafeFields.GetResourceKey(expr) is { } key
            ? new DynamicResourceRecipe(key)
            : null;
    }

    private static TemplateBindingRecipe? CaptureTemplateBindingRecipe(TemplateBindingExpression expr)
    {
        if (UnsafeFields.GetProperty(expr) is not { } sourceProp)
        {
            return null;
        }

        return new TemplateBindingRecipe(
            sourceProp,
            UnsafeFields.GetMode(expr) ?? BindingMode.OneWay,
            UnsafeFields.GetConverter(expr),
            UnsafeFields.GetConverterParameter(expr),
            UnsafeFields.GetConverterCulture(expr));
    }

    private static ReflectionBindingRecipe? CaptureBindingExpressionRecipe(
        AvaloniaObject target,
        AvaloniaProperty property,
        BindingExpression expr)
    {
        var (canEdit, _) = CheckBindingEditability(expr);
        return canEdit
            ? ExtractBindingRecipeCore(target, property, expr, normalizeDefaults: false)
            : null;
    }

    private static MultiBindingRecipe? CaptureMultiBindingRecipe(MultiBindingExpression expr)
    {
        var rawBindings = UnsafeFields.GetBindings(expr);
        if (rawBindings is null)
        {
            return null;
        }

        var (stringFormat, innerConverter) = UnwrapStringFormatConverter(expr.Converter);
        return new MultiBindingRecipe(
            [.. rawBindings],
            stringFormat,
            innerConverter,
            expr.ConverterParameter,
            expr.ConverterCulture,
            PropertyExpressionRecipe.FromBindingValue(expr.FallbackValue),
            PropertyExpressionRecipe.FromBindingValue(expr.TargetNullValue));
    }

    private static void AttachNameScopeIfNeeded(AvaloniaObject target, BindingBase binding)
    {
        if (target is not ILogical logical || logical.FindNameScope() is not { } nameScope)
        {
            return;
        }

        AttachNameScopeRecursive(binding, nameScope);
    }

    private static void AttachNameScopeRecursive(BindingBase binding, INameScope nameScope)
    {
        switch (binding)
        {
            case ReflectionBinding rb when rb.NameScope is null || !rb.NameScope.TryGetTarget(out _):
                rb.NameScope = new WeakReference<INameScope?>(nameScope);
                break;
            case MultiBinding mb:
                foreach (var child in mb.Bindings)
                {
                    AttachNameScopeRecursive(child, nameScope);
                }

                break;
        }
    }

    private static void DisposeLocalAndTemplateBindingsIfPresent(ValueStore store, AvaloniaProperty property)
    {
        var localBindings = UnsafeFields.GetLocalValueBindings(store);
        if (localBindings is not null && localBindings.TryGetValue(property.Id, out var existing))
        {
            existing.Dispose();
        }

        if (FindWinningFrameEntry(
                store,
                property,
                minPriority: null,
                exactPriority: BindingPriority.Template,
                immediateOnly: true,
                expressionsOnly: true) is TemplateBindingExpression tplExpr)
        {
            tplExpr.Dispose();
        }
    }
}
