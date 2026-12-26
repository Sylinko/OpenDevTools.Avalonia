using System.Reflection;
using System.Text;
using Avalonia.Controls.Presenters;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services.Changes;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Services.AiExport;

/// <summary>
/// Exports high-signal non-default properties, binding errors, and full value-source provenance.
/// </summary>
internal static class PropertiesProvenanceCollector
{
    public static AiMarkdownSection BuildKeyPropertiesSection(
        AvaloniaObject target,
        DevToolsChangeLedger? changeLedger,
        ISourceLocator? sourceLocator,
        SourceSnippetReader? snippetReader,
        AiExportBudget budget,
        SensitiveDataRedactor redactor,
        bool bindingErrorsOnly = false)
    {
        var title = bindingErrorsOnly ? "Binding Errors" : "Binding Errors & Key Properties";
        var section = new AiMarkdownSection(title, AiMarkdownPriority.P1HighSignal, maxItems: Math.Max(20, budget.MaxBatchItems))
        {
            EmptyPlaceholder = bindingErrorsOnly ? "_No active binding errors detected on this element._" : null,
        };

        // Layer 1 reverse-tracking: if a PasswordChar TextBox binds its Text property, mark the leaf bound property name sensitive.
        TryRegisterPasswordBindingProperty(target, redactor);

        var modifiedProps = new HashSet<AvaloniaProperty>();
        if (changeLedger is not null)
        {
            foreach (var entry in changeLedger.Entries)
            {
                if (entry.TargetRef.TryGetTarget(out var entryTarget) && ReferenceEquals(entryTarget, target) && entry.AvaloniaProperty is { } ap)
                {
                    modifiedProps.Add(ap);
                }
            }
        }

        var errorItems = new List<AiMarkdownItem>();
        var keyItems = new List<AiMarkdownItem>();

        foreach (var prop in AvaloniaPropertyRegistry.Instance.GetRegistered(target))
        {
            PropertyValueSourceSummary summary;
            object? value;
            try
            {
                summary = AvaloniaInternals.GetPropertyValueSourceSnapshot(target, prop, out value, out _);
            }
            catch
            {
                continue;
            }

            if (summary.HasBindingError)
            {
                var provenance = TryGetProvenance(target, prop, sourceLocator, snippetReader);
                var expr = redactor.RedactFreeText(summary.ExpressionXamlText ?? summary.ExpressionSummary ?? string.Empty);
                var sb = new StringBuilder();
                sb.Append($"- `{prop.Name}` (**Binding Error**): ");
                if (!string.IsNullOrEmpty(expr))
                {
                    sb.Append(MarkdownFence.InlineCode(MarkdownFence.TruncateWithMarker(expr, budget.MaxValueCharacters)));
                    sb.Append(" -> ");
                }

                if (provenance?.Binding?.Nodes.FirstOrDefault(static n => n.IsFailedNode) is { } failedNode)
                {
                    sb.Append($"failed at `{failedNode.SegmentText}`");
                    if (failedNode.Source is not null)
                    {
                        sb.Append($" on `{failedNode.Source.GetType().Name}`");
                    }

                    sb.Append(' ');
                }

                var errorMsg = redactor.RedactFreeText(summary.ErrorMessage ?? summary.ErrorType.ToString());
                sb.Append($"({MarkdownFence.TruncateWithMarker(errorMsg, budget.MaxValueCharacters)})");
                errorItems.Add(new AiMarkdownItem(sb.ToString(), AiMarkdownPriority.P0Required));
                continue;
            }

            if (bindingErrorsOnly)
            {
                continue;
            }

            var isModified = modifiedProps.Contains(prop);
            var isExpression = summary.HasActiveExpression && summary.ExpressionKind != PropertyExpressionKind.None;
            var isLocal = summary.Priority == BindingPriority.LocalValue;
            var isAnimation = summary.Priority == BindingPriority.Animation;

            if (!isModified && !isExpression && !isLocal && !isAnimation)
            {
                continue;
            }

            var isUserText = IsUserTextProperty(target, prop);
            var isPasswordTargetText = SensitiveDataRedactor.IsSensitiveControlTextProperty(target, prop, prop.Name);
            var clrMember = FindClrPropertySafe(target.GetType(), prop.Name);
            var isSensitiveMember = SensitiveDataRedactor.IsSensitiveMember(clrMember, value);
            var rawSummary = PropertyEntry.FormatValueSummary(value);
            var safeValue = isPasswordTargetText || isSensitiveMember
                ? redactor.RedactValue(isPasswordTargetText ? "password" : "secret", rawSummary, isUserText: true)
                : redactor.RedactValue(prop.Name, rawSummary, isUserText);
            safeValue = MarkdownFence.TruncateWithMarker(safeValue, budget.MaxValueCharacters);

            var tags = new List<string>(2);
            if (isExpression)
            {
                tags.Add(summary.ExpressionKind.ToString());
            }
            else
            {
                tags.Add(summary.Priority.ToString());
            }

            if (isModified)
            {
                tags.Add("modified");
            }

            var exprPart = isExpression && !string.IsNullOrEmpty(summary.ExpressionXamlText ?? summary.ExpressionSummary)
                ? $"{MarkdownFence.InlineCode(MarkdownFence.TruncateWithMarker(redactor.RedactFreeText(summary.ExpressionXamlText ?? summary.ExpressionSummary ?? string.Empty), budget.MaxValueCharacters))} -> "
                : string.Empty;

            keyItems.Add(new AiMarkdownItem(
                $"- `{prop.Name}` (**{string.Join(", ", tags)}**): {exprPart}{MarkdownFence.InlineCode(safeValue)}",
                isModified ? AiMarkdownPriority.P0Required : AiMarkdownPriority.P1HighSignal));
        }

        section.Items.AddRange(errorItems);
        section.Items.AddRange(keyItems);
        return section;
    }

