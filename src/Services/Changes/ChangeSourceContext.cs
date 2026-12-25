using Avalonia.Markup.Xaml.MarkupExtensions;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Services.Changes;

internal sealed record StyleProvenanceInfo(
    string SelectorDescription,
    SourceLocation? SourceLocation,
    string? OriginalExpression);

internal sealed record ChangeSourceContext(
    string ElementTreePath,
    SourceLocation? NearestAncestorSource,
    string? NearestAncestorDescription,
    IReadOnlyList<string> ElementClasses,
    string? DataContextTypeName,
    StyleProvenanceInfo? StyleProvenance)
{
    public static ChangeSourceContext Empty { get; } = new(string.Empty, null, null, [], null, null);
}

internal static class ChangeContextCapture
{
    private const int MaxTreeDepth = 32;

    public static ChangeSourceContext Capture(
        PropertyMutationRecord record,
        object rootTarget,
        ISourceLocator sourceLocator)
    {
        var treePath = string.Empty;
        SourceLocation? nearestAncestorSource = null;
        string? nearestAncestorDescription = null;
        IReadOnlyList<string> elementClasses = [];
        string? dataContextTypeName = null;
        StyleProvenanceInfo? styleProvenance = null;

        try
        {
            (treePath, nearestAncestorSource, nearestAncestorDescription) = CaptureTreePathAndAncestor(rootTarget, sourceLocator);
        }
        catch
        {
            // Keep context capture best-effort for off-thread or non-visual targets.
        }

        try
        {
            if (rootTarget is StyledElement styledRoot)
            {
                var classes = new List<string>();
                foreach (var className in styledRoot.Classes)
                {
                    if (!className.StartsWith(':'))
                    {
                        classes.Add(className);
                    }
                }

                elementClasses = classes;
                dataContextTypeName = styledRoot.DataContext?.GetType().Name;
            }
        }
        catch
        {
            // Ignore errors reading Classes or DataContext during mutation capture.
        }

        try
        {
            styleProvenance = CaptureStyleProvenance(record, sourceLocator);
        }
        catch
        {
            // Ignore diagnostics errors on detached or custom elements.
        }

        return new ChangeSourceContext(
            treePath,
            nearestAncestorSource,
            nearestAncestorDescription,
            elementClasses,
            dataContextTypeName,
            styleProvenance);
    }

    private static (string TreePath, SourceLocation? AncestorSource, string? AncestorDescription) CaptureTreePathAndAncestor(
        object rootTarget,
        ISourceLocator sourceLocator)
    {
        var segments = new List<string>();
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        SourceLocation? firstExternalSource = null;
        string? firstExternalDescription = null;
        SourceLocation? firstLocalSource = null;
        string? firstLocalDescription = null;

        object? current = rootTarget;
        var depth = 0;

        while (current is not null && current is not Application && depth < MaxTreeDepth && visited.Add(current))
        {
            var description = FormatNodeDescription(current);
            segments.Add(description);

            if (depth > 0 && firstLocalSource is null)
            {
                var loc = sourceLocator.Locate(current);
                if (loc is not null)
                {
                    if (loc.IsLocalFile)
                    {
                        firstLocalSource = loc;
                        firstLocalDescription = description;
                    }
                    else if (firstExternalSource is null)
                    {
                        firstExternalSource = loc;
                        firstExternalDescription = description;
                    }
                }
            }

            current = current switch
            {
                Visual visual => visual.GetVisualParent() ?? visual.Parent,
                StyledElement styledElement => styledElement.Parent,
                _ => null,
            };
            depth++;
        }

        segments.Reverse();
        var treePath = string.Join(" > ", segments);
        return firstLocalSource is not null
            ? (treePath, firstLocalSource, firstLocalDescription)
            : (treePath, firstExternalSource, firstExternalDescription);
    }

