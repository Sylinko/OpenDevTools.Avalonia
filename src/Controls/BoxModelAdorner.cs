using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Controls;

internal sealed class BoxModelAdorner : Control, IDevToolsRoot
{
    private static readonly IBrush MarginBrush = new SolidColorBrush(Color.FromArgb(72, 245, 158, 11));
    private static readonly IBrush BorderBrush = new SolidColorBrush(Color.FromArgb(64, 234, 179, 8));
    private static readonly IBrush PaddingBrush = new SolidColorBrush(Color.FromArgb(64, 34, 197, 94));
    private static readonly IBrush ContentBrush = new SolidColorBrush(Color.FromArgb(72, 59, 130, 246));
    private static readonly IPen OutlinePen = new Pen(new SolidColorBrush(Color.FromRgb(59, 130, 246)), 1.5);
    private static readonly IBrush TooltipBackground = new SolidColorBrush(Color.FromArgb(230, 24, 24, 27));
    private static readonly IPen TooltipBorder = new Pen(new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)));
    private static readonly IBrush TooltipForeground = Brushes.White;
    private static readonly Typeface TooltipTypeface = new(FontFamily.Default, FontStyle.Normal, FontWeight.Medium);

    private AdornerLayer? _layer;
    private Visual? _target;
    private SourceLocation? _sourceLocation;
    private int _hitIndex;
    private int _hitCount;
    private bool _isTargetAncestorOfLayer;

    public BoxModelAdorner()
    {
        IsHitTestVisible = false;
    }

    public void Attach(Visual target, SourceLocation? sourceLocation, int hitIndex, int hitCount)
    {
        var layer = AdornerLayer.GetAdornerLayer(target);
        if (layer is null)
        {
            Detach();
            return;
        }

        if (!ReferenceEquals(_layer, layer))
        {
            Detach();
            _layer = layer;
            AdornerLayer.SetIsClipEnabled(this, false);
            _layer.Children.Add(this);
        }

        _target = target;
        _sourceLocation = sourceLocation;
        _hitIndex = hitIndex;
        _hitCount = hitCount;
        _isTargetAncestorOfLayer = IsTargetAncestorOfLayer(layer, target);

        // Setting AdornedElement to an ancestor of the AdornerLayer (e.g. Window or VisualLayerManager)
        // makes the compositor attach AdornedVisual to an ancestor and skip or clip rendering.
        AdornerLayer.SetAdornedElement(this, _isTargetAncestorOfLayer ? null : target);
        InvalidateVisual();
    }

    public void Detach()
    {
        if (_layer is not null)
        {
            AdornerLayer.SetAdornedElement(this, null);
            _layer.Children.Remove(this);
            _layer = null;
        }

        _target = null;
        _sourceLocation = null;
        _hitIndex = 0;
        _hitCount = 0;
        _isTargetAncestorOfLayer = false;
    }

    public override void Render(DrawingContext context)
    {
        if (_target is not { IsVisible: true } target || _layer is null)
        {
            return;
        }

        var bounds = _isTargetAncestorOfLayer
            ? new Rect(0, 0, _layer.Bounds.Width, _layer.Bounds.Height)
            : new Rect(0, 0, target.Bounds.Width, target.Bounds.Height);

        var hasViewportClip = TryGetViewportInTarget(target, out var viewportInTarget);
        var visibleBounds = ComputeVisibleBounds(bounds, hasViewportClip, viewportInTarget);
        if (visibleBounds.Width <= 0 || visibleBounds.Height <= 0)
        {
            return;
        }

        var (margin, borderThickness, padding) = _isTargetAncestorOfLayer
            ? default
            : ResolveBoxModel(target);

        var marginRect = new Rect(
            -margin.Left,
            -margin.Top,
            bounds.Width + margin.Left + margin.Right,
            bounds.Height + margin.Top + margin.Bottom);

        if (margin != default)
        {
            if (hasViewportClip)
            {
                using (context.PushClip(viewportInTarget))
                {
                    DrawFrame(context, MarginBrush, marginRect, bounds);
                }
            }
            else
            {
                DrawFrame(context, MarginBrush, marginRect, bounds);
            }
        }

        var (paddingRect, contentRect) = ComputeInnerBoxRects(bounds, borderThickness, padding);
        using (context.PushClip(visibleBounds))
        {
            if (borderThickness != default)
            {
                DrawFrame(context, BorderBrush, bounds, paddingRect);
            }

            if (padding != default)
            {
                DrawFrame(context, PaddingBrush, paddingRect, contentRect);
            }

            if (contentRect is { Width: > 0, Height: > 0 })
            {
                context.FillRectangle(ContentBrush, contentRect);
            }
        }

        context.DrawRectangle(OutlinePen, visibleBounds);
        DrawTooltip(context, visibleBounds, target);
    }

    internal static (Thickness Margin, Thickness Border, Thickness Padding) ResolveBoxModel(Visual target)
    {
        var margin = (target as Layoutable)?.Margin ?? default;
        return (margin, GetBorderThickness(target), GetPadding(target));
    }

    internal static (Rect PaddingRect, Rect ContentRect) ComputeInnerBoxRects(
        Rect bounds,
        Thickness borderThickness,
        Thickness padding)
    {
        var paddingRect = bounds.Deflate(borderThickness);
        var contentRect = paddingRect.Deflate(padding);
        return (paddingRect, contentRect);
    }

    internal static Rect IntersectWithViewport(Rect bounds, Rect viewportInTarget)
    {
        if (viewportInTarget.Width <= 0 || viewportInTarget.Height <= 0)
        {
            return default;
        }

        var clipped = bounds.Intersect(viewportInTarget);
        return clipped is { Width: > 0, Height: > 0 } ? clipped : default;
    }

    private bool TryGetViewportInTarget(Visual target, out Rect viewportInTarget)
    {
        if (_layer is null || _isTargetAncestorOfLayer)
        {
            viewportInTarget = default;
            return false;
        }

        var transform = target.TransformToVisual(_layer);
        if (transform is not { } matrix || !matrix.HasInverse)
        {
            viewportInTarget = default;
            return false;
        }

        var inverse = matrix.Invert();
        viewportInTarget = new Rect(0, 0, _layer.Bounds.Width, _layer.Bounds.Height).TransformToAABB(inverse);
        return true;
    }

    private static Rect ComputeVisibleBounds(Rect bounds, bool hasViewportClip, Rect viewportInTarget)
    {
        if (!hasViewportClip)
        {
            return bounds;
        }

        return IntersectWithViewport(bounds, viewportInTarget);
    }

    private static bool IsTargetAncestorOfLayer(AdornerLayer layer, Visual target)
    {
        foreach (var ancestor in layer.GetSelfAndVisualAncestors())
        {
            if (ReferenceEquals(ancestor, target))
            {
                return true;
            }
        }

        return false;
    }

    private static Thickness GetBorderThickness(Visual target)
    {
        if (AvaloniaPropertyRegistry.Instance.IsRegistered(target, Border.BorderThicknessProperty))
        {
            return target.GetValue(Border.BorderThicknessProperty);
        }

        if (AvaloniaPropertyRegistry.Instance.IsRegistered(target, ContentPresenter.BorderThicknessProperty))
        {
            return target.GetValue(ContentPresenter.BorderThicknessProperty);
        }

        if (AvaloniaPropertyRegistry.Instance.IsRegistered(target, TemplatedControl.BorderThicknessProperty))
        {
            return target.GetValue(TemplatedControl.BorderThicknessProperty);
        }

        return default;
    }

    private static Thickness GetPadding(Visual target)
    {
        if (AvaloniaPropertyRegistry.Instance.IsRegistered(target, Decorator.PaddingProperty))
        {
            return target.GetValue(Decorator.PaddingProperty);
        }

        if (AvaloniaPropertyRegistry.Instance.IsRegistered(target, ContentPresenter.PaddingProperty))
        {
            return target.GetValue(ContentPresenter.PaddingProperty);
        }

        if (AvaloniaPropertyRegistry.Instance.IsRegistered(target, TemplatedControl.PaddingProperty))
        {
            return target.GetValue(TemplatedControl.PaddingProperty);
        }

        if (AvaloniaPropertyRegistry.Instance.IsRegistered(target, TextBlock.PaddingProperty))
        {
            return target.GetValue(TextBlock.PaddingProperty);
        }

        return default;
    }

    private static void DrawFrame(DrawingContext context, IBrush brush, Rect outer, Rect inner)
    {
        if (outer.Width <= 0 || outer.Height <= 0)
        {
            return;
        }

        var topHeight = Math.Max(0, inner.Top - outer.Top);
        if (topHeight > 0)
        {
            context.FillRectangle(brush, new Rect(outer.Left, outer.Top, outer.Width, topHeight));
        }

        var bottomHeight = Math.Max(0, outer.Bottom - inner.Bottom);
        if (bottomHeight > 0)
        {
            context.FillRectangle(brush, new Rect(outer.Left, inner.Bottom, outer.Width, bottomHeight));
        }

        var middleHeight = Math.Max(0, inner.Height);
        if (middleHeight <= 0)
        {
            return;
        }

        var leftWidth = Math.Max(0, inner.Left - outer.Left);
        if (leftWidth > 0)
        {
            context.FillRectangle(brush, new Rect(outer.Left, inner.Top, leftWidth, middleHeight));
        }

        var rightWidth = Math.Max(0, outer.Right - inner.Right);
        if (rightWidth > 0)
        {
            context.FillRectangle(brush, new Rect(inner.Right, inner.Top, rightWidth, middleHeight));
        }
    }

    private void DrawTooltip(DrawingContext context, Rect bounds, Visual target)
    {
        var name = target.Name;
        var label = string.IsNullOrEmpty(name)
            ? target.GetType().Name
            : $"{target.GetType().Name}#{name}";

        var actualBounds = target.Bounds;
        var sizeText = $"{actualBounds.Width:0.#}×{actualBounds.Height:0.#}";
        var parts = new List<string> { $"{label}  {sizeText}" };

        if (_sourceLocation is not null)
        {
            parts.Add(_sourceLocation.DisplayText);
        }

        if (target is IInputElement { IsHitTestVisible: false })
        {
            parts.Add("[hit-test off]");
        }

        if (_hitCount > 1)
        {
            parts.Add($"[{_hitIndex}/{_hitCount} ⇅]");
        }

        var text = string.Join("  ", parts);
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            TooltipTypeface,
            11.5,
            TooltipForeground);

        const double horizontalPadding = 8;
        const double verticalPadding = 4;
        var pillWidth = formatted.Width + horizontalPadding * 2;
        var pillHeight = formatted.Height + verticalPadding * 2;

        double y;
        double x;
        if (_isTargetAncestorOfLayer && _layer is not null)
        {
            x = 4;
            y = 4;
        }
        else
        {
            var placeBelow = false;
            var originInLayer = new Point(0, 0);
            if (_layer is not null && target.TranslatePoint(new Point(bounds.X, bounds.Y), _layer) is { } layerOrigin)
            {
                originInLayer = layerOrigin;
                placeBelow = layerOrigin.Y < pillHeight + 8;
            }

            y = placeBelow ? bounds.Top + 4 : bounds.Top - pillHeight - 4;
            if (placeBelow && originInLayer.Y + bounds.Height + pillHeight + 8 <= (_layer?.Bounds.Height ?? double.PositiveInfinity))
            {
                y = bounds.Bottom + 4;
            }

            x = bounds.X;
            if (_layer is not null)
            {
                var maxX = Math.Max(4, _layer.Bounds.Width - pillWidth - 4);
                var desiredLayerX = Math.Clamp(originInLayer.X, 4, maxX);
                x = bounds.X + (desiredLayerX - originInLayer.X);
            }
        }

        var pillRect = new Rect(x, y, pillWidth, pillHeight);
        context.DrawRectangle(TooltipBackground, TooltipBorder, pillRect, 4, 4);
        context.DrawText(formatted, new Point(pillRect.X + horizontalPadding, pillRect.Y + verticalPadding));
    }
}