    public static AiMarkdownSection BuildSingleProvenanceSection(
        PropertyEntry entry,
        PropertyValueProvenance provenance,
        SensitiveDataRedactor redactor,
        AiExportBudget budget)
    {
        var section = new AiMarkdownSection($"Provenance: {entry.Name}", AiMarkdownPriority.P0Required, isRequired: true);
        if (entry.Owner is AvaloniaObject ownerAo)
        {
            TryRegisterPasswordBindingProperty(ownerAo, redactor);
        }

        var isPasswordControlProp = SensitiveDataRedactor.IsSensitiveControlTextProperty(entry.Owner, entry.AvaloniaProperty, entry.Name);
        var entryMember = (MemberInfo?)entry.PropertyInfo
            ?? (MemberInfo?)entry.FieldInfo
            ?? FindClrPropertySafe(entry.Owner.GetType(), entry.Name);
        var isSensitiveMember = SensitiveDataRedactor.IsSensitiveMember(entryMember, entry.Value);
        var isSensitiveEntry = isPasswordControlProp || isSensitiveMember;
        var sensitiveKey = isPasswordControlProp ? "password" : "secret";

        var summary = provenance.Summary;
        var safeVal = isSensitiveEntry
            ? redactor.RedactValue(sensitiveKey, entry.SummaryText, isUserText: true)
            : redactor.RedactValue(entry.Name, entry.SummaryText, isUserText: entry.Name is "Text" or "Content");
        section.Items.Add(new AiMarkdownItem(
            $"- **Effective Value**: {MarkdownFence.InlineCode(MarkdownFence.TruncateWithMarker(safeVal, budget.MaxValueCharacters))} (`{entry.TypeName}`)",
            AiMarkdownPriority.P0Required));
        section.Items.Add(new AiMarkdownItem(
            $"- **Priority**: `{summary.Priority}` | **Expression Kind**: `{summary.ExpressionKind}` | **Running**: `{summary.IsRunning}`",
            AiMarkdownPriority.P0Required));

        if (!string.IsNullOrEmpty(summary.ExpressionXamlText))
        {
            var safeExpr = redactor.RedactFreeText(summary.ExpressionXamlText);
            section.Items.Add(new AiMarkdownItem(
                $"- **Expression**: {MarkdownFence.InlineCode(MarkdownFence.TruncateWithMarker(safeExpr, budget.MaxValueCharacters))}",
                AiMarkdownPriority.P0Required));
        }

        if (summary.HasBindingError || !string.IsNullOrEmpty(summary.ErrorMessage))
        {
            var safeErr = redactor.RedactFreeText(summary.ErrorMessage ?? summary.ErrorType.ToString());
            section.Items.Add(new AiMarkdownItem(
                $"- **Binding Error**: `{summary.ErrorType}` — {MarkdownFence.TruncateWithMarker(safeErr, budget.MaxValueCharacters)}",
                AiMarkdownPriority.P0Required));
        }

        if (provenance.Binding is { Nodes.Count: > 0 } binding)
        {
            section.Items.Add(new AiMarkdownItem(
                $"- **Binding Mode**: `{binding.Mode}` | **Trigger**: `{binding.UpdateSourceTrigger}` | **Delay**: `{(int)Math.Round(binding.Delay.TotalMilliseconds)}ms`"));
            var lastNodeIndex = binding.Nodes.Count - 1;
            foreach (var node in binding.Nodes)
            {
                var failedTag = node.IsFailedNode ? " **[FAILED]**" : string.Empty;
                var nodeMember = node.Source is not null ? FindClrPropertySafe(node.Source.GetType(), node.SegmentText) : null;
                var isSensitiveNode = (isSensitiveEntry && node.Index == lastNodeIndex) ||
                    SensitiveDataRedactor.IsSensitiveMember(nodeMember, node.Value);
                var valText = node.IsUnsetValue
                    ? "UnsetValue"
                    : isSensitiveNode
                        ? redactor.RedactValue(sensitiveKey, PropertyEntry.FormatValueSummary(node.Value), isUserText: true)
                        : redactor.RedactValue(node.SegmentText, PropertyEntry.FormatValueSummary(node.Value));
                section.Items.Add(new AiMarkdownItem(
                    $"  - Node {node.Index.ToString(CultureInfo.InvariantCulture)} `{node.Kind}` `{node.SegmentText}` -> {MarkdownFence.InlineCode(MarkdownFence.TruncateWithMarker(valText, budget.MaxValueCharacters))}{failedTag}",
                    node.IsFailedNode ? AiMarkdownPriority.P0Required : AiMarkdownPriority.P1HighSignal));
            }
        }

        if (provenance.DynamicResource is { } dyn)
        {
            var matchInfo = dyn.ProviderMatch is { } pm
                ? $" from `{pm.OwnerLabel}` (Theme: `{pm.MatchedThemeVariant?.ToString() ?? "Default"}`{ (pm.SourceLocation is { } loc ? $", {loc.DisplayText}" : string.Empty) })"
                : " (unresolved)";
            var valText = !dyn.IsResolved
                ? "UnsetValue"
                : isSensitiveEntry
                    ? redactor.RedactValue(sensitiveKey, PropertyEntry.FormatValueSummary(dyn.ResolvedValue), isUserText: true)
                    : redactor.RedactValue(dyn.ResourceKeyText, PropertyEntry.FormatValueSummary(dyn.ResolvedValue));
            section.Items.Add(new AiMarkdownItem(
                $"- **DynamicResource**: `{dyn.ResourceKeyText}` -> {MarkdownFence.InlineCode(MarkdownFence.TruncateWithMarker(valText, budget.MaxValueCharacters))}{matchInfo}"));
        }

        if (provenance.TemplateBinding is { } tb)
        {
            var parentLabel = tb.TemplatedParent is not null ? ElementTreeCollector.FormatElementSelector(tb.TemplatedParent) : "(none)";
            section.Items.Add(new AiMarkdownItem(
                $"- **TemplateBinding**: `{tb.PropertyDisplayName}` on `{parentLabel}` (Mode: `{tb.Mode}`)"));
        }

        if (provenance.InheritanceChain.Count > 0)
        {
            var chainText = string.Join(" → ", provenance.InheritanceChain.Select(static h => h.IsOrigin ? $"**{h.ElementLabel}**" : h.ElementLabel));
            section.Items.Add(new AiMarkdownItem($"- **Inheritance**: {chainText}", AiMarkdownPriority.P2Context));
        }

        if (provenance.PrecedenceStack.Count > 0)
        {
            foreach (var layer in provenance.PrecedenceStack)
            {
                var status = layer.IsWinning ? "**[WINNING]**" : layer.IsActive ? "[active]" : "[inactive]";
                var val = isSensitiveEntry
                    ? redactor.RedactValue(sensitiveKey, PropertyEntry.FormatValueSummary(layer.Value), isUserText: true)
                    : redactor.RedactValue(entry.Name, PropertyEntry.FormatValueSummary(layer.Value));
                var loc = layer.SourceLocation is { } sl ? $" ({sl.DisplayText})" : string.Empty;
                section.Items.Add(new AiMarkdownItem(
                    $"  - `{layer.Priority}` {status} `{layer.SourceLabel}`{loc} = {MarkdownFence.InlineCode(MarkdownFence.TruncateWithMarker(val, budget.MaxValueCharacters))}",
                    layer.IsWinning ? AiMarkdownPriority.P1HighSignal : AiMarkdownPriority.P2Context));
            }
        }

        return section;
    }

