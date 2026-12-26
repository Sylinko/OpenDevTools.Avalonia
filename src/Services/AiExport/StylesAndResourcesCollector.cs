using System.Text;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Services.AiExport;

/// <summary>
/// Exports active style value frames (winning-first) and scoped resource definitions.
/// </summary>
internal static class StylesAndResourcesCollector
{
    public static AiMarkdownSection BuildActiveStylesSection(
        StyledElement styledElement,
        ISourceLocator? sourceLocator,
        AiExportBudget budget,
        SensitiveDataRedactor redactor)
    {
        var section = new AiMarkdownSection("Active Styles", AiMarkdownPriority.P1HighSignal, maxItems: Math.Max(12, budget.MaxBatchItems / 2));

        // Same winning-first ordering fixed in Wave 1: AppliedFrames is earliest-first, reverse before stable Priority sort.
        var frames = AvaloniaInternals.GetStyleValueFrames(styledElement)
            .Reverse()
            .OrderBy(static f => f.Priority)
            .ToList();

        var localProps = new HashSet<AvaloniaProperty>();
        foreach (var prop in AvaloniaPropertyRegistry.Instance.GetRegistered(styledElement))
        {
            try
            {
                if (styledElement.GetDiagnostic(prop).Priority == BindingPriority.LocalValue)
                {
                    localProps.Add(prop);
                }
            }
            catch
            {
                // Best-effort probe.
            }
        }

        var claimedByStyle = new HashSet<AvaloniaProperty>();
        foreach (var frame in frames)
        {
            if (!frame.IsActive || frame.Type == IValueFrameDiagnostic.FrameType.Local)
            {
                continue;
            }

            var setterParts = new List<string>();
            foreach (var (prop, rawVal) in frame.Values)
            {
                var overriddenTag = localProps.Contains(prop)
                    ? " [overridden by LocalValue]"
                    : !claimedByStyle.Add(prop)
                        ? " [overridden]"
                        : string.Empty;
                var isSensitiveProp = SensitiveDataRedactor.IsSensitiveControlTextProperty(styledElement, prop, prop.Name);
                var rawFormatted = PropertyEntry.FormatValueSummary(rawVal);
                var valSummary = isSensitiveProp
                    ? redactor.RedactValue("password", rawFormatted, isUserText: true)
                    : redactor.RedactValue(prop.Name, rawFormatted);
                valSummary = MarkdownFence.TruncateWithMarker(valSummary, Math.Min(80, budget.MaxValueCharacters));
                setterParts.Add($"{MarkdownFence.InlineCode($"{prop.Name}={valSummary}")}{overriddenTag}");
            }

            if (setterParts.Count == 0)
            {
                continue;
            }

            var description = DescribeFrameSource(frame.Source);
            var location = frame.Source is not null && sourceLocator is not null ? sourceLocator.Locate(frame.Source) : null;
            var locPart = location is not null ? $" ({location.DisplayText})" : string.Empty;
            var line = $"- {MarkdownFence.InlineCode(description)}{locPart}: {string.Join(", ", setterParts)}";
            section.Items.Add(new AiMarkdownItem(line));
        }

        return section;
    }

    public static AiMarkdownSection BuildResourcesSection(
        ScopedResourcesSnapshot snapshot,
        AiExportBudget budget,
        SensitiveDataRedactor redactor)
    {
        var section = new AiMarkdownSection(
            $"Scoped Resources (Theme: {snapshot.EffectiveThemeVariant})",
            AiMarkdownPriority.P1HighSignal,
            maxItems: budget.MaxBatchItems);

        foreach (var def in snapshot.Definitions)
        {
            var sb = new StringBuilder();
            sb.Append($"- `{def.KeyText}` [{def.ScopeTier}]");
            if (def.MatchedThemeVariant is { } theme)
            {
                sb.Append($" ({theme})");
            }

            var valSummary = redactor.RedactValue(def.KeyText, PropertyEntry.FormatValueSummary(def.Value));
            valSummary = MarkdownFence.TruncateWithMarker(valSummary, budget.MaxValueCharacters);
            sb.Append($" = {MarkdownFence.InlineCode(valSummary)} from `{def.OwnerLabel}`");
            if (def.SourceLocation is { } loc)
            {
                sb.Append($" ({loc.DisplayText})");
            }

            if (def.IsShadowed)
            {
                sb.Append($" [shadowed by `{def.ShadowedByOwnerLabel}`]");
            }

            section.Items.Add(new AiMarkdownItem(
                sb.ToString(),
                def.IsShadowed ? AiMarkdownPriority.P2Context : AiMarkdownPriority.P1HighSignal));
        }

        return section;
    }

    private static string DescribeFrameSource(object? source)
    {
        switch (source)
        {
            case Style style:
            {
                StyleBase? current = style;
                var parts = new Stack<string>();
                while (current is not null)
                {
                    switch (current)
                    {
                        case Style { Selector: { } sel }:
                            parts.Push(sel.ToString());
                            break;
                        case ControlTheme theme:
                            parts.Push($"Theme {theme.TargetType?.Name}");
                            break;
                    }

                    current = current.Parent as StyleBase;
                }

                return string.Concat(parts).Replace("^", string.Empty, StringComparison.Ordinal);
            }
            case ControlTheme controlTheme:
                return controlTheme.TargetType?.Name ?? "ControlTheme";
            default:
                return source?.ToString() ?? "(style)";
        }
    }
}
