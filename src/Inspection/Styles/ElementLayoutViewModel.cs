using System.Windows.Input;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Inspection.Properties;

namespace OpenDevTools.Avalonia.Inspection.Styles;

internal sealed class ElementLayoutViewModel : ObservableObject, IDisposable
{
    private readonly Visual _visual;
    private readonly IPropertyMutationRecorder? _mutationRecorder;
    private readonly AvaloniaProperty<Thickness>? _borderProperty;
    private readonly AvaloniaProperty<Thickness>? _paddingProperty;
    private string? _widthConstraint;
    private string? _heightConstraint;
    private bool _isUpdatingFromControl;
    private bool _isDisposed;

    public ElementLayoutViewModel(Visual visual, IPropertyMutationRecorder? mutationRecorder = null)
    {
        _visual = visual ?? throw new ArgumentNullException(nameof(visual));
        _mutationRecorder = mutationRecorder;

        _paddingProperty = ResolveThicknessProperty(visual, Decorator.PaddingProperty, TemplatedControl.PaddingProperty, TextBlock.PaddingProperty);
        _borderProperty = ResolveThicknessProperty(visual, Border.BorderThicknessProperty, TemplatedControl.BorderThicknessProperty);

        HasPadding = _paddingProperty is not null;
        HasBorder = _borderProperty is not null;

        SetHorizontalAlignmentCommand = new RelayCommand<HorizontalAlignment>(alignment => HorizontalAlignment = alignment);
        SetVerticalAlignmentCommand = new RelayCommand<VerticalAlignment>(alignment => VerticalAlignment = alignment);

        _visual.PropertyChanged += OnVisualPropertyChanged;
        SyncFromVisual();
    }

    public bool HasPadding { get; }

    public bool HasBorder { get; }

