namespace OpenDevTools.Avalonia.Controls;

/// <summary>
/// Clips its child to a true rounded-rectangle geometry matching <see cref="CornerRadius"/>,
/// preventing rectangular headers, footers, or scrollbars from painting over rounded card borders.
/// </summary>
internal sealed class RoundedClipBorder : Decorator
{
    public static readonly StyledProperty<CornerRadius> CornerRadiusProperty =
        Border.CornerRadiusProperty.AddOwner<RoundedClipBorder>();

    public CornerRadius CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty || change.Property == CornerRadiusProperty)
        {
            UpdateClip();
        }
    }

    private void UpdateClip()
    {
        var radius = CornerRadius.TopLeft;
        Clip = Bounds.Width > 0 && Bounds.Height > 0 && radius > 0
            ? new RectangleGeometry(new Rect(Bounds.Size), radius, radius)
            : null;
    }
}
