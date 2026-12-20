using Avalonia.Media;

namespace ClassicDiagnostics.Avalonia.Controls.Timeline;

internal readonly record struct TimelineRange(long StartTicks, long EndTicks)
{
    public long MinTicks => Math.Min(StartTicks, EndTicks);

    public long MaxTicks => Math.Max(StartTicks, EndTicks);

    public long DurationTicks => Math.Max(0, MaxTicks - MinTicks);

    public bool Contains(long startTicks, long endTicks)
    {
        var min = MinTicks;
        var max = MaxTicks;
        var entryMin = Math.Min(startTicks, endTicks);
        var entryMax = Math.Max(startTicks, endTicks);
        return entryMax >= min && entryMin <= max;
    }
}

internal sealed record TimelineLaneInfo(string Key, string Label, Color Color, bool IsEnabled = true, object? ToolTip = null);

internal readonly record struct TimelineMarker(
    int LaneIndex,
    long StartTicks,
    long EndTicks,
    double SeverityScore,
    bool IsHighlighted,
    object? Tag,
    string? HoverSummary = null);

internal enum TimelineContextTargetKind
{
    Background,
    Marker,
    Selection,
    LaneLegend,
}

internal sealed record TimelineContextMenuRequest(
    TimelineContextTargetKind TargetKind,
    TimelineMarker? Marker,
    TimelineLaneInfo? Lane,
    long PointerTicks);