    public Thickness MarginThickness
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && !_isUpdatingFromControl && _visual is Layoutable)
            {
                ApplyLayoutProperty(Layoutable.MarginProperty, value);
            }
        }
    }

    public Thickness BorderThickness
    {
        get;
        set
        {
            if (!SetProperty(ref field, value) || _isUpdatingFromControl || _borderProperty is null)
            {
                return;
            }

            ApplyLayoutProperty(_borderProperty, value);
        }
    }

    public Thickness PaddingThickness
    {
        get;
        set
        {
            if (!SetProperty(ref field, value) || _isUpdatingFromControl || _paddingProperty is null)
            {
                return;
            }

            ApplyLayoutProperty(_paddingProperty, value);
        }
    }

    public string WidthText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "0";

    public string HeightText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "0";

    public string? WidthConstraint
    {
        get => _widthConstraint;
        private set
        {
            if (SetProperty(ref _widthConstraint, value))
            {
                RaisePropertyChanged(nameof(HasWidthConstraint));
            }
        }
    }

    public bool HasWidthConstraint => !string.IsNullOrEmpty(_widthConstraint);

    public string? HeightConstraint
    {
        get => _heightConstraint;
        private set
        {
            if (SetProperty(ref _heightConstraint, value))
            {
                RaisePropertyChanged(nameof(HasHeightConstraint));
            }
        }
    }

    public bool HasHeightConstraint => !string.IsNullOrEmpty(_heightConstraint);

    public HorizontalAlignment HorizontalAlignment
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                if (!_isUpdatingFromControl && _visual is Layoutable)
                {
                    ApplyLayoutProperty(Layoutable.HorizontalAlignmentProperty, value);
                }

                RaiseHorizontalFlags();
            }
        }
    }

    public bool IsHLeft => HorizontalAlignment == HorizontalAlignment.Left;

    public bool IsHCenter => HorizontalAlignment == HorizontalAlignment.Center;

    public bool IsHRight => HorizontalAlignment == HorizontalAlignment.Right;

    public bool IsHStretch => HorizontalAlignment == HorizontalAlignment.Stretch;

    public VerticalAlignment VerticalAlignment
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                if (!_isUpdatingFromControl && _visual is Layoutable)
                {
                    ApplyLayoutProperty(Layoutable.VerticalAlignmentProperty, value);
                }

                RaiseVerticalFlags();
            }
        }
    }

    public bool IsVTop => VerticalAlignment == VerticalAlignment.Top;

    public bool IsVCenter => VerticalAlignment == VerticalAlignment.Center;

    public bool IsVBottom => VerticalAlignment == VerticalAlignment.Bottom;

    public bool IsVStretch => VerticalAlignment == VerticalAlignment.Stretch;

    public string BoundsText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "-";

    public string DesiredSizeText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "-";

    public string RenderTransformText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "None";

    public bool IsVisible
    {
        get;
        private set => SetProperty(ref field, value);
    } = true;

    public string OpacityText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "1";

    public int ZIndex
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool ClipToBounds
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public ICommand SetHorizontalAlignmentCommand { get; }

    public ICommand SetVerticalAlignmentCommand { get; }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _visual.PropertyChanged -= OnVisualPropertyChanged;
    }

    private static readonly HashSet<AvaloniaProperty> LayoutWatchedProperties =
    [
        Visual.BoundsProperty,
        Layoutable.MarginProperty,
        Layoutable.WidthProperty,
        Layoutable.HeightProperty,
        Layoutable.MinWidthProperty,
        Layoutable.MaxWidthProperty,
        Layoutable.MinHeightProperty,
        Layoutable.MaxHeightProperty,
        Layoutable.HorizontalAlignmentProperty,
        Layoutable.VerticalAlignmentProperty,
        Visual.IsVisibleProperty,
        Visual.OpacityProperty,
        Visual.RenderTransformProperty,
        Visual.ZIndexProperty,
        Visual.ClipToBoundsProperty,
    ];

    private void OnVisualPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        var prop = e.Property;
        if (prop != _borderProperty && prop != _paddingProperty && !LayoutWatchedProperties.Contains(prop))
        {
            return;
        }

        SyncFromVisual();
    }

    private void SyncFromVisual()
    {
        if (_isDisposed)
        {
            return;
        }

        try
        {
            _isUpdatingFromControl = true;

            if (_visual is Layoutable layoutable)
            {
                MarginThickness = layoutable.Margin;
                HorizontalAlignment = layoutable.HorizontalAlignment;
                VerticalAlignment = layoutable.VerticalAlignment;
                WidthConstraint = FormatConstraint(layoutable.MinWidth, layoutable.Width, layoutable.MaxWidth);
                HeightConstraint = FormatConstraint(layoutable.MinHeight, layoutable.Height, layoutable.MaxHeight);
            }

            BorderThickness = _borderProperty is not null && _visual.GetValue(_borderProperty) is Thickness borderValue
                ? borderValue
                : default;
            PaddingThickness = _paddingProperty is not null && _visual.GetValue(_paddingProperty) is Thickness paddingValue
                ? paddingValue
                : default;

            var bounds = _visual.Bounds;
            WidthText = $"{bounds.Width:0.##}";
            HeightText = $"{bounds.Height:0.##}";
            BoundsText = $"{bounds.X:0.##}, {bounds.Y:0.##}, {bounds.Width:0.##} × {bounds.Height:0.##}";
            DesiredSizeText = _visual is Layoutable layoutForSize ?
                $"{layoutForSize.DesiredSize.Width:0.##} × {layoutForSize.DesiredSize.Height:0.##}" :
                "-";
            RenderTransformText = _visual.RenderTransform?.ToString() ?? "None";
            IsVisible = _visual.IsVisible;
            OpacityText = $"{_visual.Opacity:0.###}";
            ZIndex = _visual.ZIndex;
            ClipToBounds = _visual.ClipToBounds;
        }
        finally
        {
            _isUpdatingFromControl = false;
        }
    }

    private void RaiseHorizontalFlags()
    {
        RaisePropertyChanged(nameof(IsHLeft));
        RaisePropertyChanged(nameof(IsHCenter));
        RaisePropertyChanged(nameof(IsHRight));
        RaisePropertyChanged(nameof(IsHStretch));
    }

    private void RaiseVerticalFlags()
    {
        RaisePropertyChanged(nameof(IsVTop));
        RaisePropertyChanged(nameof(IsVCenter));
        RaisePropertyChanged(nameof(IsVBottom));
        RaisePropertyChanged(nameof(IsVStretch));
    }

    private void ApplyLayoutProperty<T>(AvaloniaProperty<T> property, T value)
    {
        var diagnostic = _visual.GetDiagnostic(property);
        var oldValue = ReferenceEquals(diagnostic.Value, AvaloniaProperty.UnsetValue) ? null : diagnostic.Value;
        var hadLocalValue = diagnostic.Priority == BindingPriority.LocalValue;

        _visual.SetCurrentValue(property, value);

        _mutationRecorder?.RecordMutation(new PropertyMutationRecord(
            Target: _visual,
            PropertyPath: property.Name,
            PropertyName: property.Name,
            AvaloniaProperty: property,
            OldValue: oldValue,
            NewValue: value,
            Timestamp: DateTimeOffset.UtcNow,
            RootTarget: _visual,
            EntryKind: PropertyEntryKind.Avalonia,
            MutationKind: PropertyMutationKind.SetValue,
            OldPriority: diagnostic.Priority,
            HadLocalValue: hadLocalValue));
    }

    private static AvaloniaProperty<Thickness>? ResolveThicknessProperty(
        AvaloniaObject target,
        params AvaloniaProperty<Thickness>[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (AvaloniaPropertyRegistry.Instance.IsRegistered(target, candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string? FormatConstraint(double min, double explicitValue, double max)
    {
        var parts = new List<string>();
        if (min > 0)
        {
            parts.Add($"Min {min:0.##}");
        }

        if (!double.IsNaN(explicitValue))
        {
            parts.Add($"Set {explicitValue:0.##}");
        }

        if (!double.IsPositiveInfinity(max))
        {
            parts.Add($"Max {max:0.##}");
        }

        return parts.Count > 0 ? string.Join(", ", parts) : null;
    }
}