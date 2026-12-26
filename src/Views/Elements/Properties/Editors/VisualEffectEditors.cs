using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors.Flyouts;

namespace OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

internal sealed class BoxShadowsEditorProvider : IPropertyEditorProvider
{
    public int Priority => 84;

    public bool CanEdit(PropertyEntry entry)
    {
        if (entry.Kind == PropertyEntryKind.InterfaceInfo)
        {
            return false;
        }

        var effective = Nullable.GetUnderlyingType(entry.DeclaredType) ?? entry.DeclaredType;
        return effective == typeof(BoxShadows);
    }

    public Control CreateInlineEditor(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var badge = new Border
        {
            Width = 14,
            Height = 14,
            CornerRadius = new CornerRadius(3),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(90, 128, 128, 128)),
            Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            BoxShadow = entry.Value is BoxShadows bs ? bs : default,
        };

        var editor = SpecializedEditorHelpers.CreateInlineSwatchRow(
            badge,
            BoxShadowsEditorViewModel.FormatSummary(entry.Value),
            entry.IsUnset,
            entry.IsReadOnly,
            "Edit BoxShadows",
            () => CreateFlyoutEditor(context),
            out var summaryText,
            out _,
            out var lifecycleHost,
            entry,
            defaultDockedWidth: 330,
            minDetachedSize: new Size(300, 88));

        InlineEditorLifecycle.AttachEntrySync(lifecycleHost, entry, () =>
        {
            badge.BoxShadow = entry.Value is BoxShadows nextShadows ? nextShadows : default;
            var summary = BoxShadowsEditorViewModel.FormatSummary(entry.Value);
            summaryText.Text = summary;
            summaryText.Opacity = entry.IsUnset ? 0.65 : 1.0;
            ToolTipAssist.SetTrimmedTip(summaryText, summary);
        });

        return editor;
    }

    public Control CreateFlyoutEditor(PropertyEditorContext context)
    {
        return new BoxShadowsEditorView
        {
            ViewModel = new BoxShadowsEditorViewModel(context),
        };
    }
}

internal sealed class EffectEditorProvider : IPropertyEditorProvider
{
    public int Priority => 82;

    public bool CanEdit(PropertyEntry entry)
    {
        if (entry.Kind == PropertyEntryKind.InterfaceInfo)
        {
            return false;
        }

        return typeof(IEffect).IsAssignableFrom(entry.DeclaredType);
    }

    public Control CreateInlineEditor(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var editor = SpecializedEditorHelpers.CreateInlineSwatchRow(
            null,
            EffectEditorViewModel.FormatSummary(entry.Value),
            entry.IsUnset,
            entry.IsReadOnly,
            "Edit effect",
            () => CreateFlyoutEditor(context),
            out var summaryText,
            out _,
            out var lifecycleHost,
            entry,
            defaultDockedWidth: 296,
            minDetachedSize: new Size(276, 88));

        InlineEditorLifecycle.AttachEntrySync(lifecycleHost, entry, () =>
        {
            var summary = EffectEditorViewModel.FormatSummary(entry.Value);
            summaryText.Text = summary;
            summaryText.Opacity = entry.IsUnset ? 0.65 : 1.0;
            ToolTipAssist.SetTrimmedTip(summaryText, summary);
        });

        return editor;
    }

    public Control CreateFlyoutEditor(PropertyEditorContext context)
    {
        return new EffectEditorView
        {
            ViewModel = new EffectEditorViewModel(context),
        };
    }
}

internal sealed class GeometryPreviewControl : Control
{
    private static readonly IBrush PreviewFillBrush = new SolidColorBrush(Color.FromArgb(60, 91, 164, 252));
    private static readonly IBrush PreviewStrokeBrush = new SolidColorBrush(Color.FromRgb(91, 164, 252));

    public static readonly StyledProperty<Geometry?> GeometryProperty =
        AvaloniaProperty.Register<GeometryPreviewControl, Geometry?>(nameof(Geometry));

