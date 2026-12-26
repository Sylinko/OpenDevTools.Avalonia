using System.Text;
using Avalonia.Controls.Presenters;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Services.AiExport;

/// <summary>
/// Builds element identity, ancestor path, XAML snippet, and diagnostic-preserving subtree sections.
/// </summary>
internal static class ElementTreeCollector
{
    public static AiMarkdownSection BuildTargetAndSourceSection(
        object target,
        ISourceLocator sourceLocator,
        SourceSnippetReader snippetReader,
        AiExportBudget budget,
        SensitiveDataRedactor redactor,
        bool includeSourceContext)
    {
        var section = new AiMarkdownSection("Target & Source", AiMarkdownPriority.P0Required, isRequired: true);
        var selector = FormatElementSelector(target);
        var dcType = (target as StyledElement)?.DataContext?.GetType().Name;
        var elementLine = dcType is not null
            ? $"- **Element**: {MarkdownFence.InlineCode(selector)} (`DataContext`: {MarkdownFence.InlineCode(dcType)})"
            : $"- **Element**: {MarkdownFence.InlineCode(selector)}";
        section.Items.Add(new AiMarkdownItem(elementLine, AiMarkdownPriority.P0Required, CanTruncate: false));

        if (target is TextBlock tb && !string.IsNullOrEmpty(tb.Text))
        {
            var redacted = redactor.RedactValue(nameof(TextBlock.Text), tb.Text, isUserText: true);
            section.Items.Add(new AiMarkdownItem(
                $"- **Text**: {MarkdownFence.InlineCode(MarkdownFence.TruncateWithMarker(redacted, budget.MaxValueCharacters))}"));
        }
        else if (target is TextBox textBox && !string.IsNullOrEmpty(textBox.Text))
        {
            var isPassword = SensitiveDataRedactor.IsSensitiveControl(textBox);
            var redacted = isPassword
                ? redactor.RedactValue("password", textBox.Text, isUserText: true)
                : redactor.RedactValue(nameof(TextBox.Text), textBox.Text, isUserText: true);
            section.Items.Add(new AiMarkdownItem(
                $"- **Text**: {MarkdownFence.InlineCode(MarkdownFence.TruncateWithMarker(redacted, budget.MaxValueCharacters))}"));
        }
        else if (target is TextPresenter presenter && !string.IsNullOrEmpty(presenter.Text))
        {
            var isPassword = SensitiveDataRedactor.IsSensitiveControl(presenter);
            var redacted = isPassword
                ? redactor.RedactValue("password", presenter.Text, isUserText: true)
                : redactor.RedactValue(nameof(TextPresenter.Text), presenter.Text, isUserText: true);
            section.Items.Add(new AiMarkdownItem(
                $"- **Text**: {MarkdownFence.InlineCode(MarkdownFence.TruncateWithMarker(redacted, budget.MaxValueCharacters))}"));
        }

        var location = sourceLocator.Locate(target);
        if (location is not null)
        {
            section.Items.Add(new AiMarkdownItem(
                $"- **Source**: {MarkdownFence.InlineCode(location.DisplayText)}",
                AiMarkdownPriority.P0Required,
                CanTruncate: false));
        }

        var ancestorPath = BuildAncestorPath(target);
        if (!string.IsNullOrEmpty(ancestorPath))
        {
            section.Items.Add(new AiMarkdownItem(
                $"- **Path**: {MarkdownFence.InlineCode(ancestorPath)}"));
        }

        if (includeSourceContext && location is not null)
        {
            var snippet = snippetReader.ReadSnippet(location, budget.SourceContextLines);
            if (snippet is not null)
            {
                var snippetText = FormatSnippet(snippet, budget.SourceContextLines, redactor, budget.MaxValueCharacters * 3);
                if (!string.IsNullOrWhiteSpace(snippetText))
                {
                    var lang = location.FilePath?.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) == true ? "csharp" : "xml";
                    section.Items.Add(new AiMarkdownItem(
                        MarkdownFence.CodeBlock(snippetText, lang)));
                }
            }
        }

