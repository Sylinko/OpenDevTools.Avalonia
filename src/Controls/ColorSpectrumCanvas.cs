namespace OpenDevTools.Avalonia.Controls;

/// <summary>
/// GPU vector 2D HSV saturation-value spectrum canvas with crisp dual-ring draggable thumb.
/// </summary>
internal sealed class ColorSpectrumCanvas : Control
{
    public static readonly StyledProperty<double> HueProperty =
        AvaloniaProperty.Register<ColorSpectrumCanvas, double>(nameof(Hue));

    public static readonly StyledProperty<double> SaturationProperty =
        AvaloniaProperty.Register<ColorSpectrumCanvas, double>(
            nameof(Saturation),
            1.0,
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<ColorSpectrumCanvas, double>(
            nameof(Value),
            1.0,
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> CornerRadiusProperty =
        AvaloniaProperty.Register<ColorSpectrumCanvas, double>(nameof(CornerRadius), 5.0);

    public double Hue
    {
        get => GetValue(HueProperty);
        set => SetValue(HueProperty, value);
    }

    public double Saturation
    {
        get => GetValue(SaturationProperty);
        set => SetValue(SaturationProperty, value);
    }

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    // Inset >= ThumbOuterRadius (6.0) + stroke (0.5) so the edge-centered thumb never clips inside Canvas Bounds.
    private const double SpectrumInset = 7.0;
    private const double ThumbOuterRadius = 6.0;
    private const double ThumbInnerRadius = 4.7;

    private bool _isDragging;

    static ColorSpectrumCanvas()
    {
        AffectsRender<ColorSpectrumCanvas>(HueProperty, SaturationProperty, ValueProperty, CornerRadiusProperty);
        CursorProperty.OverrideDefaultValue<ColorSpectrumCanvas>(new Cursor(StandardCursorType.Cross));
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= SpectrumInset * 2 + 1 || h <= SpectrumInset * 2 + 1)
        {
            return;
        }

        var innerW = w - SpectrumInset * 2;
        var innerH = h - SpectrumInset * 2;
        var rect = new Rect(SpectrumInset, SpectrumInset, innerW, innerH);
        var radius = Math.Max(0, CornerRadius);
        var hueColor = DevColorPickerViewModel.HsvToRgb(Hue, 1.0, 1.0);
        var roundedClip = new RoundedRect(rect, radius);

        using (context.PushClip(roundedClip))
        {
            context.FillRectangle(new SolidColorBrush(hueColor), rect);
            context.FillRectangle(WhiteFadeBrush, rect);
            context.FillRectangle(BlackFadeBrush, rect);
        }

        context.DrawRectangle(null, BorderPen, rect.Deflate(0.5), radius, radius);

        var thumbX = SpectrumInset + Math.Clamp(Saturation, 0, 1) * innerW;
        var thumbY = SpectrumInset + (1.0 - Math.Clamp(Value, 0, 1)) * innerH;
        var center = new Point(thumbX, thumbY);
        var selectedColor = DevColorPickerViewModel.HsvToRgb(Hue, Saturation, Value);

        context.DrawEllipse(
            new SolidColorBrush(selectedColor),
            ThumbOuterPen,
            center,
            ThumbOuterRadius,
            ThumbOuterRadius);
        context.DrawEllipse(
            null,
            ThumbInnerPen,
            center,
            ThumbInnerRadius,
            ThumbInnerRadius);
    }

    private static readonly IBrush WhiteFadeBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Colors.White, 0),
            new GradientStop(Color.FromArgb(0, 255, 255, 255), 1),
        },
    };
    private static readonly IBrush BlackFadeBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.FromArgb(0, 0, 0, 0), 0),
            new GradientStop(Colors.Black, 1),
        },
    };
    private static readonly IPen BorderPen = new Pen(new SolidColorBrush(Color.FromArgb(70, 128, 128, 128)));
    private static readonly IPen ThumbOuterPen = new Pen(new SolidColorBrush(Color.FromArgb(180, 0, 0, 0)));
    private static readonly IPen ThumbInnerPen = new Pen(Brushes.White, 2.0);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _isDragging = true;
        e.Pointer.Capture(this);
        UpdateFromPoint(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_isDragging)
        {
            return;
        }

        UpdateFromPoint(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _isDragging = false;
    }

    private void UpdateFromPoint(Point point)
    {
        var innerW = Math.Max(1.0, Bounds.Width - SpectrumInset * 2);
        var innerH = Math.Max(1.0, Bounds.Height - SpectrumInset * 2);
        var s = Math.Clamp((point.X - SpectrumInset) / innerW, 0.0, 1.0);
        var v = Math.Clamp(1.0 - (point.Y - SpectrumInset) / innerH, 0.0, 1.0);
        SetCurrentValue(SaturationProperty, s);
        SetCurrentValue(ValueProperty, v);
    }
}
