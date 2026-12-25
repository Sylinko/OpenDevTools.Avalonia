using Avalonia.Animation.Easings;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors.Flyouts;

namespace OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

internal sealed class EasingCurvePlot : Control
{
    public static readonly StyledProperty<IEasing?> EasingProperty =
        AvaloniaProperty.Register<EasingCurvePlot, IEasing?>(nameof(Easing));

    public static readonly StyledProperty<bool> ShowGuidesProperty =
        AvaloniaProperty.Register<EasingCurvePlot, bool>(nameof(ShowGuides), true);

    public static readonly StyledProperty<int> RevisionProperty =
        AvaloniaProperty.Register<EasingCurvePlot, int>(nameof(Revision));

    static EasingCurvePlot()
    {
        AffectsRender<EasingCurvePlot>(EasingProperty, ShowGuidesProperty, RevisionProperty);
    }

    public IEasing? Easing
    {
        get => GetValue(EasingProperty);
        set => SetValue(EasingProperty, value);
    }

    public bool ShowGuides
    {
        get => GetValue(ShowGuidesProperty);
        set => SetValue(ShowGuidesProperty, value);
    }

    public int Revision
    {
        get => GetValue(RevisionProperty);
        set => SetValue(RevisionProperty, value);
    }

    private static readonly IPen MutedDashedPen = new Pen(new SolidColorBrush(Color.FromArgb(100, 148, 163, 184)), 1, new DashStyle([3, 3], 0));
    private static readonly IPen GuideDashedPen = new Pen(new SolidColorBrush(Color.FromArgb(75, 148, 163, 184)), 1, new DashStyle([3, 3], 0));
    private static readonly IPen DiagonalPen = new Pen(new SolidColorBrush(Color.FromArgb(45, 148, 163, 184)));
    private static readonly IBrush CurveStrokeBrush = new SolidColorBrush(Color.FromRgb(91, 164, 252));
    private static readonly IPen CurveGuidePen = new Pen(CurveStrokeBrush, 2.0, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly IPen CurveCompactPen = new Pen(CurveStrokeBrush, 1.4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 2 || h <= 2)
        {
            return;
        }

        var padX = ShowGuides ? 8.0 : 2.0;
        var padY = ShowGuides ? 14.0 : 2.0;
        var plotW = Math.Max(1, w - padX * 2);
        var plotH = Math.Max(1, h - padY * 2);

        if (Easing is not { } easing)
        {
            context.DrawLine(MutedDashedPen, new Point(padX, h - padY), new Point(w - padX, padY));
            return;
        }

        const int Samples = 64;
        var points = new double[Samples + 1];
        var minY = 0.0;
        var maxY = 1.0;

        for (var i = 0; i <= Samples; i++)
        {
            var t = i / (double)Samples;
            double y;
            try
            {
                y = easing.Ease(t);
            }
            catch
            {
                y = t;
            }

            if (!double.IsFinite(y))
            {
                y = t;
            }

            y = Math.Clamp(y, -2.5, 3.5);
            points[i] = y;
            if (y < minY)
            {
                minY = y;
            }

            if (y > maxY)
            {
                maxY = y;
            }
        }

        var rangeY = Math.Max(0.001, maxY - minY);
        Point ToScreen(double t, double y)
        {
            var sx = padX + t * plotW;
            var sy = padY + (1.0 - (y - minY) / rangeY) * plotH;
            return new Point(sx, sy);
        }

        if (ShowGuides)
        {
            context.DrawLine(GuideDashedPen, ToScreen(0, 0), ToScreen(1, 0));
            context.DrawLine(GuideDashedPen, ToScreen(0, 1), ToScreen(1, 1));
            context.DrawLine(DiagonalPen, ToScreen(0, 0), ToScreen(1, 1));
        }

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(ToScreen(0, points[0]), isFilled: false);
            for (var i = 1; i <= Samples; i++)
            {
                ctx.LineTo(ToScreen(i / (double)Samples, points[i]));
            }

            ctx.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, ShowGuides ? CurveGuidePen : CurveCompactPen, geometry);

        if (ShowGuides)
        {
            context.DrawEllipse(CurveStrokeBrush, null, ToScreen(0, points[0]), 2.5, 2.5);
            context.DrawEllipse(CurveStrokeBrush, null, ToScreen(1, points[Samples]), 2.5, 2.5);
        }
    }
}

internal sealed class EasingEditorProvider : IPropertyEditorProvider
{
    public int Priority => 86;

    public bool CanEdit(PropertyEntry entry)
    {
        if (entry.Kind == PropertyEntryKind.InterfaceInfo)
        {
            return false;
        }

        return typeof(IEasing).IsAssignableFrom(entry.DeclaredType);
    }

    public Control CreateInlineEditor(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var thumb = new EasingCurvePlot
        {
            Width = 36,
            Height = 16,
            ShowGuides = false,
            Easing = entry.Value as IEasing,
        };

        var editor = SpecializedEditorHelpers.CreateInlineSwatchRow(
            thumb,
            entry.Value?.GetType().Name ?? "(null)",
            entry.IsUnset,
            entry.IsReadOnly,
            "Edit easing curve",
            () => CreateFlyoutEditor(context),
            out var summaryText,
            out _,
            out var lifecycleHost,
            entry,
            defaultDockedWidth: 288,
            minDetachedSize: new Size(276, 260));

        InlineEditorLifecycle.AttachEntrySync(lifecycleHost, entry, () =>
        {
            thumb.Easing = entry.Value as IEasing;
            var summary = entry.Value?.GetType().Name ?? "(null)";
            summaryText.Text = summary;
            summaryText.Opacity = entry.IsUnset ? 0.65 : 1.0;
            ToolTipAssist.SetTrimmedTip(summaryText, summary);
        });

        return editor;
    }

    public Control CreateFlyoutEditor(PropertyEditorContext context)
    {
        return new EasingEditorView
        {
            ViewModel = new EasingEditorViewModel(context),
        };
    }

    public static SplineEasing CreateDefaultSpline() => EasingEditorViewModel.CreateDefaultSpline();

    public static SpringEasing CreateDefaultSpring() => EasingEditorViewModel.CreateDefaultSpring();
}
