namespace OpenDevTools.Avalonia.Controls.DetachableInspector;

internal sealed class DetachableInspectorDescriptor
{
    public required string Title { get; init; }

    public string? Subtitle { get; init; }

    public required Control Content { get; init; }

    public Control? Anchor { get; init; }

    public PlacementMode Placement { get; init; } = PlacementMode.BottomEdgeAlignedRight;

    public double DefaultWidth { get; init; } = 300;

    public double MaxAutoHeight { get; init; } = 540;

    public Size MinSize { get; init; } = new(260, 180);

    public bool UseScrollableBody { get; init; } = true;

    public Action<bool>? OnPinnedStateChanged { get; init; }

    public Action? OnClosed { get; init; }
}