    private static StyleProvenanceInfo? CaptureStyleProvenance(
        PropertyMutationRecord record,
        ISourceLocator sourceLocator)
    {
        if (record.AvaloniaProperty is not { } property ||
            record.Target is not StyledElement styledTarget ||
            record.OldPriority is not (BindingPriority.Style or BindingPriority.StyleTrigger or BindingPriority.Template or BindingPriority.Animation))
        {
            return null;
        }

        var frames = AvaloniaInternals.GetStyleValueFrames(styledTarget);
        IValueFrameDiagnostic? fallbackFrame = null;
        object? fallbackRawValue = null;
        IValueFrameDiagnostic? matchedFrame = null;
        object? matchedRawValue = null;

        // ValueStore.AppliedFrames is ordered earliest-declared first while Avalonia resolves
        // same-priority ties last-declared-wins; LINQ OrderBy is stable, so reverse first to match winning frames first.
        foreach (var frame in frames.Reverse().OrderBy(static f => f.Priority))
        {
            if (!frame.IsActive || frame.Type == IValueFrameDiagnostic.FrameType.Local)
            {
                continue;
            }

            var hasProperty = false;
            object? rawValue = null;
            foreach (var (frameProp, frameVal) in frame.Values)
            {
                if (ReferenceEquals(frameProp, property))
                {
                    hasProperty = true;
                    rawValue = frameVal;
                    break;
                }
            }

            if (!hasProperty)
            {
                continue;
            }

            if (fallbackFrame is null)
            {
                fallbackFrame = frame;
                fallbackRawValue = rawValue;
            }

            if (frame.Priority >= record.OldPriority.Value)
            {
                matchedFrame = frame;
                matchedRawValue = rawValue;
                break;
            }
        }

        var selectedFrame = matchedFrame ?? fallbackFrame;
        var selectedRawValue = matchedFrame is not null ? matchedRawValue : fallbackRawValue;
        if (selectedFrame is null)
        {
            return null;
        }

        var selectorDescription = BuildFrameDescription(selectedFrame);
        var sourceLocation = selectedFrame.Source is not null ? sourceLocator.Locate(selectedFrame.Source) : null;
        var expression = FormatOriginalExpression(selectedRawValue);

        return new StyleProvenanceInfo(selectorDescription, sourceLocation, expression);
    }

    private static string BuildFrameDescription(IValueFrameDiagnostic frame)
    {
        var sourceText = SourceToString(frame.Source);
        return (frame.Type, sourceText) switch
        {
            (IValueFrameDiagnostic.FrameType.Template, _) => $"Template {sourceText}".TrimEnd(),
            (IValueFrameDiagnostic.FrameType.Theme, _) => $"Theme {sourceText}".TrimEnd(),
            (_, { Length: > 0 }) => sourceText,
            _ => frame.Priority.ToString(),
        };
    }

    private static string? SourceToString(object? source)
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
                            selectors.Push("Theme " + theme.TargetType?.Name);
                            break;
                    }

                    current = current.Parent as StyleBase;
                }

                return string.Concat(selectors).Replace("^", string.Empty, StringComparison.Ordinal);
            }
            case ControlTheme controlTheme:
                return controlTheme.TargetType?.Name;
            default:
                return source?.ToString();
        }
    }

    private static string? FormatOriginalExpression(object? rawValue)
    {
        return rawValue switch
        {
            DynamicResourceExtension { ResourceKey: { } dynamicKey } => $"{{DynamicResource {dynamicKey}}}",
            StaticResourceExtension { ResourceKey: { } staticKey } => $"{{StaticResource {staticKey}}}",
            Binding binding => string.IsNullOrEmpty(binding.Path) ? "{Binding}" : $"{{Binding {binding.Path}}}",
            CompiledBindingExtension { Path: { } path } => $"{{Binding {path}}}",
            CompiledBindingExtension => "{Binding}",
            CompiledBinding compiled => compiled.Path is not null ? $"{{Binding {compiled.Path}}}" : "{Binding}",
            TemplateBinding { Property: { } property } => $"{{TemplateBinding {property.OwnerType.Name}.{property.Name}}}",
            TemplateBinding => "{TemplateBinding}",
            _ => null,
        };
    }

    private static string FormatNodeDescription(object node)
    {
        var typeName = node.GetType().Name;
        if (node is StyledElement styledElement && !string.IsNullOrEmpty(styledElement.Name))
        {
            return $"{typeName}#{styledElement.Name}";
        }

        return typeName;
    }
}