        return section;
    }

    public static AiMarkdownSection BuildSubtreeSection(
        object rootTarget,
        ISourceLocator sourceLocator,
        AiExportBudget budget,
        SensitiveDataRedactor redactor)
    {
        var section = new AiMarkdownSection("Subtree", AiMarkdownPriority.P2Context, maxItems: Math.Max(12, budget.MaxChildrenPerNode * 3));
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        AppendSubtreeNode(rootTarget, rootTarget, depth: 0, indentLevel: 0, section, visited, sourceLocator, budget, redactor);
        return section;
    }

    public static string FormatElementSelector(object target)
    {
        var sb = new StringBuilder(target.GetType().Name);
        if (target is StyledElement styled)
        {
            if (!string.IsNullOrEmpty(styled.Name))
            {
                sb.Append('#');
                sb.Append(styled.Name);
            }

            foreach (var cls in styled.Classes)
            {
                if (cls.StartsWith(':'))
                {
                    sb.Append(cls);
                }
                else
                {
                    sb.Append('.');
                    sb.Append(cls);
                }
            }
        }

        return sb.ToString();
    }

    public static string BuildAncestorPath(object target)
    {
        var chain = new List<string>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        object? current = target;
        var steps = 0;

        while (current is not null && steps < 48 && seen.Add(current))
        {
            if (current is Application)
            {
                break;
            }

            chain.Add(FormatElementSelector(current));
            current = current is Visual v
                ? v.GetVisualParent()
                : (current as ILogical)?.LogicalParent;
            steps++;
        }

        chain.Reverse();
        return string.Join(" > ", chain);
    }

    private static void AppendSubtreeNode(
        object node,
        object rootTarget,
        int depth,
        int indentLevel,
        AiMarkdownSection section,
        HashSet<object> visited,
        ISourceLocator sourceLocator,
        AiExportBudget budget,
        SensitiveDataRedactor redactor)
    {
        if (!visited.Add(node) || node is BoxModelAdorner || AvaloniaInternals.DoesBelongToDevTools(node))
        {
            return;
        }

        // Diagnostic-preserving single-child wrapper collapse:
        // Only collapse neutral wrappers that cannot be the root cause of layout/visibility/style bugs.
        var collapsedChain = new List<string> { FormatElementSelector(node) };
        var current = node;
        while (depth < budget.MaxSubtreeDepth + 4 && !ReferenceEquals(current, rootTarget))
        {
            var onlyChild = GetSingleVisibleChildOrNull(current);
            if (onlyChild is null ||
                visited.Contains(onlyChild) ||
                !IsDiagnosticallyNeutralWrapper(current, onlyChild, sourceLocator))
            {
                break;
            }

            visited.Add(onlyChild);
            collapsedChain.Add(FormatElementSelector(onlyChild));
            current = onlyChild;
        }

        var indent = new string(' ', indentLevel * 2);
        var label = string.Join(" > ", collapsedChain);
        var flags = CollectNodeFlags(current);
        var preview = GetCompactPreview(current, redactor, Math.Min(60, budget.MaxValueCharacters));
        var line = new StringBuilder();
        line.Append(indent);
        line.Append("- ");
        line.Append(MarkdownFence.InlineCode(label));
        if (current is Visual v)
        {
            var bounds = v.Bounds;
            line.Append(CultureInfo.InvariantCulture, $" ({bounds.Width:0.##}×{bounds.Height:0.##})");
        }

        if (flags.Count > 0)
        {
            line.Append(' ');
            line.Append(string.Join(' ', flags));
        }

        if (!string.IsNullOrEmpty(preview))
        {
            line.Append(' ');
            line.Append(MarkdownFence.InlineCode(preview));
        }

        section.Items.Add(new AiMarkdownItem(
            line.ToString(),
            flags.Count > 0 || ReferenceEquals(node, rootTarget) ? AiMarkdownPriority.P1HighSignal : AiMarkdownPriority.P2Context));

        if (depth >= budget.MaxSubtreeDepth)
        {
            var childCount = GetChildren(current).Count;
            if (childCount > 0)
            {
                section.Items.Add(new AiMarkdownItem(
                    $"{indent}  - _... ({childCount.ToString(CultureInfo.InvariantCulture)} children at depth limit)_",
                    AiMarkdownPriority.P2Context,
                    CanTruncate: false));
                section.PreOmittedCount += childCount;
            }

            return;
        }

        var children = GetChildren(current);
        if (children.Count == 0)
        {
            return;
        }

        var emittedChildren = 0;
        var i = 0;
        while (i < children.Count)
        {
            if (emittedChildren >= budget.MaxChildrenPerNode)
            {
                var remaining = children.Count - i;
                section.Items.Add(new AiMarkdownItem(
                    $"{indent}  - _... (+{remaining.ToString(CultureInfo.InvariantCulture)} more children)_",
                    AiMarkdownPriority.P2Context,
                    CanTruncate: false));
                section.PreOmittedCount += remaining;
                break;
            }

            // Homogeneous repeater folding: fold >= 4 consecutive sibling items with identical shape.
            var runEnd = FindHomogeneousRunEnd(children, i, rootTarget);
            var runLength = runEnd - i;
            if (runLength >= 4)
            {
                AppendSubtreeNode(children[i], rootTarget, depth + 1, indentLevel + 1, section, visited, sourceLocator, budget, redactor);
                AppendSubtreeNode(children[i + 1], rootTarget, depth + 1, indentLevel + 1, section, visited, sourceLocator, budget, redactor);
                var omitted = runLength - 3;
                section.Items.Add(new AiMarkdownItem(
                    $"{indent}  - _... (×{omitted.ToString(CultureInfo.InvariantCulture)} similar {children[i].GetType().Name} omitted)_",
                    AiMarkdownPriority.P2Context,
                    CanTruncate: false));
                section.PreOmittedCount += omitted;
                AppendSubtreeNode(children[runEnd - 1], rootTarget, depth + 1, indentLevel + 1, section, visited, sourceLocator, budget, redactor);
                emittedChildren += 3;
                i = runEnd;
                continue;
            }

            AppendSubtreeNode(children[i], rootTarget, depth + 1, indentLevel + 1, section, visited, sourceLocator, budget, redactor);
            emittedChildren++;
            i++;
        }
    }

    private static bool IsDiagnosticallyNeutralWrapper(object wrapper, object child, ISourceLocator sourceLocator)
    {
        if (wrapper is not Visual wv || child is not Visual cv)
        {
            return false;
        }

        if (wv is StyledElement se)
        {
            if (!string.IsNullOrEmpty(se.Name))
            {
                return false;
            }

            foreach (var cls in se.Classes)
            {
                if (!cls.StartsWith(':'))
                {
                    return false;
                }
            }

            if (cv is StyledElement childSe && !ReferenceEquals(se.DataContext, childSe.DataContext))
            {
                return false;
            }
        }

        if (!wv.IsVisible || wv.Opacity < 0.999 || wv.ClipToBounds || wv.RenderTransform is not null)
        {
            return false;
        }

        if (wv is Layoutable layoutable && !IsZeroThickness(layoutable.Margin))
        {
            return false;
        }

        if (wv is Decorator d && !IsZeroThickness(d.Padding))
        {
            return false;
        }

        if (wv is ContentPresenter cp && (!IsZeroThickness(cp.Padding) || !IsZeroThickness(cp.BorderThickness)))
        {
            return false;
        }

        if (wv is Border b && (!IsZeroThickness(b.Padding) || !IsZeroThickness(b.BorderThickness) || b.Background is not null))
        {
            return false;
        }

        if (Math.Abs(wv.Bounds.Width - cv.Bounds.Width) > 0.5 || Math.Abs(wv.Bounds.Height - cv.Bounds.Height) > 0.5)
        {
            return false;
        }

        return sourceLocator.Locate(wv) is null;
    }

    private static bool IsZeroThickness(Thickness t) =>
        Math.Abs(t.Left) < 0.01 && Math.Abs(t.Top) < 0.01 && Math.Abs(t.Right) < 0.01 && Math.Abs(t.Bottom) < 0.01;

    private static List<string> CollectNodeFlags(object node)
    {
        var flags = new List<string>(3);
        if (node is Visual v)
        {
            if (!v.IsVisible)
            {
                flags.Add("[HIDDEN]");
            }
            else if (v.Opacity <= 0.01)
            {
                flags.Add("[OPACITY=0]");
            }

            if (v.Bounds.Width <= 0 || v.Bounds.Height <= 0)
            {
                flags.Add("[0×0]");
            }
            else if (v is Layoutable l && (l.DesiredSize.Width > v.Bounds.Width + 1.0 || l.DesiredSize.Height > v.Bounds.Height + 1.0))
            {
                flags.Add("[CLIPPED]");
            }

            if (v.ClipToBounds)
            {
                flags.Add("[ClipToBounds]");
            }
        }

        if (node is AvaloniaObject ao && HasAnyBindingError(ao))
        {
            flags.Add("[BINDING-ERR]");
        }

        return flags;
    }

    private static bool HasAnyBindingError(AvaloniaObject ao)
    {
        foreach (var prop in AvaloniaPropertyRegistry.Instance.GetRegistered(ao))
        {
            try
            {
                if (AvaloniaInternals.GetPropertyValueSourceSummary(ao, prop).HasBindingError)
                {
                    return true;
                }
            }
            catch
            {
                // Best-effort probe.
            }
        }

        return false;
    }

    private static string? GetCompactPreview(object node, SensitiveDataRedactor redactor, int maxLen)
    {
        var isSensitiveText = SensitiveDataRedactor.IsSensitiveControl(node);
        var raw = node switch
        {
            TextBlock tb => tb.Text,
            TextBox textBox => isSensitiveText
                ? redactor.RedactValue("password", textBox.Text, isUserText: true)
                : textBox.Text,
            TextPresenter presenter => isSensitiveText
                ? redactor.RedactValue("password", presenter.Text, isUserText: true)
                : presenter.Text,
            ContentControl { Content: string s } => s,
            _ => null,
        };

        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var redacted = isSensitiveText && node is TextBox or TextPresenter ? raw : redactor.RedactUserText(raw);
        return MarkdownFence.TruncateWithMarker(redacted.ReplaceLineEndings(" ↵ "), maxLen);
    }

    private static int FindHomogeneousRunEnd(List<object> children, int startIndex, object rootTarget)
    {
        var first = children[startIndex];
        if (ReferenceEquals(first, rootTarget) || !IsFoldableSibling(first))
        {
            return startIndex + 1;
        }

        var signature = GetSiblingSignature(first);
        var end = startIndex + 1;
        while (end < children.Count)
        {
            var candidate = children[end];
            if (ReferenceEquals(candidate, rootTarget) ||
                !IsFoldableSibling(candidate) ||
                !string.Equals(GetSiblingSignature(candidate), signature, StringComparison.Ordinal))
            {
                break;
            }

            end++;
        }

        return end;
    }

    private static bool IsFoldableSibling(object node)
    {
        if (node is StyledElement se && !string.IsNullOrEmpty(se.Name))
        {
            return false;
        }

        if (CollectNodeFlags(node).Count > 0)
        {
            return false;
        }

        return true;
    }

    private static string GetSiblingSignature(object node)
    {
        if (node is not StyledElement se)
        {
            return node.GetType().Name;
        }

        var sb = new StringBuilder(se.GetType().Name);
        foreach (var cls in se.Classes)
        {
            if (!cls.StartsWith(':'))
            {
                sb.Append('.');
                sb.Append(cls);
            }
        }

        return sb.ToString();
    }

    private static object? GetSingleVisibleChildOrNull(object node)
    {
        var children = GetChildren(node);
        return children.Count == 1 ? children[0] : null;
    }

    private static List<object> GetChildren(object node)
    {
        var result = new List<object>();
        if (node is Visual v)
        {
            foreach (var child in AvaloniaInternals.GetVisualChildren(v))
            {
                if (child is not BoxModelAdorner && !AvaloniaInternals.DoesBelongToDevTools(child))
                {
                    result.Add(child);
                }
            }
        }
        else if (node is ILogical l)
        {
            foreach (var child in l.LogicalChildren)
            {
                if (!AvaloniaInternals.DoesBelongToDevTools(child))
                {
                    result.Add(child);
                }
            }
        }

        return result;
    }

    private static string FormatSnippet(SourceSnippet snippet, int contextLines, SensitiveDataRedactor redactor, int maxChars)
    {
        var sb = new StringBuilder();
        if (contextLines == 0 && !string.IsNullOrWhiteSpace(snippet.TargetStartTagText))
        {
            sb.Append(redactor.RedactFreeText(snippet.TargetStartTagText));
        }
        else
        {
            foreach (var line in snippet.Lines)
            {
                if (sb.Length > 0)
                {
                    sb.Append('\n');
                }

                var marker = line.IsTargetLine ? ">" : " ";
                sb.Append($"{marker} {line.LineNumber.ToString(CultureInfo.InvariantCulture),4}: {redactor.RedactFreeText(line.Text)}");
            }
        }

        return MarkdownFence.TruncateWithMarker(sb.ToString(), maxChars);
    }
}
