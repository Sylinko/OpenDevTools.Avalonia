using System.Collections.Concurrent;
using Avalonia.Controls.Documents;

namespace OpenDevTools.Avalonia.Controls;

internal sealed class DevIcon : Control
{
    private const double ViewBoxSize = 24.0;

    public static readonly StyledProperty<DevIconKind> KindProperty =
        AvaloniaProperty.Register<DevIcon, DevIconKind>(nameof(Kind));

    public static readonly StyledProperty<double> SizeProperty =
        AvaloniaProperty.Register<DevIcon, double>(nameof(Size), 14.0);

    public static readonly StyledProperty<double> StrokeWidthProperty =
        AvaloniaProperty.Register<DevIcon, double>(nameof(StrokeWidth), 1.75);

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<DevIcon>();

    private static readonly ConcurrentDictionary<DevIconKind, Geometry> GeometryCache = new();

    private static readonly IReadOnlyDictionary<DevIconKind, string> PathDataMap =
        new Dictionary<DevIconKind, string>
        {
            [DevIconKind.PickElement] = "M3 12h1 M12 3v1 M7.8 7.8l-1.4 -1.4 M16.2 7.8l1.4 -1.4 M7.8 16.2l-1.4 1.4 M12 12l9 3l-4 2l-2 4l-3 -9z",
            [DevIconKind.Elements] = "M7 8l-4 4l4 4 M17 8l4 4l-4 4 M14 4l-4 16",
            [DevIconKind.Changes] = "M14 3v4a1 1 0 0 0 1 1h4 M17 21h-10a2 2 0 0 1 -2 -2v-14a2 2 0 0 1 2 -2h7l5 5v11a2 2 0 0 1 -2 2z M12 10v4 M10 12h4 M10 17h4",
            [DevIconKind.Events] = "M13 3l0 7l6 0l-8 11l0 -7l-6 0l8 -11",
            [DevIconKind.Console] = "M8 9l3 3l-3 3 M13 15l3 0 M3 4h18a2 2 0 0 1 2 2v12a2 2 0 0 1 -2 2h-18a2 2 0 0 1 -2 -2v-12a2 2 0 0 1 2 -2z",
            [DevIconKind.HotKeys] = "M4 6h16a2 2 0 0 1 2 2v8a2 2 0 0 1 -2 2h-16a2 2 0 0 1 -2 -2v-8a2 2 0 0 1 2 -2z M6 10h.01 M10 10h.01 M14 10h.01 M18 10h.01 M6 14h.01 M18 14h.01 M10 14h4",
            [DevIconKind.Settings] = "M6 10m-2 0a2 2 0 1 0 4 0a2 2 0 1 0 -4 0 M6 4v4 M6 12v8 M12 16m-2 0a2 2 0 1 0 4 0a2 2 0 1 0 -4 0 M12 4v10 M12 18v2 M18 7m-2 0a2 2 0 1 0 4 0a2 2 0 1 0 -4 0 M18 4v1 M18 9v11",
            [DevIconKind.LogicalTree] = "M9 6h11 M12 12h8 M15 18h5 M5 6h.01 M8 12h.01 M11 18h.01",
            [DevIconKind.VisualTree] = "M10 3h4v4h-4z M3 17h4v4h-4z M17 17h4v4h-4z M6.5 17l3.5 -7l4 0l3.5 7",
            [DevIconKind.HybridTree] = "M7 18m-2 0a2 2 0 1 0 4 0a2 2 0 1 0 -4 0 M7 6m-2 0a2 2 0 1 0 4 0a2 2 0 1 0 -4 0 M17 12m-2 0a2 2 0 1 0 4 0a2 2 0 1 0 -4 0 M7 8v8 M7 8a4 4 0 0 0 4 4h4",
            [DevIconKind.Search] = "M10 10m-7 0a7 7 0 1 0 14 0a7 7 0 1 0 -14 0 M21 21l-6 -6",
            [DevIconKind.ChevronLeft] = "M15 6l-6 6l6 6",
            [DevIconKind.ChevronRight] = "M9 6l6 6l-6 6",
            [DevIconKind.Close] = "M18 6l-12 12 M6 6l12 12",
            [DevIconKind.Plus] = "M12 5v14 M5 12h14",
            [DevIconKind.Snowflake] = "M10 4l2 1l2 -1 M12 2v6.5l3 1.72 M17.928 6.268l.134 2.232l1.866 1.232 M20.66 7l-5.629 3.25l.01 3.458 M19.928 14.268l-1.866 1.232l-.134 2.232 M20.66 17l-5.629 -3.25l-2.99 1.738 M14 20l-2 -1l-2 1 M12 22v-6.5l-3 -1.72 M6.072 17.732l-.134 -2.232l-1.866 -1.232 M3.34 17l5.629 -3.25l-.01 -3.458 M4.072 9.732l1.866 -1.232l.134 -2.232 M3.34 7l5.629 3.25l2.99 -1.738",
            [DevIconKind.Clock] = "M12 12m-9 0a9 9 0 1 0 18 0a9 9 0 1 0 -18 0 M12 7v5l3 3",
            [DevIconKind.Play] = "M7 4v16l13 -8z",
            [DevIconKind.Pause] = "M7 5v14 M17 5v14",
            [DevIconKind.StepForward] = "M4 5v14l12 -7z M20 5v14",
            [DevIconKind.Reset] = "M20 11a8.1 8.1 0 0 0 -15.5 -2m-.5 -4v4h4 M4 13a8.1 8.1 0 0 0 15.5 2m.5 4v-4h-4",
            [DevIconKind.Sun] = "M12 12m-4 0a4 4 0 1 0 8 0a4 4 0 1 0 -8 0 M3 12h1m8 -9v1m8 8h1m-9 8v1m-6.4 -15.4l.7 .7m12.1 -.7l-.7 .7m0 11.4l.7 .7m-12.1 -.7l-.7 .7",
            [DevIconKind.Moon] = "M12 3c.132 0 .263 0 .393 0a7.5 7.5 0 0 0 7.92 12.446a9 9 0 1 1 -8.313 -12.454z",
            [DevIconKind.CaseSensitive] = "M3 16v-5.5a2.5 2.5 0 0 1 5 0v5.5 M3 13h5 M18 10v6 M15.5 13.5a2.5 2.5 0 1 0 0 -0.01",
            [DevIconKind.WholeWord] = "M3 17v2h18v-2 M5 8l2 6l2 -6l2 6l2 -6 M16 14h3",
            [DevIconKind.Regex] = "M12 4v10 M7.67 6.5l8.66 5 M7.67 11.5l8.66 -5 M6 18m-1.5 0a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0 -3 0",
            [DevIconKind.Camera] = "M5 7h1a2 2 0 0 0 2 -2a1 1 0 0 1 1 -1h6a1 1 0 0 1 1 1a2 2 0 0 0 2 2h1a2 2 0 0 1 2 2v9a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-9a2 2 0 0 1 2 -2 M12 13m-3 0a3 3 0 1 0 6 0a3 3 0 1 0 -6 0",
            [DevIconKind.Copy] = "M9.667 7h8.666a2.667 2.667 0 0 1 2.667 2.667v8.666a2.667 2.667 0 0 1 -2.667 2.667h-8.666a2.667 2.667 0 0 1 -2.667 -2.667v-8.666a2.667 2.667 0 0 1 2.667 -2.667z M4.012 16.737a2.005 2.005 0 0 1 -1.012 -1.737v-10c0 -1.1 .9 -2 2 -2h10c.75 0 1.158 .385 1.5 1",
            [DevIconKind.ArrowLeft] = "M5 12l14 0 M5 12l6 6 M5 12l6 -6",
            [DevIconKind.ArrowRight] = "M5 12l14 0 M13 18l6 -6 M13 6l6 6",
            [DevIconKind.ArrowUp] = "M12 5l0 14 M18 11l-6 -6 M6 11l6 -6",
            [DevIconKind.ChevronUp] = "M6 15l6 -6l6 6",
            [DevIconKind.ChevronDown] = "M6 9l6 6l6 -6",
            [DevIconKind.Pin] = "M15 4.5l-4 4l-4 1.5l-1.5 1.5l7 7l1.5 -1.5l1.5 -4l4 -4 M9 15l-4.5 4.5 M14.5 4l5.5 5.5",
            [DevIconKind.PinOff] = "M3 3l18 18 M15 4.5l-3.249 3.249m-2.57 1.433l-2.181 .818l-1.5 1.5l7 7l1.5 -1.5l.82 -2.186m1.43 -2.563l3.25 -3.251 M9 15l-4.5 4.5 M14.5 4l5.5 5.5",
            [DevIconKind.Trash] = "M4 7l16 0 M10 11l0 6 M14 11l0 6 M5 7l1 12a2 2 0 0 0 2 2h8a2 2 0 0 0 2 -2l1 -12 M9 7v-3a1 1 0 0 1 1 -1h4a1 1 0 0 1 1 1v3",
            [DevIconKind.Edit] = "M7 7h-1a2 2 0 0 0 -2 2v9a2 2 0 0 0 2 2h9a2 2 0 0 0 2 -2v-1 M20.385 6.585a2.1 2.1 0 0 0 -2.97 -2.97l-8.415 8.385v3h3l8.385 -8.415z M16 5l3 3",
            [DevIconKind.Refresh] = "M20 11a8.1 8.1 0 0 0 -15.5 -2m-.5 -4v4h4 M4 13a8.1 8.1 0 0 0 15.5 2m.5 4v-4h-4",
            [DevIconKind.Columns] = "M4 6a2 2 0 0 1 2 -2h12a2 2 0 0 1 2 2v12a2 2 0 0 1 -2 2h-12a2 2 0 0 1 -2 -2l0 -12 M12 4l0 16",
            [DevIconKind.DrillIn] = "M4 6a2 2 0 0 1 2 -2h12a2 2 0 0 1 2 2v12a2 2 0 0 1 -2 2h-12a2 2 0 0 1 -2 -2l0 -12 M8 9h8 M8 12h8 M8 15h5",
            [DevIconKind.Eye] = "M10 12a2 2 0 1 0 4 0a2 2 0 0 0 -4 0 M21 12c-2.4 4 -5.4 6 -9 6c-3.6 0 -6.6 -2 -9 -6c2.4 -4 5.4 -6 9 -6c3.6 0 6.6 2 9 6",
            [DevIconKind.EyeOff] = "M10.585 10.587a2 2 0 0 0 2.829 2.828 M16.681 16.673a8.717 8.717 0 0 1 -4.681 1.327c-3.6 0 -6.6 -2 -9 -6c1.272 -2.12 2.712 -3.678 4.32 -4.674m2.86 -1.146a9.055 9.055 0 0 1 1.82 -.18c3.6 0 6.6 2 9 6c-.666 1.11 -1.379 2.067 -2.138 2.87 M3 3l18 18",
            [DevIconKind.Sliders] = "M4 10a2 2 0 1 0 4 0a2 2 0 1 0 -4 0 M6 4v4 M6 12v8 M10 16a2 2 0 1 0 4 0a2 2 0 1 0 -4 0 M12 4v10 M12 18v2 M16 7a2 2 0 1 0 4 0a2 2 0 1 0 -4 0 M18 4v1 M18 9v11",
            [DevIconKind.ChevronsRight] = "M7 7l5 5l-5 5 M13 7l5 5l-5 5",
            [DevIconKind.Dots] = "M5 12m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0 M12 12m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0 M19 12m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0",
            [DevIconKind.AlertTriangle] = "M12 9v4 M10.363 3.591l-8.106 13.534a1.914 1.914 0 0 0 1.636 2.871h16.214a1.914 1.914 0 0 0 1.636 -2.87l-8.106 -13.536a1.914 1.914 0 0 0 -3.274 0z M12 16h.01",
            [DevIconKind.Pointer] = "M7.904 17.563a1.2 1.2 0 0 0 2.228 .308l2.09 -3.093l4.907 4.907a1.067 1.067 0 0 0 1.509 0l1.047 -1.047a1.067 1.067 0 0 0 0 -1.509l-4.907 -4.907l3.113 -2.09a1.2 1.2 0 0 0 -.309 -2.228l-13.582 -3.904l3.904 13.563z",
            [DevIconKind.ExternalLink] = "M12 6h-6a2 2 0 0 0 -2 2v10a2 2 0 0 0 2 2h10a2 2 0 0 0 2 -2v-6 M11 13l9 -9 M15 4h5v5",
            [DevIconKind.Undo] = "M9 14l-4 -4l4 -4 M5 10h11a4 4 0 1 1 0 8h-1",
            [DevIconKind.Check] = "M5 12l5 5l10 -10",
            [DevIconKind.Checks] = "M7 12l5 5l10 -10 M2 12l5 5m5 -5l5 -5",
            [DevIconKind.FileCode] = "M14 3v4a1 1 0 0 0 1 1h4 M17 21h-10a2 2 0 0 1 -2 -2v-14a2 2 0 0 1 2 -2h7l5 5v11a2 2 0 0 1 -2 2z M10 13l-1 2l1 2 M14 13l1 2l-1 2",
            [DevIconKind.Brush] = "M3 21v-4a4 4 0 1 1 4 4h-4 M21 3a16 16 0 0 0 -12.8 10.2 M21 3a16 16 0 0 1 -10.2 12.8 M10.6 9a9 9 0 0 1 4.4 4.4",
            [DevIconKind.ArrowDown] = "M12 5l0 14 M18 13l-6 6 M6 13l6 6",
            [DevIconKind.Target] = "M12 12m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0 M12 12m-5 0a5 5 0 1 0 10 0a5 5 0 1 0 -10 0 M12 12m-9 0a9 9 0 1 0 18 0a9 9 0 1 0 -18 0",
            [DevIconKind.Origin] = "M12 12m-7 0a7 7 0 1 0 14 0a7 7 0 1 0 -14 0 M12 12m-2 0a2 2 0 1 0 4 0a2 2 0 1 0 -4 0",
            [DevIconKind.GripVertical] = "M9 5m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0 M9 12m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0 M9 19m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0 M15 5m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0 M15 12m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0 M15 19m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0",
            [DevIconKind.Filter] = "M4 4h16v2.172a2 2 0 0 1 -.586 1.414l-4.414 4.414v7l-6 2v-8.5l-4.48 -4.928a2 2 0 0 1 -.52 -1.345v-2.227z",
            [DevIconKind.Ban] = "M12 12m-9 0a9 9 0 1 0 18 0a9 9 0 1 0 -18 0 M5.7 5.7l12.6 12.6",
            [DevIconKind.ChevronsUp] = "M7 11l5 -5l5 5 M7 17l5 -5l5 5",
            [DevIconKind.ArrowBarToDown] = "M4 20l16 0 M12 14l0 -10 M12 14l4 -4 M12 14l-4 -4",
            [DevIconKind.Braces] = "M7 4a2 2 0 0 0 -2 2v3a2 3 0 0 1 -2 3a2 3 0 0 1 2 3v3a2 2 0 0 0 2 2 M17 4a2 2 0 0 1 2 2v3a2 3 0 0 0 2 3a2 3 0 0 0 -2 3v3a2 2 0 0 1 -2 2",
            [DevIconKind.Link] = "M9 15l6 -6 M11 6l.463 -.536a5 5 0 0 1 7.071 7.072l-.534 .464 M13 18l-.397 .534a5.068 5.068 0 0 1 -7.127 0a4.972 4.972 0 0 1 0 -7.071l.524 -.463",
            [DevIconKind.Unlink] = "M17 22v-2 M9 15l6 -6 M11 6l.463 -.536a5 5 0 0 1 7.071 7.072l-.534 .464 M13 18l-.397 .534a5.068 5.068 0 0 1 -7.127 0a4.972 4.972 0 0 1 0 -7.071l.524 -.463 M20 17h2 M2 7h2 M7 2v2",
            [DevIconKind.Diamond] = "M12 3l8 9l-8 9l-8 -9z",
            [DevIconKind.CornerLeftUp] = "M18 18h-6a3 3 0 0 1 -3 -3v-10l-4 4m8 0l-4 -4",
            [DevIconKind.Layers] = "M12 4l-8 4l8 4l8 -4l-8 -4 M4 12l8 4l8 -4 M4 16l8 4l8 -4",
            [DevIconKind.Download] = "M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2 -2v-2 M7 11l5 5l5 -5 M12 4l0 12",
        };

