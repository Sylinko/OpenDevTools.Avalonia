using Avalonia.Controls.Metadata;

namespace ClassicDiagnostics.Avalonia.Controls;

/// <summary>
/// Container-driven responsive toolbar border that toggles the <c>:compact</c> pseudo-class
/// based on its own width with a hysteresis band to prevent layout oscillation.
/// </summary>
[PseudoClasses(":compact")]
internal sealed class AdaptiveBar : Border
{
    public static readonly StyledProperty<double> CompactThresholdProperty =
        AvaloniaProperty.Register<AdaptiveBar, double>(nameof(CompactThreshold), 320.0);

    public static readonly StyledProperty<double> CompactHysteresisProperty =
        AvaloniaProperty.Register<AdaptiveBar, double>(nameof(CompactHysteresis), 12.0);

    public static readonly DirectProperty<AdaptiveBar, bool> IsCompactProperty =
        AvaloniaProperty.RegisterDirect<AdaptiveBar, bool>(
            nameof(IsCompact),
            static o => o.IsCompact);

    public AdaptiveBar()
    {
        Classes.Add("adaptive-bar");
    }

    public double CompactThreshold
    {
        get => GetValue(CompactThresholdProperty);
        set => SetValue(CompactThresholdProperty, value);
    }

    public double CompactHysteresis
    {
        get => GetValue(CompactHysteresisProperty);
        set => SetValue(CompactHysteresisProperty, value);
    }

    public bool IsCompact
    {
        get;
        private set
        {
            if (SetAndRaise(IsCompactProperty, ref field, value))
            {
                PseudoClasses.Set(":compact", value);
            }
        }
    }

    protected override Type StyleKeyOverride => typeof(Border);

    internal void UpdateCompactForWidth(double width)
    {
        if (width <= 0)
        {
            return;
        }

        if (!IsCompact && width < CompactThreshold)
        {
            IsCompact = true;
        }
        else if (IsCompact && width >= CompactThreshold + CompactHysteresis)
        {
            IsCompact = false;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == BoundsProperty ||
            change.Property == CompactThresholdProperty ||
            change.Property == CompactHysteresisProperty)
        {
            UpdateCompactForWidth(Bounds.Width);
        }
    }
}