    private Pen? _cachedPen;
    private double _cachedPenThickness;

    static GeometryPreviewControl()
    {
        AffectsRender<GeometryPreviewControl>(GeometryProperty);
    }

    public Geometry? Geometry
    {
        get => GetValue(GeometryProperty);
        set => SetValue(GeometryProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Geometry is not { } geometry || Bounds.Width <= 2 || Bounds.Height <= 2)
        {
            return;
        }

        var bounds = geometry.Bounds;
        if (bounds is { Width: <= 0, Height: <= 0 })
        {
            return;
        }

        var pad = Math.Min(4.0, Math.Min(Bounds.Width, Bounds.Height) * 0.12);
        var availW = Math.Max(1, Bounds.Width - pad * 2);
        var availH = Math.Max(1, Bounds.Height - pad * 2);
        var scale = Math.Min(availW / Math.Max(1, bounds.Width), availH / Math.Max(1, bounds.Height));
        var offsetX = (Bounds.Width - bounds.Width * scale) * 0.5 - bounds.X * scale;
        var offsetY = (Bounds.Height - bounds.Height * scale) * 0.5 - bounds.Y * scale;

        var thickness = 1.5 / Math.Max(0.1, scale);
        if (_cachedPen is null || Math.Abs(_cachedPenThickness - thickness) > 0.0005)
        {
            _cachedPen = new Pen(PreviewStrokeBrush, thickness);
            _cachedPenThickness = thickness;
        }

        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, offsetY)))
        {
            context.DrawGeometry(PreviewFillBrush, _cachedPen, geometry);
        }
    }
}

internal sealed class GeometryEditorProvider : IPropertyEditorProvider
{
    public int Priority => 78;

    public bool CanEdit(PropertyEntry entry)
    {
        if (entry.Kind == PropertyEntryKind.InterfaceInfo)
        {
            return false;
        }

        var effective = Nullable.GetUnderlyingType(entry.DeclaredType) ?? entry.DeclaredType;
        return typeof(Geometry).IsAssignableFrom(effective) && effective.IsAssignableFrom(typeof(StreamGeometry));
    }

    public Control CreateInlineEditor(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var preview = new GeometryPreviewControl
        {
            Width = 20,
            Height = 16,
            Geometry = entry.Value as Geometry,
        };

        var editor = SpecializedEditorHelpers.CreateInlineSwatchRow(
            preview,
            GeometryEditorViewModel.FormatSummary(entry.Value),
            entry.IsUnset,
            entry.IsReadOnly,
            "Edit geometry path",
            () => CreateFlyoutEditor(context),
            out var summaryText,
            out _,
            out var previewButton,
            out var lifecycleHost,
            entry,
            defaultDockedWidth: 306,
            minDetachedSize: new Size(284, 88));

        void SyncPreviewVisibility(Geometry? geometry)
        {
            if (previewButton is not null)
            {
                previewButton.IsVisible = geometry is not null;
            }

            summaryText.Margin = geometry is not null ? default : new Thickness(6, 0, 0, 0);
        }

        SyncPreviewVisibility(preview.Geometry);

        InlineEditorLifecycle.AttachEntrySync(lifecycleHost, entry, () =>
        {
            var geometry = entry.Value as Geometry;
            preview.Geometry = geometry;
            SyncPreviewVisibility(geometry);
            var summary = GeometryEditorViewModel.FormatSummary(entry.Value);
            summaryText.Text = summary;
            summaryText.Opacity = entry.IsUnset ? 0.65 : 1.0;
            ToolTipAssist.SetTrimmedTip(summaryText, summary);
        });

        return editor;
    }

    public Control CreateFlyoutEditor(PropertyEditorContext context)
    {
        return new GeometryEditorView
        {
            ViewModel = new GeometryEditorViewModel(context),
        };
    }
}
