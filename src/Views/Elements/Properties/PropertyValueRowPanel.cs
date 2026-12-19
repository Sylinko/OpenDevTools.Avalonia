namespace ClassicDiagnostics.Avalonia.Views.Elements.Properties;

/// <summary>
/// Arranges a property row's value editor (capped at <see cref="MaxValueWidth"/>) immediately
/// followed by a left-aligned trailing actions strip so values and action icons stay aligned.
/// </summary>
internal sealed class PropertyValueRowPanel : Panel
{
    public static readonly StyledProperty<double> MaxValueWidthProperty =
        AvaloniaProperty.Register<PropertyValueRowPanel, double>(nameof(MaxValueWidth), 340.0);

    public static readonly StyledProperty<double> MinActionsWidthProperty =
        AvaloniaProperty.Register<PropertyValueRowPanel, double>(nameof(MinActionsWidth), 64.0);

    public static readonly StyledProperty<double> ColumnSpacingProperty =
        AvaloniaProperty.Register<PropertyValueRowPanel, double>(nameof(ColumnSpacing), 6.0);

    public double MaxValueWidth
    {
        get => GetValue(MaxValueWidthProperty);
        set => SetValue(MaxValueWidthProperty, value);
    }

    public double MinActionsWidth
    {
        get => GetValue(MinActionsWidthProperty);
        set => SetValue(MinActionsWidthProperty, value);
    }

    public double ColumnSpacing
    {
        get => GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    static PropertyValueRowPanel()
    {
        AffectsMeasure<PropertyValueRowPanel>(MaxValueWidthProperty, MinActionsWidthProperty, ColumnSpacingProperty);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0)
        {
            return default;
        }

        var spacing = ColumnSpacing;
        var maxValW = MaxValueWidth;
        var valueChild = Children[0];
        var actionsChild = Children.Count > 1 ? Children[1] : null;

        var actionsDesired = default(Size);
        if (actionsChild is not null)
        {
            actionsChild.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            actionsDesired = actionsChild.DesiredSize;
        }

        var reservedActionsW = Math.Max(MinActionsWidth, actionsDesired.Width);
        var valueWidth = double.IsInfinity(availableSize.Width)
            ? maxValW
            : Math.Max(60.0, Math.Min(maxValW, availableSize.Width - reservedActionsW - spacing));

        valueChild.Measure(new Size(valueWidth, availableSize.Height));

        var totalHeight = Math.Max(valueChild.DesiredSize.Height, actionsDesired.Height);
        var totalWidth = double.IsInfinity(availableSize.Width)
            ? valueWidth + spacing + reservedActionsW
            : availableSize.Width;
        return new Size(Math.Max(0, totalWidth), totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0)
        {
            return finalSize;
        }

        var spacing = ColumnSpacing;
        var maxValW = MaxValueWidth;
        var valueChild = Children[0];
        var actionsChild = Children.Count > 1 ? Children[1] : null;

        var reservedActionsW = Math.Max(MinActionsWidth, actionsChild?.DesiredSize.Width ?? 0.0);
        var valueWidth = Math.Max(60.0, Math.Min(maxValW, finalSize.Width - reservedActionsW - spacing));
        valueWidth = Math.Min(valueWidth, Math.Max(0, finalSize.Width));

        valueChild.Arrange(new Rect(0, 0, valueWidth, finalSize.Height));

        if (actionsChild is not null)
        {
            var actionsX = valueWidth + spacing;
            var actionsW = Math.Max(0, finalSize.Width - actionsX);
            actionsChild.Arrange(new Rect(actionsX, 0, actionsW, finalSize.Height));
        }

        return finalSize;
    }
}