    private static void TryRegisterPasswordBindingProperty(AvaloniaObject target, SensitiveDataRedactor redactor)
    {
        TextBox? passwordBox = target as TextBox is { PasswordChar: not '\0' } directBox
            ? directBox
            : target is Visual visual
                ? visual.GetSelfAndVisualAncestors().OfType<TextBox>().FirstOrDefault(static tb => tb.PasswordChar != '\0')
                : null;
        if (passwordBox is null)
        {
            return;
        }

        try
        {
            var provenance = AvaloniaInternals.GetPropertyValueProvenance(passwordBox, TextBox.TextProperty);
            if (provenance.Binding?.Nodes is { Count: > 0 } nodes)
            {
                var leaf = nodes[^1];
                if (!string.IsNullOrWhiteSpace(leaf.SegmentText))
                {
                    redactor.RegisterSensitivePropertyName(leaf.SegmentText);
                }
            }
        }
        catch
        {
            // Ignore diagnostic errors on unstarted bindings.
        }
    }

    private static PropertyInfo? FindClrPropertySafe(Type type, string propertyName)
    {
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            foreach (var prop in current.GetProperties(Flags))
            {
                if (string.Equals(prop.Name, propertyName, StringComparison.Ordinal) &&
                    prop.GetIndexParameters().Length == 0)
                {
                    return prop;
                }
            }
        }

        return null;
    }

    private static bool IsUserTextProperty(AvaloniaObject target, AvaloniaProperty prop)
    {
        return prop == TextBlock.TextProperty ||
               prop == TextBox.TextProperty ||
               prop == TextPresenter.TextProperty ||
               prop == TextPresenter.PreeditTextProperty ||
               (target is ContentControl && prop == ContentControl.ContentProperty);
    }

    private static PropertyValueProvenance? TryGetProvenance(
        AvaloniaObject target,
        AvaloniaProperty property,
        ISourceLocator? sourceLocator,
        SourceSnippetReader? snippetReader)
    {
        try
        {
            return AvaloniaInternals.GetPropertyValueProvenance(target, property, sourceLocator, snippetReader);
        }
        catch
        {
            return null;
        }
    }
}
