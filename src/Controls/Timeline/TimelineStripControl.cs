using System.Globalization;
using Avalonia.Media;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Services.Events;

namespace OpenDevTools.Avalonia.Controls.Timeline;

/// <summary>
/// Lightweight DrawingContext-rendered multi-lane timeline strip supporting range brushing,
/// edge resizing, viewport zoom/pan, pixel-bucket aggregation, interactive lane toggles,
/// and context menu hit-testing. Designed for reuse across Events and Trace/Profiler views.
/// </summary>
internal sealed class TimelineStripControl : Control
{
    private const double GutterWidth = 44.0;
    private const double RulerHeight = 16.0;
    private const double DefaultHeight = 98.0;
    private const double ScrollbarHeight = 4.0;
    private const double ScrollbarBottomMargin = 2.0;
    private const double ScrollbarReservedHeight = 7.0;
    private const double ScrollbarHitHeight = 9.0;
    private const double DragThresholdPx = 4.0;
    private const double HitTestTolerancePx = 8.0;
    private const double EdgeResizeTolerancePx = 5.0;
    private const double BucketWidthPx = 2.0;

    private static readonly long MinZoomTicks = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(1));
    private static readonly Typeface LabelTypeface = new(FontFamily.Default, FontStyle.Normal, FontWeight.Medium);
    private static readonly Typeface MonoTypeface = new(DevFonts.Monospace, FontStyle.Normal, FontWeight.Medium);

    public static readonly StyledProperty<IReadOnlyList<TimelineLaneInfo>?> LanesProperty =
        AvaloniaProperty.Register<TimelineStripControl, IReadOnlyList<TimelineLaneInfo>?>(nameof(Lanes));

    public static readonly StyledProperty<IReadOnlyList<TimelineMarker>?> MarkersProperty =
        AvaloniaProperty.Register<TimelineStripControl, IReadOnlyList<TimelineMarker>?>(nameof(Markers));

    public static readonly StyledProperty<long> DomainStartTicksProperty =
        AvaloniaProperty.Register<TimelineStripControl, long>(nameof(DomainStartTicks));

    public static readonly StyledProperty<long> DomainEndTicksProperty =
        AvaloniaProperty.Register<TimelineStripControl, long>(nameof(DomainEndTicks));

    public static readonly StyledProperty<TimelineRange?> SelectedRangeProperty =
        AvaloniaProperty.Register<TimelineStripControl, TimelineRange?>(nameof(SelectedRange), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<TimelineRange?> ViewportRangeProperty =
        AvaloniaProperty.Register<TimelineStripControl, TimelineRange?>(nameof(ViewportRange), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<TimelineWheelMode> WheelModeProperty =
        AvaloniaProperty.Register<TimelineStripControl, TimelineWheelMode>(nameof(WheelMode));

    public static readonly StyledProperty<object?> SelectedMarkerTagProperty =
        AvaloniaProperty.Register<TimelineStripControl, object?>(nameof(SelectedMarkerTag), defaultBindingMode: BindingMode.TwoWay);

    private readonly Dictionary<uint, SolidColorBrush> _brushCache = [];
    private BucketEntry[] _buckets = [];
    private DragMode _dragMode;
    private MouseButton _dragButton;
    private bool _didDragMove;
    private double _dragStartX;
    private long _dragAnchorTicks;
    private TimelineRange _dragStartViewport;
    private double? _hoverX;
    private double? _hoverY;
    private bool _isHoveringScrollbar;
    private object? _hoveredLaneToolTip;

    static TimelineStripControl()
    {
        AffectsRender<TimelineStripControl>(
            LanesProperty,
            MarkersProperty,
            DomainStartTicksProperty,
            DomainEndTicksProperty,
            SelectedRangeProperty,
            ViewportRangeProperty,
            WheelModeProperty,
            SelectedMarkerTagProperty);
    }

    public TimelineStripControl()
    {
        ClipToBounds = true;
        MinHeight = 64.0;
        Cursor = DevCursors.Cross;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public event EventHandler<object?>? MarkerActivated;

    public event EventHandler<TimelineLaneInfo>? LaneToggled;

    public event EventHandler<TimelineContextMenuRequest>? ContextMenuRequested;

    public IReadOnlyList<TimelineLaneInfo>? Lanes
    {
        get => GetValue(LanesProperty);
        set => SetValue(LanesProperty, value);
    }

    public IReadOnlyList<TimelineMarker>? Markers
    {
        get => GetValue(MarkersProperty);
        set => SetValue(MarkersProperty, value);
    }

    public long DomainStartTicks
    {
        get => GetValue(DomainStartTicksProperty);
        set => SetValue(DomainStartTicksProperty, value);
    }

    public long DomainEndTicks
    {
        get => GetValue(DomainEndTicksProperty);
        set => SetValue(DomainEndTicksProperty, value);
    }

    public TimelineRange? SelectedRange
    {
        get => GetValue(SelectedRangeProperty);
        set => SetValue(SelectedRangeProperty, value);
    }

    public TimelineRange? ViewportRange
    {
        get => GetValue(ViewportRangeProperty);
        set => SetValue(ViewportRangeProperty, value);
    }

    public TimelineWheelMode WheelMode
    {
        get => GetValue(WheelModeProperty);
        set => SetValue(WheelModeProperty, value);
    }

    public object? SelectedMarkerTag
    {
        get => GetValue(SelectedMarkerTagProperty);
        set => SetValue(SelectedMarkerTagProperty, value);
    }

    public void ResetZoom()
    {
        ViewportRange = null;
    }

    public void ZoomToRange(TimelineRange range)
    {
        var domainStart = DomainStartTicks;
        var domainEnd = DomainEndTicks;
        var domainSpan = domainEnd - domainStart;
        if (domainSpan <= 0)
        {
            ViewportRange = null;
            return;
        }

        var min = Math.Clamp(range.MinTicks, domainStart, domainEnd);
        var max = Math.Clamp(range.MaxTicks, domainStart, domainEnd);
        var span = max - min;
        if (span < MinZoomTicks)
        {
            var center = (min + max) / 2;
            min = Math.Max(domainStart, center - MinZoomTicks / 2);
            max = Math.Min(domainEnd, min + MinZoomTicks);
            min = Math.Max(domainStart, max - MinZoomTicks);
            span = max - min;
        }

        ViewportRange = span >= domainSpan * 0.995 ? null : new TimelineRange(min, max);
    }

    public void ZoomAround(long anchorTicks, double scaleFactor)
    {
        var domainStart = DomainStartTicks;
        var domainEnd = DomainEndTicks;
        var domainSpan = domainEnd - domainStart;
        if (domainSpan <= 0 || scaleFactor <= 0 || double.IsNaN(scaleFactor) || double.IsInfinity(scaleFactor))
        {
            return;
        }

        var (viewStart, viewEnd) = GetEffectiveViewport(domainStart, domainEnd);
        var viewSpan = Math.Max(1L, viewEnd - viewStart);
        var clampedAnchor = Math.Clamp(anchorTicks, viewStart, viewEnd);
        var anchorRatio = (double)(clampedAnchor - viewStart) / viewSpan;

        var newSpan = (long)Math.Round(viewSpan * scaleFactor);
        if (newSpan >= domainSpan * 0.995)
        {
            ViewportRange = null;
            return;
        }

        var effectiveMin = Math.Min(domainSpan, Math.Max(1L, MinZoomTicks));
        newSpan = Math.Clamp(newSpan, effectiveMin, domainSpan);
        var newStart = clampedAnchor - (long)Math.Round(newSpan * anchorRatio);
        newStart = Math.Clamp(newStart, domainStart, domainEnd - newSpan);
        ViewportRange = new TimelineRange(newStart, newStart + newSpan);
    }

    public void PanByFraction(double fraction)
    {
        if (ViewportRange is not { } viewport)
        {
            return;
        }

        var domainStart = DomainStartTicks;
        var domainEnd = DomainEndTicks;
        var viewSpan = viewport.DurationTicks;
        var domainSpan = domainEnd - domainStart;
        if (domainSpan <= 0 || viewSpan <= 0)
        {
            return;
        }

        if (viewSpan >= domainSpan)
        {
            ViewportRange = null;
            return;
        }

        var deltaTicks = (long)Math.Round(viewSpan * fraction);
        var maxStart = Math.Max(domainStart, domainEnd - viewSpan);
        var newStart = Math.Clamp(viewport.MinTicks + deltaTicks, domainStart, maxStart);
        ViewportRange = new TimelineRange(newStart, newStart + viewSpan);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 300.0;
        var height = double.IsFinite(availableSize.Height) ? availableSize.Height : DefaultHeight;
        return new Size(width, Math.Max(MinHeight, height));
    }

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= GutterWidth + 16 || height <= RulerHeight + 16)
        {
            return;
        }

        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        var bgBrush = ResolveBrush("DevInputBgBrush", isDark ? Color.FromRgb(0x18, 0x19, 0x1C) : Color.FromRgb(0xFA, 0xFB, 0xFC));
        var headerBgBrush = ResolveBrush("DevHeaderBrush", isDark ? Color.FromRgb(0x28, 0x2A, 0x2E) : Color.FromRgb(0xF3, 0xF3, 0xF3));
        var borderColor = ResolveColor("DevBorderBrush", isDark ? Color.FromRgb(0x3C, 0x3F, 0x44) : Color.FromRgb(0xDC, 0xDF, 0xE4));
        var mutedBrush = ResolveBrush("DevMutedTextBrush", isDark ? Color.FromRgb(0xA0, 0xA7, 0xB3) : Color.FromRgb(0x65, 0x6D, 0x76));
        var accentColor = ResolveColor("DevAccentBrush", isDark ? Color.FromRgb(0x5B, 0xA4, 0xFC) : Color.FromRgb(0x1A, 0x73, 0xE8));
        var warnColor = ResolveColor("DevWarnBrush", isDark ? Color.FromRgb(0xF5, 0xB8, 0x41) : Color.FromRgb(0xB4, 0x53, 0x09));
        var dangerColor = ResolveColor("DevDangerBrush", isDark ? Color.FromRgb(0xF8, 0x71, 0x71) : Color.FromRgb(0xCF, 0x22, 0x2E));
        var textColor = ResolveColor("DevTextBrush", isDark ? Color.FromRgb(0xE1, 0xE4, 0xEA) : Color.FromRgb(0x1F, 0x23, 0x28));

        var plotLeft = GutterWidth;
        var plotRight = width;
        var plotWidth = Math.Max(1.0, plotRight - plotLeft);
        var plotTop = RulerHeight;
        var isZoomed = ViewportRange is not null;
        var lanesPlotHeight = Math.Max(1.0, height - plotTop - (isZoomed ? ScrollbarReservedHeight : 0.0));
        var plotBottom = plotTop + lanesPlotHeight;

        var domainStart = DomainStartTicks;
        var domainEnd = DomainEndTicks;
        var domainSpan = Math.Max(1L, domainEnd - domainStart);
        var (viewStart, viewEnd) = GetEffectiveViewport(domainStart, domainEnd);
        var viewSpan = Math.Max(1L, viewEnd - viewStart);

        // Backgrounds.
        context.FillRectangle(bgBrush, new Rect(0, 0, width, height));
        context.FillRectangle(headerBgBrush, new Rect(0, 0, width, RulerHeight));
        context.FillRectangle(headerBgBrush, new Rect(0, RulerHeight, GutterWidth, height - RulerHeight));

        var borderPen = new Pen(GetBrush(borderColor));
        var gridPen = new Pen(GetBrush(WithAlpha(borderColor, isDark ? (byte)0x55 : (byte)0x88)));
        context.DrawLine(borderPen, new Point(0, RulerHeight + 0.5), new Point(width, RulerHeight + 0.5));
        context.DrawLine(borderPen, new Point(GutterWidth + 0.5, 0), new Point(GutterWidth + 0.5, height));

        var lanes = Lanes;
        var laneCount = lanes?.Count ?? 0;
        var laneHeight = laneCount > 0 ? lanesPlotHeight / laneCount : lanesPlotHeight;

        // Draw interactive lane legend and swimlane dividers.
        if (lanes is not null && laneCount > 0)
        {
            for (var i = 0; i < laneCount; i++)
            {
                var lane = lanes[i];
                var yTop = plotTop + i * laneHeight;
                var yCenter = yTop + laneHeight * 0.5;

                if (i > 0)
                {
                    context.DrawLine(gridPen, new Point(plotLeft, Math.Floor(yTop) + 0.5), new Point(width, Math.Floor(yTop) + 0.5));
                }

                if (lane.IsEnabled)
                {
                    context.DrawEllipse(GetBrush(lane.Color), null, new Point(9.0, yCenter), 2.5, 2.5);
                }
                else
                {
                    var dimPen = new Pen(GetBrush(WithAlpha(lane.Color, 0x66)));
                    context.DrawEllipse(null, dimPen, new Point(9.0, yCenter), 2.5, 2.5);
                }

                if (laneHeight >= 7.0)
                {
                    var labelBrush = lane.IsEnabled ? mutedBrush : GetBrush(WithAlpha(mutedBrush.Color, 0x59));
                    var labelText = CreateText(lane.Label, 9.0, labelBrush);
                    context.DrawText(labelText, new Point(15.0, yCenter - labelText.Height * 0.5));
                }
            }
        }

        // Draw time ruler ticks relative to DomainStartTicks across active viewport.
        var markers = Markers;
        if (markers is { Count: > 0 } && domainEnd > domainStart)
        {
            DrawRulerTicks(context, plotLeft, plotWidth, domainStart, viewStart, viewSpan, gridPen, mutedBrush);
        }

        // Clip plot drawing cleanly so zoomed markers never bleed into gutter or ruler.
        var plotClipRect = new Rect(plotLeft, plotTop, plotWidth, lanesPlotHeight);
        using (context.PushClip(plotClipRect))
        {
            // Draw selection brush band behind markers.
            var activeRange = SelectedRange;
            if (activeRange is { } range)
            {
                var x1 = MapTicksToXUnclamped(range.MinTicks, viewStart, viewSpan, plotLeft, plotWidth);
                var x2 = MapTicksToXUnclamped(range.MaxTicks, viewStart, viewSpan, plotLeft, plotWidth);
                if (x2 >= plotLeft && x1 <= plotRight)
                {
                    var drawLeft = Math.Max(plotLeft, x1);
                    var drawRight = Math.Min(plotRight, Math.Max(x1 + 2.0, x2));
                    var bandRect = new Rect(drawLeft, plotTop, Math.Max(1.0, drawRight - drawLeft), lanesPlotHeight);
                    context.FillRectangle(GetBrush(WithAlpha(accentColor, isDark ? (byte)0x2A : (byte)0x22)), bandRect);
                }
            }

            // Draw markers with pixel-bucket aggregation for discrete points.
            double? selectedPlayheadX = null;
            if (markers is { Count: > 0 } && lanes is not null && laneCount > 0)
            {
                var bucketCount = Math.Max(1, (int)Math.Ceiling(plotWidth / BucketWidthPx));
                var totalBuckets = laneCount * bucketCount;
                if (_buckets.Length < totalBuckets)
                {
                    _buckets = new BucketEntry[totalBuckets];
                }
                else
                {
                    Array.Clear(_buckets, 0, totalBuckets);
                }

                var selectedTag = SelectedMarkerTag;
                var hasRange = activeRange is not null;
                var rangeValue = activeRange.GetValueOrDefault();

                foreach (var marker in markers)
                {
                    if (marker.LaneIndex < 0 || marker.LaneIndex >= laneCount)
                    {
                        continue;
                    }

                    if (marker.EndTicks < viewStart || marker.StartTicks > viewEnd)
                    {
                        continue;
                    }

                    var startX = MapTicksToXUnclamped(marker.StartTicks, viewStart, viewSpan, plotLeft, plotWidth);
                    var endX = MapTicksToXUnclamped(marker.EndTicks, viewStart, viewSpan, plotLeft, plotWidth);
                    var spanW = Math.Max(0.0, endX - startX);
                    var inRange = !hasRange || rangeValue.Contains(marker.StartTicks, marker.EndTicks);

                    if (selectedTag is not null && Equals(marker.Tag, selectedTag))
                    {
                        selectedPlayheadX = Math.Clamp(startX, plotLeft, plotRight);
                    }

                    if (spanW >= 3.0)
                    {
                        var laneColor = lanes[marker.LaneIndex].Color;
                        var yTop = plotTop + marker.LaneIndex * laneHeight;
                        var yCenter = yTop + laneHeight * 0.5;
                        var barColor = SelectSeverityColor(marker.SeverityScore, laneColor, warnColor, dangerColor);
                        var alphaScale = inRange ? 1.0 : 0.25;
                        var barHeight = Math.Clamp(laneHeight - 3.0, 3.0, 10.0);
                        var pillRect = new Rect(startX, yCenter - barHeight * 0.5, spanW, barHeight);
                        context.DrawRectangle(GetBrush(WithAlpha(barColor, (byte)(alphaScale * 0x5C))), null, pillRect, 2.0, 2.0);
                        context.FillRectangle(GetBrush(WithAlpha(barColor, (byte)(alphaScale * 0xE6))), new Rect(startX, yCenter - barHeight * 0.5, 1.5, barHeight));
                        context.FillRectangle(GetBrush(WithAlpha(barColor, (byte)(alphaScale * 0xE6))), new Rect(endX - 1.5, yCenter - barHeight * 0.5, 1.5, barHeight));
                    }
                    else
                    {
                        var bucketIdx = Math.Clamp((int)((startX - plotLeft) / BucketWidthPx), 0, bucketCount - 1);
                        var slot = marker.LaneIndex * bucketCount + bucketIdx;
                        ref var bucket = ref _buckets[slot];
                        bucket.Count++;
                        if (marker.SeverityScore > bucket.MaxSeverity)
                        {
                            bucket.MaxSeverity = marker.SeverityScore;
                        }

                        if (marker.IsHighlighted)
                        {
                            bucket.AnyHighlighted = true;
                        }

                        if (inRange)
                        {
                            bucket.AnyInRange = true;
                        }
                    }
                }

                // Render aggregated discrete buckets in O(Width).
                for (var laneIdx = 0; laneIdx < laneCount; laneIdx++)
                {
                    var laneColor = lanes[laneIdx].Color;
                    var yTop = plotTop + laneIdx * laneHeight;
                    var yCenter = yTop + laneHeight * 0.5;
                    var baseHeight = Math.Clamp(laneHeight - 2.0, 4.0, 10.0);
                    var rowOffset = laneIdx * bucketCount;

                    for (var b = 0; b < bucketCount; b++)
                    {
                        var bucket = _buckets[rowOffset + b];
                        if (bucket.Count == 0)
                        {
                            continue;
                        }

                        var isElevated = bucket.MaxSeverity >= 0.3;
                        var barColor = SelectSeverityColor(bucket.MaxSeverity, laneColor, warnColor, dangerColor);
                        var alphaScale = !hasRange || bucket.AnyInRange ? 1.0 : 0.25;
                        var densityBoost = bucket.Count > 1 ? 1.0 : 0.85;
                        var barHeight = isElevated ? Math.Min(lanesPlotHeight, baseHeight + 3.0) : baseHeight;
                        var barWidth = bucket.Count > 1 || isElevated || bucket.AnyHighlighted ? 2.5 : 2.0;
                        var x = Math.Clamp(
                            plotLeft + b * BucketWidthPx + BucketWidthPx * 0.5,
                            plotLeft + barWidth * 0.5,
                            plotRight - barWidth * 0.5);
                        var alpha = (byte)Math.Clamp(alphaScale * densityBoost * 0xFF, 0, 255);

                        context.FillRectangle(
                            GetBrush(WithAlpha(barColor, alpha)),
                            new Rect(x - barWidth * 0.5, yCenter - barHeight * 0.5, barWidth, barHeight));

                        if (bucket.AnyHighlighted && (!hasRange || bucket.AnyInRange))
                        {
                            context.DrawEllipse(GetBrush(WithAlpha(barColor, 0xFF)), null, new Point(x, yTop + 1.5), 1.5, 1.5);
                        }
                    }
                }
            }

            // Draw selection edge handles.
            if (activeRange is { } edgeRange)
            {
                var x1 = MapTicksToXUnclamped(edgeRange.MinTicks, viewStart, viewSpan, plotLeft, plotWidth);
                var x2 = MapTicksToXUnclamped(edgeRange.MaxTicks, viewStart, viewSpan, plotLeft, plotWidth);
                var handlePen = new Pen(GetBrush(WithAlpha(accentColor, 0xCC)));
                if (x1 >= plotLeft && x1 <= plotRight)
                {
                    context.DrawLine(handlePen, new Point(x1, plotTop), new Point(x1, plotBottom));
                }

                if (x2 >= plotLeft && x2 <= plotRight)
                {
                    context.DrawLine(handlePen, new Point(x2, plotTop), new Point(x2, plotBottom));
                }
            }

            // Draw selected marker playhead.
            if (selectedPlayheadX is { } playheadX)
            {
                var playheadPen = new Pen(GetBrush(WithAlpha(textColor, 0xD0)));
                context.DrawLine(playheadPen, new Point(playheadX, plotTop), new Point(playheadX, plotBottom));
            }
        }

        // Draw compact 4px bottom viewport scrollbar when zoomed.
        if (isZoomed && domainEnd > domainStart)
        {
            var barY = height - ScrollbarHeight - ScrollbarBottomMargin;
            var trackRect = new Rect(plotLeft, barY, plotWidth, ScrollbarHeight);
            context.DrawRectangle(GetBrush(WithAlpha(borderColor, 0x55)), null, trackRect, 2.0, 2.0);

            var startRatio = Math.Clamp((double)(viewStart - domainStart) / domainSpan, 0.0, 1.0);
            var endRatio = Math.Clamp((double)(viewEnd - domainStart) / domainSpan, 0.0, 1.0);
            var thumbLeft = plotLeft + startRatio * plotWidth;
            var thumbWidth = Math.Max(14.0, (endRatio - startRatio) * plotWidth);
            if (thumbLeft + thumbWidth > plotRight)
            {
                thumbLeft = Math.Max(plotLeft, plotRight - thumbWidth);
            }

            var thumbAlpha = _dragMode == DragMode.PanScrollbar || _isHoveringScrollbar ? (byte)0xCC : (byte)0x88;
            context.DrawRectangle(
                GetBrush(WithAlpha(accentColor, thumbAlpha)),
                null,
                new Rect(thumbLeft, barY, thumbWidth, ScrollbarHeight),
                2.0,
                2.0);
        }

        // Draw hover crosshair and rich summary HUD (never using middle-dot or bullet).
        if (_hoverX is { } hoverX && hoverX >= plotLeft && hoverX <= plotRight && domainEnd > domainStart)
        {
            var hoverPen = new Pen(GetBrush(WithAlpha(mutedBrush.Color, 0x88)));
            context.DrawLine(hoverPen, new Point(hoverX, plotTop), new Point(hoverX, plotBottom));

            var hoverTicks = MapXToTicks(hoverX, viewStart, viewSpan, plotLeft, plotWidth);
            var hoverMs = StopwatchHelper.TicksToTimeSpan(Math.Max(0, hoverTicks - domainStart)).TotalMilliseconds;
            var hudString = BuildHoverHudText(hoverX, _hoverY ?? (plotTop + lanesPlotHeight * 0.5), plotLeft, plotWidth, lanesPlotHeight, viewStart, viewSpan, FormatRelativeTime(hoverMs));

            var hudText = CreateMonoText(hudString, 10.0, GetBrush(textColor));
            var pillWidth = Math.Min(plotWidth - 8.0, hudText.Width + 12.0);
            var pillHeight = hudText.Height + 4.0;
            var placeLeft = hoverX > plotLeft + plotWidth * 0.55;
            var pillX = placeLeft ? plotLeft + 4.0 : plotRight - pillWidth - 4.0;
            var pillRect = new Rect(pillX, plotBottom - pillHeight - 3.0, pillWidth, pillHeight);
            context.DrawRectangle(
                GetBrush(WithAlpha(headerBgBrush.Color, 0xF0)),
                borderPen,
                pillRect,
                3.0,
                3.0);
            using (context.PushClip(pillRect))
            {
                context.DrawText(hudText, new Point(pillRect.X + 6.0, pillRect.Y + 2.0));
            }
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        var domainStart = DomainStartTicks;
        var domainEnd = DomainEndTicks;
        if (domainEnd <= domainStart)
        {
            return;
        }

        var pos = e.GetPosition(this);
        var plotLeft = GutterWidth;
        var plotRight = Math.Max(plotLeft + 1.0, Bounds.Width);
        var plotWidth = Math.Max(1.0, plotRight - plotLeft);
        var clampedX = Math.Clamp(pos.X, plotLeft, plotRight);
        var (viewStart, viewEnd) = GetEffectiveViewport(domainStart, domainEnd);
        var viewSpan = Math.Max(1L, viewEnd - viewStart);

        var isHorizontal = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y);
        var hasVerticalDelta = Math.Abs(e.Delta.Y) > 1e-6;
        var wantsZoom = WheelMode == TimelineWheelMode.Zoom
            ? !e.KeyModifiers.HasFlag(KeyModifiers.Shift) && !isHorizontal && hasVerticalDelta
            : e.KeyModifiers.HasFlag(KeyModifiers.Control) && !isHorizontal && hasVerticalDelta;

        if (wantsZoom)
        {
            var anchorTicks = MapXToTicks(clampedX, viewStart, viewSpan, plotLeft, plotWidth);
            var scale = e.Delta.Y > 0 ? 0.78 : 1.28;
            ZoomAround(anchorTicks, scale);
        }
        else
        {
            var delta = isHorizontal ? e.Delta.X : e.Delta.Y;
            if (Math.Abs(delta) > 1e-6)
            {
                PanByFraction(-delta * 0.12);
            }
        }

        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        UpdateLaneLegendToolTip(null);

        if (_dragMode != DragMode.None)
        {
            return;
        }

        var point = e.GetCurrentPoint(this);
        var pos = point.Position;
        var plotLeft = GutterWidth;
        var plotRight = Math.Max(plotLeft + 1.0, Bounds.Width);
        var plotWidth = Math.Max(1.0, plotRight - plotLeft);
        var isZoomed = ViewportRange is not null;
        var lanesPlotHeight = Math.Max(1.0, Bounds.Height - RulerHeight - (isZoomed ? ScrollbarReservedHeight : 0.0));
        var (viewStart, viewEnd) = GetEffectiveViewport(DomainStartTicks, DomainEndTicks);
        var viewSpan = Math.Max(1L, viewEnd - viewStart);

        if (point.Properties.IsRightButtonPressed)
        {
            var request = BuildContextMenuRequest(pos.X, pos.Y, plotLeft, plotRight, plotWidth, lanesPlotHeight, viewStart, viewSpan);
            ContextMenuRequested?.Invoke(this, request);
            e.Handled = true;
            return;
        }

        if (point.Properties.IsMiddleButtonPressed)
        {
            if (isZoomed && pos.X >= plotLeft && pos.X <= plotRight && pos.Y > RulerHeight)
            {
                _dragMode = DragMode.PanMiddle;
                _dragButton = MouseButton.Middle;
                _dragStartX = pos.X;
                _dragStartViewport = ViewportRange.GetValueOrDefault();
                Cursor = DevCursors.SizeAll;
                e.Pointer.Capture(this);
                e.Handled = true;
            }

            return;
        }

        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        // Ruler double-click resets zoom.
        if (pos.Y <= RulerHeight)
        {
            if (e.ClickCount >= 2 && pos.X >= plotLeft)
            {
                ResetZoom();
                e.Handled = true;
            }

            return;
        }

        // Lane legend gutter click toggles the category lane.
        if (pos.X < plotLeft)
        {
            if (TryGetLaneAtY(pos.Y, lanesPlotHeight) is { } lane)
            {
                LaneToggled?.Invoke(this, lane);
                e.Handled = true;
            }

            return;
        }

        if (pos.X > plotRight)
        {
            return;
        }

        if (e.ClickCount >= 2)
        {
            if (SelectedRange is not null)
            {
                SelectedRange = null;
            }
            else
            {
                ResetZoom();
            }

            _dragMode = DragMode.None;
            e.Handled = true;
            return;
        }

        // Bottom scrollbar drag pans viewport.
        if (isZoomed && pos.Y >= Bounds.Height - ScrollbarHitHeight)
        {
            _dragMode = DragMode.PanScrollbar;
            _dragButton = MouseButton.Left;
            _dragStartX = pos.X;
            _dragStartViewport = ViewportRange.GetValueOrDefault();
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (DomainEndTicks <= DomainStartTicks)
        {
            return;
        }

        // Selection edge resize check.
        if (SelectedRange is { } sel)
        {
            var xStart = MapTicksToXUnclamped(sel.MinTicks, viewStart, viewSpan, plotLeft, plotWidth);
            var xEnd = MapTicksToXUnclamped(sel.MaxTicks, viewStart, viewSpan, plotLeft, plotWidth);
            if (Math.Abs(pos.X - xStart) <= EdgeResizeTolerancePx)
            {
                _dragMode = DragMode.ResizeStart;
                _dragButton = MouseButton.Left;
                _dragAnchorTicks = sel.MaxTicks;
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }

            if (Math.Abs(pos.X - xEnd) <= EdgeResizeTolerancePx)
            {
                _dragMode = DragMode.ResizeEnd;
                _dragButton = MouseButton.Left;
                _dragAnchorTicks = sel.MinTicks;
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }
        }

        _dragMode = DragMode.BrushCreate;
        _dragButton = MouseButton.Left;
        _didDragMove = false;
        _dragStartX = Math.Clamp(pos.X, plotLeft, plotRight);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        var pos = e.GetPosition(this);
        var plotLeft = GutterWidth;
        var plotRight = Math.Max(plotLeft + 1.0, Bounds.Width);
        var plotWidth = Math.Max(1.0, plotRight - plotLeft);
        var domainStart = DomainStartTicks;
        var domainEnd = DomainEndTicks;
        var domainSpan = Math.Max(1L, domainEnd - domainStart);
        var isZoomed = ViewportRange is not null;
        var lanesPlotHeight = Math.Max(1.0, Bounds.Height - RulerHeight - (isZoomed ? ScrollbarReservedHeight : 0.0));
        var (viewStart, viewEnd) = GetEffectiveViewport(domainStart, domainEnd);
        var viewSpan = Math.Max(1L, viewEnd - viewStart);

        if (_dragMode != DragMode.None)
        {
            var clampedX = Math.Clamp(pos.X, plotLeft, plotRight);
            switch (_dragMode)
            {
                case DragMode.PanScrollbar:
                {
                    var deltaPx = pos.X - _dragStartX;
                    var deltaTicks = (long)Math.Round(deltaPx / plotWidth * domainSpan);
                    var rawDomainSpan = domainEnd - domainStart;
                    var span = _dragStartViewport.DurationTicks;
                    if (rawDomainSpan <= 0 || span >= rawDomainSpan)
                    {
                        ViewportRange = null;
                        break;
                    }

                    var maxStart = Math.Max(domainStart, domainEnd - span);
                    var newStart = Math.Clamp(_dragStartViewport.MinTicks + deltaTicks, domainStart, maxStart);
                    ViewportRange = new TimelineRange(newStart, newStart + span);
                    break;
                }
                case DragMode.PanMiddle:
                {
                    var deltaPx = pos.X - _dragStartX;
                    var rawDomainSpan = domainEnd - domainStart;
                    var span = _dragStartViewport.DurationTicks;
                    if (rawDomainSpan <= 0 || span >= rawDomainSpan)
                    {
                        ViewportRange = null;
                        break;
                    }

                    var deltaTicks = (long)Math.Round(-deltaPx / plotWidth * span);
                    var maxStart = Math.Max(domainStart, domainEnd - span);
                    var newStart = Math.Clamp(_dragStartViewport.MinTicks + deltaTicks, domainStart, maxStart);
                    ViewportRange = new TimelineRange(newStart, newStart + span);
                    break;
                }
                case DragMode.ResizeStart:
                case DragMode.ResizeEnd:
                {
                    var pointerTicks = MapXToTicks(clampedX, viewStart, viewSpan, plotLeft, plotWidth);
                    SelectedRange = new TimelineRange(_dragAnchorTicks, pointerTicks);
                    break;
                }
                case DragMode.BrushCreate:
                {
                    if (!_didDragMove && Math.Abs(clampedX - _dragStartX) >= DragThresholdPx)
                    {
                        _didDragMove = true;
                    }

                    if (_didDragMove)
                    {
                        SelectedRange = BuildRangeFromPixels(_dragStartX, clampedX, plotLeft, plotWidth);
                    }

                    break;
                }
            }

            _hoverX = clampedX;
            _hoverY = pos.Y;
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        _hoverX = pos.X >= plotLeft && pos.X <= plotRight && pos.Y > RulerHeight ? pos.X : null;
        _hoverY = _hoverX is not null ? pos.Y : null;
        _isHoveringScrollbar = isZoomed && pos.X >= plotLeft && pos.X <= plotRight && pos.Y >= Bounds.Height - ScrollbarHitHeight;

        if (pos.X < plotLeft && TryGetLaneAtY(pos.Y, lanesPlotHeight) is { ToolTip: not null } hoveredLane)
        {
            UpdateLaneLegendToolTip(hoveredLane.ToolTip);
        }
        else
        {
            UpdateLaneLegendToolTip(null);
        }

        UpdateHoverCursor(pos, plotLeft, plotRight, plotWidth, isZoomed, viewStart, viewSpan, lanesPlotHeight);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (_dragMode == DragMode.None || e.InitialPressMouseButton != _dragButton)
        {
            return;
        }

        var pos = e.GetPosition(this);
        var plotLeft = GutterWidth;
        var plotRight = Math.Max(plotLeft + 1.0, Bounds.Width);
        var plotWidth = Math.Max(1.0, plotRight - plotLeft);
        var isZoomed = ViewportRange is not null;
        var lanesPlotHeight = Math.Max(1.0, Bounds.Height - RulerHeight - (isZoomed ? ScrollbarReservedHeight : 0.0));
        var mode = _dragMode;
        var didMove = _didDragMove;
        var startX = _dragStartX;

        _dragMode = DragMode.None;
        _dragButton = MouseButton.None;
        _didDragMove = false;
        e.Pointer.Capture(null);

        if (mode == DragMode.BrushCreate)
        {
            if (didMove)
            {
                var endX = Math.Clamp(pos.X, plotLeft, plotRight);
                SelectedRange = Math.Abs(endX - startX) >= DragThresholdPx
                    ? BuildRangeFromPixels(startX, endX, plotLeft, plotWidth)
                    : null;
            }
            else
            {
                var hit = HitTestMarker(pos.X, pos.Y, plotLeft, plotWidth, lanesPlotHeight);
                if (hit is { } marker)
                {
                    SelectedMarkerTag = marker.Tag;
                    MarkerActivated?.Invoke(this, marker.Tag);
                }
            }
        }

        var (viewStart, viewEnd) = GetEffectiveViewport(DomainStartTicks, DomainEndTicks);
        UpdateHoverCursor(pos, plotLeft, plotRight, plotWidth, isZoomed, viewStart, Math.Max(1L, viewEnd - viewStart), lanesPlotHeight);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);

        if (_dragMode != DragMode.None)
        {
            _dragMode = DragMode.None;
            _dragButton = MouseButton.None;
            _didDragMove = false;
            Cursor = DevCursors.Cross;
            InvalidateVisual();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        UpdateLaneLegendToolTip(null);
        if (_hoverX is not null || _isHoveringScrollbar)
        {
            _hoverX = null;
            _hoverY = null;
            _isHoveringScrollbar = false;
            InvalidateVisual();
        }
    }

    internal TimelineRange? BuildRangeFromPixels(double x1, double x2, double plotLeft, double plotWidth)
    {
        if (DomainEndTicks <= DomainStartTicks)
        {
            return null;
        }

        var (viewStart, viewEnd) = GetEffectiveViewport(DomainStartTicks, DomainEndTicks);
        var viewSpan = Math.Max(1L, viewEnd - viewStart);
        var startTicks = MapXToTicks(Math.Min(x1, x2), viewStart, viewSpan, plotLeft, plotWidth);
        var endTicks = MapXToTicks(Math.Max(x1, x2), viewStart, viewSpan, plotLeft, plotWidth);
        return new TimelineRange(startTicks, endTicks);
    }

    internal TimelineContextMenuRequest BuildContextMenuRequest(double x, double y)
    {
        var plotLeft = GutterWidth;
        var plotRight = Math.Max(plotLeft + 1.0, Bounds.Width);
        var plotWidth = Math.Max(1.0, plotRight - plotLeft);
        var isZoomed = ViewportRange is not null;
        var lanesPlotHeight = Math.Max(1.0, Bounds.Height - RulerHeight - (isZoomed ? ScrollbarReservedHeight : 0.0));
        var (viewStart, viewEnd) = GetEffectiveViewport(DomainStartTicks, DomainEndTicks);
        return BuildContextMenuRequest(x, y, plotLeft, plotRight, plotWidth, lanesPlotHeight, viewStart, Math.Max(1L, viewEnd - viewStart));
    }

    private TimelineContextMenuRequest BuildContextMenuRequest(
        double x,
        double y,
        double plotLeft,
        double plotRight,
        double plotWidth,
        double lanesPlotHeight,
        long viewStart,
        long viewSpan)
    {
        var clampedX = Math.Clamp(x, plotLeft, plotRight);
        var pointerTicks = MapXToTicks(clampedX, viewStart, viewSpan, plotLeft, plotWidth);

        if (x < plotLeft && y > RulerHeight && TryGetLaneAtY(y, lanesPlotHeight) is { } lane)
        {
            return new TimelineContextMenuRequest(TimelineContextTargetKind.LaneLegend, null, lane, pointerTicks);
        }

        if (x >= plotLeft && x <= plotRight && y > RulerHeight)
        {
            var marker = HitTestMarker(x, y, plotLeft, plotWidth, lanesPlotHeight);
            if (marker is not null)
            {
                return new TimelineContextMenuRequest(TimelineContextTargetKind.Marker, marker, null, pointerTicks);
            }

            if (SelectedRange is { } sel && sel.Contains(pointerTicks, pointerTicks))
            {
                return new TimelineContextMenuRequest(TimelineContextTargetKind.Selection, null, null, pointerTicks);
            }
        }

        return new TimelineContextMenuRequest(TimelineContextTargetKind.Background, null, null, pointerTicks);
    }

    private void UpdateHoverCursor(
        Point pos,
        double plotLeft,
        double plotRight,
        double plotWidth,
        bool isZoomed,
        long viewStart,
        long viewSpan,
        double lanesPlotHeight)
    {
        if (pos.Y <= RulerHeight)
        {
            Cursor = DevCursors.Arrow;
            return;
        }

        if (pos.X < plotLeft && TryGetLaneAtY(pos.Y, lanesPlotHeight) is not null)
        {
            Cursor = DevCursors.Hand;
            return;
        }

        if (isZoomed && pos.Y >= Bounds.Height - ScrollbarHitHeight && pos.X >= plotLeft && pos.X <= plotRight)
        {
            Cursor = DevCursors.Hand;
            return;
        }

        if (SelectedRange is { } sel && pos.X >= plotLeft - EdgeResizeTolerancePx && pos.X <= plotRight + EdgeResizeTolerancePx)
        {
            var xStart = MapTicksToXUnclamped(sel.MinTicks, viewStart, viewSpan, plotLeft, plotWidth);
            var xEnd = MapTicksToXUnclamped(sel.MaxTicks, viewStart, viewSpan, plotLeft, plotWidth);
            if (Math.Abs(pos.X - xStart) <= EdgeResizeTolerancePx || Math.Abs(pos.X - xEnd) <= EdgeResizeTolerancePx)
            {
                Cursor = DevCursors.SizeWestEast;
                return;
            }
        }

        Cursor = DevCursors.Cross;
    }

    private void UpdateLaneLegendToolTip(object? tip)
    {
        if (Equals(_hoveredLaneToolTip, tip))
        {
            return;
        }

        _hoveredLaneToolTip = tip;
        ToolTip.SetTip(this, tip);
        if (tip is null)
        {
            ToolTip.SetIsOpen(this, false);
        }
    }

    private TimelineLaneInfo? TryGetLaneAtY(double y, double lanesPlotHeight)
    {
        var lanes = Lanes;
        if (lanes is null || lanes.Count == 0 || y <= RulerHeight || y > RulerHeight + lanesPlotHeight)
        {
            return null;
        }

        var index = (int)Math.Floor((y - RulerHeight) / (lanesPlotHeight / lanes.Count));
        return index >= 0 && index < lanes.Count ? lanes[index] : null;
    }

    private (long Start, long End) GetEffectiveViewport(long domainStart, long domainEnd)
    {
        if (domainEnd <= domainStart)
        {
            return (domainStart, domainStart + 1);
        }

        if (ViewportRange is { } viewport)
        {
            var min = Math.Clamp(viewport.MinTicks, domainStart, domainEnd);
            var max = Math.Clamp(viewport.MaxTicks, domainStart, domainEnd);
            if (max > min)
            {
                return (min, max);
            }
        }

        return (domainStart, domainEnd);
    }

    private TimelineMarker? HitTestMarker(double x, double y, double plotLeft, double plotWidth, double lanesPlotHeight)
    {
        var markers = Markers;
        var lanes = Lanes;
        var domainStart = DomainStartTicks;
        var domainEnd = DomainEndTicks;
        if (markers is null || markers.Count == 0 || lanes is null || lanes.Count == 0 || domainEnd <= domainStart)
        {
            return null;
        }

        var (viewStart, viewEnd) = GetEffectiveViewport(domainStart, domainEnd);
        var viewSpan = Math.Max(1L, viewEnd - viewStart);
        var laneHeight = lanesPlotHeight / lanes.Count;
        var laneUnderPointer = (int)Math.Floor((y - RulerHeight) / laneHeight);

        TimelineMarker? best = null;
        var bestScore = double.MaxValue;

        foreach (var marker in markers)
        {
            if (marker.EndTicks < viewStart || marker.StartTicks > viewEnd)
            {
                continue;
            }

            var startX = MapTicksToXUnclamped(marker.StartTicks, viewStart, viewSpan, plotLeft, plotWidth);
            var endX = MapTicksToXUnclamped(marker.EndTicks, viewStart, viewSpan, plotLeft, plotWidth);
            var distX = x < startX ? startX - x : x > endX ? x - endX : 0.0;
            if (distX > HitTestTolerancePx)
            {
                continue;
            }

            var lanePenalty = marker.LaneIndex == laneUnderPointer ? 0.0 : 3.5;
            var score = distX + lanePenalty;
            if (score < bestScore)
            {
                bestScore = score;
                best = marker;
            }
        }

        return best;
    }

    private string BuildHoverHudText(
        double hoverX,
        double hoverY,
        double plotLeft,
        double plotWidth,
        double lanesPlotHeight,
        long viewStart,
        long viewSpan,
        string timeText)
    {
        var markers = Markers;
        var lanes = Lanes;
        if (markers is null || markers.Count == 0 || lanes is null || lanes.Count == 0)
        {
            return timeText;
        }

        var laneHeight = lanesPlotHeight / lanes.Count;
        var hoveredLane = (int)Math.Floor((hoverY - RulerHeight) / laneHeight);
        var hitCount = 0;
        long slowestDuration = -1;
        TimelineMarker? singleMatch = null;
        var singleScore = double.MaxValue;

        foreach (var marker in markers)
        {
            if (marker.EndTicks < viewStart || marker.StartTicks > viewStart + viewSpan)
            {
                continue;
            }

            var startX = MapTicksToXUnclamped(marker.StartTicks, viewStart, viewSpan, plotLeft, plotWidth);
            var endX = MapTicksToXUnclamped(marker.EndTicks, viewStart, viewSpan, plotLeft, plotWidth);
            var distX = hoverX < startX ? startX - hoverX : hoverX > endX ? hoverX - endX : 0.0;
            if (distX > 6.0)
            {
                continue;
            }

            hitCount++;
            var durationTicks = Math.Max(0, marker.EndTicks - marker.StartTicks);
            if (durationTicks > slowestDuration)
            {
                slowestDuration = durationTicks;
            }

            var score = distX + (marker.LaneIndex == hoveredLane ? 0.0 : 3.0);
            if (score < singleScore)
            {
                singleScore = score;
                singleMatch = marker;
            }
        }

        if (hitCount == 1 && singleMatch is { HoverSummary.Length: > 0 } single)
        {
            return $"{timeText}   {single.HoverSummary}";
        }

        if (hitCount > 1)
        {
            var slowestText = FormatDuration(StopwatchHelper.TicksToTimeSpan(Math.Max(0, slowestDuration)));
            return $"{timeText}   {hitCount} events (slowest: {slowestText})";
        }

        return timeText;
    }

    private static void DrawRulerTicks(
        DrawingContext context,
        double plotLeft,
        double plotWidth,
        long domainStart,
        long viewStart,
        long viewSpan,
        Pen gridPen,
        SolidColorBrush mutedBrush)
    {
        var totalMs = Math.Max(0.5, StopwatchHelper.TicksToTimeSpan(viewSpan).TotalMilliseconds);
        var targetTickCount = Math.Max(2, (int)(plotWidth / 76.0));
        var stepMs = ChooseNiceStepMs(totalMs / targetTickCount);
        var stepTicks = StopwatchHelper.TimeSpanToTicks(TimeSpan.FromMilliseconds(stepMs));
        if (stepTicks <= 0)
        {
            return;
        }

        var firstOffset = Math.Max(0L, viewStart - domainStart);
        var alignedOffset = (long)Math.Ceiling((double)firstOffset / stepTicks) * stepTicks;
        var endOffset = Math.Max(firstOffset, (viewStart + viewSpan) - domainStart);

        for (var offset = alignedOffset; offset <= endOffset; offset += stepTicks)
        {
            var tickTicks = domainStart + offset;
            var x = MapTicksToXUnclamped(tickTicks, viewStart, viewSpan, plotLeft, plotWidth);
            if (x < plotLeft || x > plotLeft + plotWidth)
            {
                continue;
            }

            context.DrawLine(gridPen, new Point(x, RulerHeight - 4.0), new Point(x, RulerHeight));

            var ms = StopwatchHelper.TicksToTimeSpan(offset).TotalMilliseconds;
            var text = CreateMonoText(FormatRelativeTime(ms), 9.0, mutedBrush);
            var minX = plotLeft + 4.0;
            var maxX = plotLeft + plotWidth - text.Width - 2.0;
            if (maxX < minX)
            {
                continue;
            }

            var drawX = Math.Clamp(x + 4.0, minX, maxX);
            context.DrawText(text, new Point(drawX, (RulerHeight - text.Height) * 0.5));
        }
    }

    private static double ChooseNiceStepMs(double rawStepMs)
    {
        double[] steps = [0.25, 0.5, 1, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000, 5000, 10000, 30000, 60000];
        foreach (var step in steps)
        {
            if (step >= rawStepMs)
            {
                return step;
            }
        }

        return Math.Ceiling(rawStepMs / 60000.0) * 60000.0;
    }

    private static double MapTicksToXUnclamped(long ticks, long viewStart, long viewSpan, double plotLeft, double plotWidth)
    {
        var ratio = (double)(ticks - viewStart) / viewSpan;
        return plotLeft + ratio * plotWidth;
    }

    private static long MapXToTicks(double x, long viewStart, long viewSpan, double plotLeft, double plotWidth)
    {
        var ratio = Math.Clamp((x - plotLeft) / plotWidth, 0.0, 1.0);
        return viewStart + (long)Math.Round(ratio * viewSpan);
    }

    private static Color SelectSeverityColor(double severityScore, Color laneColor, Color warnColor, Color dangerColor)
    {
        if (severityScore >= 0.7)
        {
            return dangerColor;
        }

        return severityScore >= 0.3 ? warnColor : laneColor;
    }

    private static string FormatRelativeTime(double ms)
    {
        if (ms < 0.05)
        {
            return "0ms";
        }

        if (ms >= 1000.0)
        {
            return $"+{(ms / 1000.0).ToString("0.00", CultureInfo.InvariantCulture)}s";
        }

        if (ms < 10.0 && Math.Abs(ms - Math.Round(ms)) >= 0.05)
        {
            return $"+{ms.ToString("0.0", CultureInfo.InvariantCulture)}ms";
        }

        return $"+{ms.ToString("0", CultureInfo.InvariantCulture)}ms";
    }

    private static string FormatDuration(TimeSpan duration)
    {
        return duration.TotalMilliseconds >= 1.0
            ? $"{duration.TotalMilliseconds.ToString("0.00", CultureInfo.InvariantCulture)} ms"
            : $"{duration.TotalMicroseconds.ToString("0.#", CultureInfo.InvariantCulture)} μs";
    }

    private static FormattedText CreateText(string text, double fontSize, IBrush brush)
    {
        return new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            LabelTypeface,
            fontSize,
            brush);
    }

    private static FormattedText CreateMonoText(string text, double fontSize, IBrush brush)
    {
        return new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            MonoTypeface,
            fontSize,
            brush);
    }

    private SolidColorBrush ResolveBrush(string resourceKey, Color fallback)
    {
        return GetBrush(ResolveColor(resourceKey, fallback));
    }

    private Color ResolveColor(string resourceKey, Color fallback)
    {
        if (this.TryFindResource(resourceKey, ActualThemeVariant, out var resource) &&
            resource is ISolidColorBrush brush)
        {
            return brush.Color;
        }

        return fallback;
    }

    private SolidColorBrush GetBrush(Color color)
    {
        var key = ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
        if (!_brushCache.TryGetValue(key, out var brush))
        {
            brush = new SolidColorBrush(color);
            _brushCache[key] = brush;
        }

        return brush;
    }

    private static Color WithAlpha(Color color, byte alpha)
    {
        return Color.FromArgb(alpha, color.R, color.G, color.B);
    }

    private enum DragMode
    {
        None,
        BrushCreate,
        ResizeStart,
        ResizeEnd,
        PanMiddle,
        PanScrollbar,
    }

    private struct BucketEntry
    {
        public int Count;
        public double MaxSeverity;
        public bool AnyHighlighted;
        public bool AnyInRange;
    }
}
