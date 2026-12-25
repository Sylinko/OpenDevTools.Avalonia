using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace OpenDevTools.Avalonia.Services.AiExport;

/// <summary>
/// Collects layout metrics and automatic root-cause anomaly hints for a visual element.
/// </summary>
internal static class LayoutDiagnosticCollector
{
    public static AiMarkdownSection BuildLayoutSection(Visual visual)
    {
        var section = new AiMarkdownSection("Layout & Anomalies", AiMarkdownPriority.P1HighSignal);
        var bounds = visual.Bounds;
        var desired = visual is Layoutable l ? l.DesiredSize : default;

        section.Items.Add(new AiMarkdownItem(
            $"- **Bounds**: `{bounds.X:0.##}, {bounds.Y:0.##}, {bounds.Width:0.##} × {bounds.Height:0.##}` | **DesiredSize**: `{desired.Width:0.##} × {desired.Height:0.##}`",
            AiMarkdownPriority.P0Required,
            CanTruncate: false));

        var boxParts = new List<string>(3);
        if (visual is Layoutable lm)
        {
            boxParts.Add($"Margin=`{FormatThickness(lm.Margin)}`");
        }

        if (TryGetThickness(visual, out var borderThickness, Border.BorderThicknessProperty, ContentPresenter.BorderThicknessProperty, TemplatedControl.BorderThicknessProperty))
        {
            boxParts.Add($"Border=`{FormatThickness(borderThickness)}`");
        }

        if (TryGetThickness(visual, out var padding, Decorator.PaddingProperty, ContentPresenter.PaddingProperty, TemplatedControl.PaddingProperty, TextBlock.PaddingProperty))
        {
            boxParts.Add($"Padding=`{FormatThickness(padding)}`");
        }

        if (boxParts.Count > 0)
        {
            section.Items.Add(new AiMarkdownItem($"- **Spacing**: {string.Join(" | ", boxParts)}"));
        }

        var stateParts = new List<string>(5)
        {
            $"IsVisible=`{visual.IsVisible}`",
            $"IsEffectivelyVisible=`{visual.IsEffectivelyVisible}`",
            $"Opacity=`{visual.Opacity:0.###}`",
            $"ClipToBounds=`{visual.ClipToBounds}`",
            $"ZIndex=`{visual.ZIndex.ToString(CultureInfo.InvariantCulture)}`",
        };
        section.Items.Add(new AiMarkdownItem($"- **Visual State**: {string.Join(" | ", stateParts)}"));

        if (visual is Layoutable lo)
        {
            var widthConstraint = FormatConstraint(lo.MinWidth, lo.Width, lo.MaxWidth);
            var heightConstraint = FormatConstraint(lo.MinHeight, lo.Height, lo.MaxHeight);
            if (widthConstraint is not null || heightConstraint is not null)
            {
                section.Items.Add(new AiMarkdownItem(
                    $"- **Constraints**: Width=`{widthConstraint ?? "Auto"}` | Height=`{heightConstraint ?? "Auto"}` | Align=`{lo.HorizontalAlignment}/{lo.VerticalAlignment}`"));
            }
        }

        if (visual.RenderTransform is { } transform)
        {
            section.Items.Add(new AiMarkdownItem($"- **RenderTransform**: {MarkdownFence.InlineCode(transform.ToString())}", AiMarkdownPriority.P2Context));
        }

        // Automatic root-cause anomaly hints (promoted to P0).
        if (!visual.IsEffectivelyVisible)
        {
            var culprit = FindVisibilityCulprit(visual);
            section.Items.Add(new AiMarkdownItem(
                culprit is not null
                    ? $"- **Anomaly (Hidden)**: `{culprit}`"
                    : "- **Anomaly (Hidden)**: Element is not effectively visible.",
                AiMarkdownPriority.P0Required,
                CanTruncate: false));
        }

        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            var detail = desired.Width > 0 || desired.Height > 0
                ? $"DesiredSize is `{desired.Width:0.##} × {desired.Height:0.##}` but arranged Bounds collapsed to `{bounds.Width:0.##} × {bounds.Height:0.##}`."
                : "Both Bounds and DesiredSize are zero.";
            section.Items.Add(new AiMarkdownItem($"- **Anomaly (Zero Size)**: {detail}", AiMarkdownPriority.P0Required, CanTruncate: false));
        }
        else if (visual is Layoutable clippedLayout &&
                 (clippedLayout.DesiredSize.Width > bounds.Width + 1.0 || clippedLayout.DesiredSize.Height > bounds.Height + 1.0))
        {
            var clipAncestor = FindClippingAncestor(visual, bounds);
            var suffix = clipAncestor is not null ? $" — constrained/clipped by ancestor `{clipAncestor}`" : string.Empty;
            section.Items.Add(new AiMarkdownItem(
                $"- **Anomaly (Clipped)**: `DesiredSize ({clippedLayout.DesiredSize.Width:0.##}×{clippedLayout.DesiredSize.Height:0.##}) > Bounds ({bounds.Width:0.##}×{bounds.Height:0.##})`{suffix}",
                AiMarkdownPriority.P0Required,
                CanTruncate: false));
        }

