using Avalonia.Media;

namespace OpenDevTools.Avalonia.Controls;

internal enum ColorChannelSliderKind
{
    Hue,
    Alpha,
}

/// <summary>
/// Compact pill-track color slider supporting Hue (0..360 rainbow) and Alpha (0..1 checkerboard gradient).
/// </summary>
internal sealed class ColorChannelSlider : Control
{
    private const double TrackHeight = 10.0;
    private const double ThumbRadius = 6.0;

    public static readonly StyledProperty<ColorChannelSliderKind> KindProperty =
        AvaloniaProperty.Register<ColorChannelSlider, ColorChannelSliderKind>(nameof(Kind));

    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<ColorChannelSlider, double>(
            nameof(Value),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<Color> BaseColorProperty =
        AvaloniaProperty.Register<ColorChannelSlider, Color>(nameof(BaseColor), Colors.White);

    public ColorChannelSliderKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public Color BaseColor
    {
        get => GetValue(BaseColorProperty);
        set => SetValue(BaseColorProperty, value);
    }

    private static readonly IBrush HueTrackBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(255, 0, 0), 0.0),
            new GradientStop(Color.FromRgb(255, 255, 0), 1.0 / 6.0),
            new GradientStop(Color.FromRgb(0, 255, 0), 2.0 / 6.0),
            new GradientStop(Color.FromRgb(0, 255, 255), 3.0 / 6.0),
            new GradientStop(Color.FromRgb(0, 0, 255), 4.0 / 6.0),
            new GradientStop(Color.FromRgb(255, 0, 255), 5.0 / 6.0),
            new GradientStop(Color.FromRgb(255, 0, 0), 1.0),
        },
    };

    private static readonly IBrush CheckerboardBrush = CreateCheckerboardBrush();

    private bool _isDragging;

    static ColorChannelSlider()
    {
        HeightProperty.OverrideDefaultValue<ColorChannelSlider>(16.0);
        AffectsRender<ColorChannelSlider>(KindProperty, ValueProperty, BaseColorProperty);
        CursorProperty.OverrideDefaultValue<ColorChannelSlider>(new Cursor(StandardCursorType.Hand));
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= ThumbRadius * 2 || h <= 2)
        {
            return;
        }

        var trackY = (h - TrackHeight) * 0.5;
        var trackRect = new Rect(0, trackY, w, TrackHeight);
        var rounded = new RoundedRect(trackRect, TrackHeight * 0.5);

        using (context.PushClip(rounded))
        {
            if (Kind == ColorChannelSliderKind.Hue)
            {
                context.FillRectangle(HueTrackBrush, trackRect);
            }
            else
            {
                context.FillRectangle(CheckerboardBrush, trackRect);
                var alphaBrush = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb(0, BaseColor.R, BaseColor.G, BaseColor.B), 0),
                        new GradientStop(Color.FromArgb(255, BaseColor.R, BaseColor.G, BaseColor.B), 1),
                    },
                };
                context.FillRectangle(alphaBrush, trackRect);
            }
        }

        context.DrawRectangle(null, TrackBorderPen, trackRect.Deflate(0.5), TrackHeight * 0.5, TrackHeight * 0.5);

        var maxValue = Kind == ColorChannelSliderKind.Hue ? 360.0 : 1.0;
        var ratio = Math.Clamp(Value / maxValue, 0.0, 1.0);
        var thumbX = ThumbRadius + ratio * Math.Max(0, w - ThumbRadius * 2);
        var center = new Point(thumbX, h * 0.5);

        var innerColor = Kind == ColorChannelSliderKind.Hue
            ? DevColorPickerViewModel.HsvToRgb(Value, 1.0, 1.0)
            : Color.FromArgb((byte)Math.Round(Math.Clamp(Value, 0, 1) * 255), BaseColor.R, BaseColor.G, BaseColor.B);

        context.DrawEllipse(
            Brushes.White,
            ThumbOuterPen,
            center,
            ThumbRadius,
            ThumbRadius);
        context.DrawEllipse(
            new SolidColorBrush(innerColor),
            null,
            center,
            ThumbRadius - 2.3,
            ThumbRadius - 2.3);
    }

    private static readonly IPen TrackBorderPen = new Pen(new SolidColorBrush(Color.FromArgb(55, 128, 128, 128)));
    private static readonly IPen ThumbOuterPen = new Pen(new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)));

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

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Math.Abs(e.Delta.Y) <= double.Epsilon)
        {
            return;
        }

        var step = Kind == ColorChannelSliderKind.Hue ? 2.0 : 0.02;
        var maxValue = Kind == ColorChannelSliderKind.Hue ? 360.0 : 1.0;
        var delta = e.Delta.Y > 0 ? step : -step;
        SetCurrentValue(ValueProperty, Math.Clamp(Value + delta, 0.0, maxValue));
        e.Handled = true;
    }

    private void UpdateFromPoint(Point point)
    {
        var usable = Math.Max(1.0, Bounds.Width - ThumbRadius * 2);
        var ratio = Math.Clamp((point.X - ThumbRadius) / usable, 0.0, 1.0);
        var maxValue = Kind == ColorChannelSliderKind.Hue ? 360.0 : 1.0;
        SetCurrentValue(ValueProperty, ratio * maxValue);
    }

    private static IBrush CreateCheckerboardBrush()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing
        {
            Brush = new SolidColorBrush(Color.FromRgb(220, 224, 230)),
            Geometry = new RectangleGeometry(new Rect(0, 0, 8, 8)),
        });
        group.Children.Add(new GeometryDrawing
        {
            Brush = new SolidColorBrush(Color.FromRgb(176, 182, 190)),
            Geometry = Geometry.Parse("M 0 0 L 4 0 L 4 4 L 0 4 Z M 4 4 L 8 4 L 8 8 L 4 8 Z"),
        });

        return new DrawingBrush(group)
        {
            DestinationRect = new RelativeRect(0, 0, 8, 8, RelativeUnit.Absolute),
            SourceRect = new RelativeRect(0, 0, 8, 8, RelativeUnit.Absolute),
            TileMode = TileMode.Tile,
        };
    }
}