    static DevIcon()
    {
        AffectsMeasure<DevIcon>(SizeProperty);
        AffectsRender<DevIcon>(KindProperty, SizeProperty, StrokeWidthProperty, ForegroundProperty);
    }

    public DevIcon()
    {
        IsHitTestVisible = false;
    }

    public DevIconKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public double StrokeWidth
    {
        get => GetValue(StrokeWidthProperty);
        set => SetValue(StrokeWidthProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    internal static Geometry GetGeometry(DevIconKind kind)
    {
        return GeometryCache.GetOrAdd(kind, static k =>
        {
            if (!PathDataMap.TryGetValue(k, out var data))
            {
                throw new KeyNotFoundException($"No Tabler SVG path data registered for {k}.");
            }

            return Geometry.Parse(data);
        });
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var s = Size;
        return new Size(s, s);
    }

    public override void Render(DrawingContext context)
    {
        var side = Math.Min(Bounds.Width, Bounds.Height);
        if (side <= 0)
        {
            return;
        }

        var foreground = Foreground ?? Brushes.CurrentColorFallback;
        var scale = side / ViewBoxSize;
        var offsetX = (Bounds.Width - side) * 0.5;
        var offsetY = (Bounds.Height - side) * 0.5;

        var geometry = GetGeometry(Kind);
        var pen = new Pen(foreground, StrokeWidth, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, offsetY)))
        {
            context.DrawGeometry(null, pen, geometry);
        }
    }

    private static class Brushes
    {
        public static readonly IBrush CurrentColorFallback = global::Avalonia.Media.Brushes.Gray;
    }
}