        return section;
    }

    private static string? FindVisibilityCulprit(Visual visual)
    {
        foreach (var candidate in visual.GetSelfAndVisualAncestors())
        {
            if (!candidate.IsVisible)
            {
                return $"{ElementTreeCollector.FormatElementSelector(candidate)} has IsVisible=False";
            }

            if (candidate.Opacity <= 0.01)
            {
                return $"{ElementTreeCollector.FormatElementSelector(candidate)} has Opacity={candidate.Opacity:0.###}";
            }
        }

        return null;
    }

    private static string? FindClippingAncestor(Visual visual, Rect childBounds)
    {
        foreach (var ancestor in visual.GetVisualAncestors())
        {
            var reasons = new List<string>(2);
            if (ancestor.ClipToBounds)
            {
                reasons.Add("ClipToBounds=True");
            }

            if (ancestor is Layoutable l)
            {
                if (double.IsFinite(l.MaxWidth) && l.MaxWidth <= childBounds.Width + 1.0)
                {
                    reasons.Add($"MaxWidth={l.MaxWidth:0.##}");
                }

                if (double.IsFinite(l.MaxHeight) && l.MaxHeight <= childBounds.Height + 1.0)
                {
                    reasons.Add($"MaxHeight={l.MaxHeight:0.##}");
                }
            }

            if (reasons.Count > 0)
            {
                return $"{ElementTreeCollector.FormatElementSelector(ancestor)} ({string.Join(", ", reasons)})";
            }
        }

        return null;
    }

    private static bool TryGetThickness(
        Visual target,
        out Thickness result,
        params AvaloniaProperty<Thickness>[] candidates)
    {
        foreach (var prop in candidates)
        {
            if (AvaloniaPropertyRegistry.Instance.IsRegistered(target, prop) && target.GetValue(prop) is Thickness thickness)
            {
                result = thickness;
                return true;
            }
        }

        result = default;
        return false;
    }

    private static string FormatThickness(Thickness t)
    {
        if (Math.Abs(t.Left - t.Top) < 0.01 &&
            Math.Abs(t.Left - t.Right) < 0.01 &&
            Math.Abs(t.Left - t.Bottom) < 0.01)
        {
            return $"{t.Left:0.##}";
        }

        return Math.Abs(t.Left - t.Right) < 0.01 && Math.Abs(t.Top - t.Bottom) < 0.01
            ? $"{t.Left:0.##}, {t.Top:0.##}"
            : $"{t.Left:0.##}, {t.Top:0.##}, {t.Right:0.##}, {t.Bottom:0.##}";
    }

    private static string? FormatConstraint(double min, double explicitValue, double max)
    {
        var parts = new List<string>(3);
        if (min > 0)
        {
            parts.Add($"Min={min:0.##}");
        }

        if (double.IsFinite(explicitValue))
        {
            parts.Add($"Set={explicitValue:0.##}");
        }

        if (double.IsFinite(max))
        {
            parts.Add($"Max={max:0.##}");
        }

        return parts.Count > 0 ? string.Join(' ', parts) : null;
    }
}
