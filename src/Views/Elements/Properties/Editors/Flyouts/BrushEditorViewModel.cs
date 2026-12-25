using System.Collections.ObjectModel;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;

namespace OpenDevTools.Avalonia.Views.Elements.Properties.Editors.Flyouts;

internal enum BrushEditorMode
{
    Null,
    Solid,
    Linear,
    Radial,
    Conic,
    Custom,
}

internal sealed record BrushModeOption(BrushEditorMode Mode, string Label);

internal sealed class GradientStopItemViewModel : ObservableObject
{
    private readonly Action<GradientStopItemViewModel> _onChanged;
    private bool _syncingColorPicker;

    public Color Color
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(SwatchBrush));
                RaisePropertyChanged(nameof(HexText));
                if (!_syncingColorPicker && ColorPicker is { } picker)
                {
                    picker.SetColorFromExternal(value);
                }

                _onChanged(this);
            }
        }
    }

    public bool IsColorPickerExpanded
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && value && ColorPicker is null)
            {
                var picker = new DevColorPickerViewModel(Color, showFooter: false);
                picker.UserColorChanged += color =>
                {
                    _syncingColorPicker = true;
                    try
                    {
                        Color = color;
                    }
                    finally
                    {
                        _syncingColorPicker = false;
                    }
                };
                ColorPicker = picker;
            }
        }
    }

    public DevColorPickerViewModel? ColorPicker
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public RelayCommand ToggleColorPickerCommand { get; }

    public double Offset
    {
        get;
        set
        {
            var clamped = Math.Clamp(value, 0.0, 1.0);
            if (Math.Abs(field - clamped) < 0.0001)
            {
                return;
            }

            field = clamped;
            RaisePropertyChanged();
            RaisePropertyChanged(nameof(OffsetText));
            _onChanged(this);
        }
    }

    public IBrush SwatchBrush => new SolidColorBrush(Color);

    public string HexText => DevColorPickerViewModel.FormatHex(Color);

    public string OffsetText => Offset.ToString("0.##", CultureInfo.InvariantCulture);

    public bool CanRemove
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                RemoveCommand.RaiseCanExecuteChanged();
            }
        }
    } = true;

    public RelayCommand RemoveCommand { get; }

    public GradientStopItemViewModel(
        Color color,
        double offset,
        Action<GradientStopItemViewModel> onChanged,
        Action<GradientStopItemViewModel> onRemove,
        Action<GradientStopItemViewModel>? onToggleColorPicker = null)
    {
        _onChanged = static _ => { };
        Color = color;
        Offset = offset;
        _onChanged = onChanged;
        RemoveCommand = new RelayCommand(() => onRemove(this), () => CanRemove);
        ToggleColorPickerCommand = new RelayCommand(() =>
        {
            if (onToggleColorPicker is not null)
            {
                onToggleColorPicker(this);
            }
            else
            {
                IsColorPickerExpanded = !IsColorPickerExpanded;
            }
        });
    }

    public bool ApplyHex(string? text)
    {
        if (!DevColorPickerViewModel.TryParseColor(text, out var parsed))
        {
            RaisePropertyChanged(nameof(HexText));
            return false;
        }

        Color = parsed;
        return true;
    }

    public bool ApplyOffset(string? text)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            !double.IsFinite(parsed))
        {
            RaisePropertyChanged(nameof(OffsetText));
            return false;
        }

        Offset = parsed;
        return true;
    }
}

internal sealed class BrushEditorViewModel : ObservableObject
{
    public PropertyEditSession Session { get; }

    public IReadOnlyList<BrushModeOption> ModeOptions { get; }

    public BrushModeOption? SelectedModeOption
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && value is not null)
            {
                SelectedMode = value.Mode;
            }
        }
    }

    public BrushEditorMode SelectedMode
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                var matchingOption = ModeOptions.FirstOrDefault(o => o.Mode == value);
                if (!Equals(SelectedModeOption, matchingOption))
                {
                    SelectedModeOption = matchingOption;
                }

                RaiseModeVisibility();
                if (!_isSyncing)
                {
                    ApplyModeSwitch(value);
                }
            }
        }
    }

    public bool IsNullMode => SelectedMode == BrushEditorMode.Null;

    public bool IsSolidMode => SelectedMode == BrushEditorMode.Solid;

    public bool IsGradientMode => SelectedMode is BrushEditorMode.Linear or BrushEditorMode.Radial or BrushEditorMode.Conic;

    public bool IsLinearMode => SelectedMode == BrushEditorMode.Linear;

    public bool IsRadialMode => SelectedMode == BrushEditorMode.Radial;

    public bool IsConicMode => SelectedMode == BrushEditorMode.Conic;

    public bool IsCustomMode => SelectedMode == BrushEditorMode.Custom;

    public DevColorPickerViewModel SolidColorPicker { get; }

    public IBrush? PreviewBrush
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public double Opacity
    {
        get;
        set
        {
            var clamped = Math.Clamp(value, 0.0, 1.0);
            if (Math.Abs(field - clamped) < 0.0001)
            {
                return;
            }

            field = clamped;
            RaisePropertyChanged();
            RaisePropertyChanged(nameof(OpacityText));
            if (!_isSyncing)
            {
                ApplyBrushMutation();
            }
        }
    } = 1.0;

    public string OpacityText => Opacity.ToString("0.##", CultureInfo.InvariantCulture);

    public IReadOnlyList<GradientSpreadMethod> SpreadMethods { get; } = Enum.GetValues<GradientSpreadMethod>();

    public GradientSpreadMethod SpreadMethod
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && !_isSyncing)
            {
                ApplyBrushMutation();
            }
        }
    }

    public string StartPointText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "0%, 0%";

    public string EndPointText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "100%, 100%";

    public string CenterText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "50%, 50%";

    public string OriginText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "50%, 50%";

    public string RadiusXText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "50%";

    public string RadiusYText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "50%";

    public double Angle
    {
        get;
        set
        {
            var clamped = Math.Clamp(value, 0.0, 360.0);
            if (Math.Abs(field - clamped) < 0.0001)
            {
                return;
            }

            field = clamped;
            RaisePropertyChanged();
            RaisePropertyChanged(nameof(AngleText));
            if (!_isSyncing)
            {
                ApplyBrushMutation();
            }
        }
    }

    public string AngleText => Angle.ToString("0.#", CultureInfo.InvariantCulture);

    public string CustomTypeName
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    public ObservableCollection<GradientStopItemViewModel> Stops { get; } = [];

    public RelayCommand AddStopCommand { get; }

    public RelayCommand DrillInCommand { get; }

    private bool _isSyncing;
    private IBrush? _customOriginalBrush;
    private Color _currentColor = Color.FromRgb(0x3B, 0x82, 0xF6);
    private List<GradientStop> _cachedStops =
    [
        new(Color.FromRgb(0x3B, 0x82, 0xF6), 0.0),
        new(Color.FromRgb(0x8B, 0x5C, 0xF6), 1.0),
    ];

    private RelativePoint _startPoint = RelativePoint.TopLeft;
    private RelativePoint _endPoint = RelativePoint.BottomRight;
    private RelativePoint _center = RelativePoint.Center;
    private RelativePoint _origin = RelativePoint.Center;
    private RelativeScalar _radiusX = RelativeScalar.Middle;
    private RelativeScalar _radiusY = RelativeScalar.Middle;
    private IBrush? _currentBrush;

    public BrushEditorViewModel(PropertyEditorContext context)
    {
        Session = new PropertyEditSession(context);
        Session.Reverted += (_, _) => LoadFromBrush(Session.OriginalValue as IBrush);

        var initialBrush = context.Entry.Value as IBrush;
        var initialMode = DetectBrushMode(initialBrush);
        if (initialMode == BrushEditorMode.Custom)
        {
            _customOriginalBrush = initialBrush;
        }

        ModeOptions = BuildModeOptions(context.Entry.DeclaredType, initialMode == BrushEditorMode.Custom);

        SolidColorPicker = new DevColorPickerViewModel(_currentColor, showFooter: false);
        SolidColorPicker.RevertRequested += (_, _) => Session.Revert();
        SolidColorPicker.UserColorChanged += color =>
        {
            if (_isSyncing)
            {
                return;
            }

            _currentColor = color;
            var solid = new SolidColorBrush(color, Opacity);
            _currentBrush = solid;
            PreviewBrush = solid;
            Session.Commit(solid);
        };

        AddStopCommand = new RelayCommand(AddStop);
        DrillInCommand = new RelayCommand(() => context.OpenDrillIn(), () => context.Entry.CanDrillIn);

        LoadFromBrush(initialBrush);
    }

    public static BrushEditorMode DetectBrushMode(IBrush? brush)
    {
        return brush switch
        {
            null => BrushEditorMode.Null,
            ISolidColorBrush => BrushEditorMode.Solid,
            ILinearGradientBrush => BrushEditorMode.Linear,
            IRadialGradientBrush => BrushEditorMode.Radial,
            IConicGradientBrush => BrushEditorMode.Conic,
            _ => BrushEditorMode.Custom,
        };
    }

    public bool ApplyOpacityText(string? text)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            !double.IsFinite(parsed))
        {
            RaisePropertyChanged(nameof(OpacityText));
            return false;
        }

        Opacity = parsed;
        return true;
    }

    public bool ApplyAngleText(string? text)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            !double.IsFinite(parsed))
        {
            RaisePropertyChanged(nameof(AngleText));
            return false;
        }

        Angle = parsed;
        return true;
    }

    public bool ApplyStartPoint(string? text) => TryParseRelativePoint(text, ref _startPoint, v => StartPointText = v);

    public bool ApplyEndPoint(string? text) => TryParseRelativePoint(text, ref _endPoint, v => EndPointText = v);

    public bool ApplyCenter(string? text) => TryParseRelativePoint(text, ref _center, v => CenterText = v);

    public bool ApplyOrigin(string? text) => TryParseRelativePoint(text, ref _origin, v => OriginText = v);

    public bool ApplyRadiusX(string? text) => TryParseRelativeScalar(text, ref _radiusX, v => RadiusXText = v);

    public bool ApplyRadiusY(string? text) => TryParseRelativeScalar(text, ref _radiusY, v => RadiusYText = v);

    private bool TryParseRelativePoint(string? text, ref RelativePoint target, Action<string> setter)
    {
        try
        {
            var parsed = RelativePoint.Parse(text ?? string.Empty);
            target = parsed;
            setter(SpecializedEditorHelpers.FormatRelativePoint(parsed));
            ApplyBrushMutation();
            return true;
        }
        catch
        {
            RaisePropertyChanged(nameof(StartPointText));
            RaisePropertyChanged(nameof(EndPointText));
            RaisePropertyChanged(nameof(CenterText));
            RaisePropertyChanged(nameof(OriginText));
            return false;
        }
    }

    private bool TryParseRelativeScalar(string? text, ref RelativeScalar target, Action<string> setter)
    {
        try
        {
            var parsed = RelativeScalar.Parse(text ?? string.Empty);
            target = parsed;
            setter(parsed.ToString());
            ApplyBrushMutation();
            return true;
        }
        catch
        {
            RaisePropertyChanged(nameof(RadiusXText));
            RaisePropertyChanged(nameof(RadiusYText));
            return false;
        }
    }

    private void LoadFromBrush(IBrush? brush)
    {
        _isSyncing = true;
        try
        {
            _currentBrush = brush;
            PreviewBrush = brush;
            var detectedMode = DetectBrushMode(brush);
            SelectedMode = detectedMode;
            SelectedModeOption = ModeOptions.FirstOrDefault(o => o.Mode == detectedMode) ?? ModeOptions.FirstOrDefault();

            switch (brush)
            {
                case null:
                    Opacity = 1.0;
                    break;

                case ISolidColorBrush solid:
                    _currentColor = solid.Color;
                    Opacity = solid.Opacity;
                    SolidColorPicker.ResetOriginalColor(solid.Color);
                    break;

                case IGradientBrush gradient:
                    Opacity = gradient.Opacity;
                    SpreadMethod = gradient.SpreadMethod;
                    if (gradient.GradientStops.Count > 0)
                    {
                        _cachedStops = gradient.GradientStops
                            .Select(s => new GradientStop(s.Color, s.Offset))
                            .ToList();
                        _currentColor = _cachedStops[0].Color;
                        SolidColorPicker.ResetOriginalColor(_currentColor);
                    }

                    if (gradient is ILinearGradientBrush linear)
                    {
                        _startPoint = linear.StartPoint;
                        _endPoint = linear.EndPoint;
                    }
                    else if (gradient is IRadialGradientBrush radial)
                    {
                        _center = radial.Center;
                        _origin = radial.GradientOrigin;
                        _radiusX = radial.RadiusX;
                        _radiusY = radial.RadiusY;
                    }
                    else if (gradient is IConicGradientBrush conic)
                    {
                        _center = conic.Center;
                        Angle = conic.Angle;
                    }

                    SyncStopsCollection();
                    break;

                default:
                    _customOriginalBrush = brush;
                    CustomTypeName = brush.GetType().Name;
                    Opacity = brush.Opacity;
                    break;
            }

            StartPointText = SpecializedEditorHelpers.FormatRelativePoint(_startPoint);
            EndPointText = SpecializedEditorHelpers.FormatRelativePoint(_endPoint);
            CenterText = SpecializedEditorHelpers.FormatRelativePoint(_center);
            OriginText = SpecializedEditorHelpers.FormatRelativePoint(_origin);
            RadiusXText = _radiusX.ToString();
            RadiusYText = _radiusY.ToString();
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void ApplyModeSwitch(BrushEditorMode mode)
    {
        if (mode == BrushEditorMode.Null)
        {
            _currentBrush = null;
            PreviewBrush = null;
            Session.Commit(null);
            return;
        }

        if (mode == BrushEditorMode.Custom && _customOriginalBrush is not null)
        {
            _currentBrush = _customOriginalBrush;
            PreviewBrush = _customOriginalBrush;
            Session.Commit(_customOriginalBrush);
            return;
        }

        if (mode == BrushEditorMode.Solid)
        {
            _isSyncing = true;
            try
            {
                SolidColorPicker.ResetOriginalColor(_currentColor);
            }
            finally
            {
                _isSyncing = false;
            }

            var solid = new SolidColorBrush(_currentColor, Opacity);
            _currentBrush = solid;
            PreviewBrush = solid;
            Session.Commit(solid);
            return;
        }

        SyncStopsCollection();
        ApplyBrushMutation();
    }

    private void ApplyBrushMutation()
    {
        if (_isSyncing)
        {
            return;
        }

        IBrush? next = SelectedMode switch
        {
            BrushEditorMode.Null => null,
            BrushEditorMode.Solid => new SolidColorBrush(_currentColor, Opacity),
            BrushEditorMode.Linear => BuildLinearGradient(),
            BrushEditorMode.Radial => BuildRadialGradient(),
            BrushEditorMode.Conic => BuildConicGradient(),
            BrushEditorMode.Custom => _customOriginalBrush,
            _ => _currentBrush,
        };

        _currentBrush = next;
        PreviewBrush = next;
        Session.Commit(next);
    }

    private LinearGradientBrush BuildLinearGradient()
    {
        var brush = new LinearGradientBrush
        {
            Opacity = Opacity,
            SpreadMethod = SpreadMethod,
            StartPoint = _startPoint,
            EndPoint = _endPoint,
        };
        PopulateStops(brush);
        return brush;
    }

    private RadialGradientBrush BuildRadialGradient()
    {
        var brush = new RadialGradientBrush
        {
            Opacity = Opacity,
            SpreadMethod = SpreadMethod,
            Center = _center,
            GradientOrigin = _origin,
            RadiusX = _radiusX,
            RadiusY = _radiusY,
        };
        PopulateStops(brush);
        return brush;
    }

    private ConicGradientBrush BuildConicGradient()
    {
        var brush = new ConicGradientBrush
        {
            Opacity = Opacity,
            SpreadMethod = SpreadMethod,
            Center = _center,
            Angle = Angle,
        };
        PopulateStops(brush);
        return brush;
    }

    private void PopulateStops(GradientBrush target)
    {
        _cachedStops = Stops.Count > 0
            ? Stops.Select(s => new GradientStop(s.Color, s.Offset)).ToList()
            : _cachedStops;
        foreach (var stop in _cachedStops)
        {
            target.GradientStops.Add(new GradientStop(stop.Color, stop.Offset));
        }
    }

    private void SyncStopsCollection()
    {
        Stops.Clear();
        if (_cachedStops.Count == 0)
        {
            _cachedStops =
            [
                new(Color.FromRgb(0x3B, 0x82, 0xF6), 0.0),
                new(Color.FromRgb(0x8B, 0x5C, 0xF6), 1.0),
            ];
        }

        foreach (var stop in _cachedStops)
        {
            Stops.Add(CreateStopVm(stop.Color, stop.Offset));
        }

        UpdateStopCanRemove();
    }

    private GradientStopItemViewModel CreateStopVm(Color color, double offset)
    {
        return new GradientStopItemViewModel(
            color,
            offset,
            _ =>
            {
                if (!_isSyncing)
                {
                    ApplyBrushMutation();
                }
            },
            RemoveStop,
            ToggleStopColorPicker);
    }

    private void ToggleStopColorPicker(GradientStopItemViewModel target)
    {
        var next = !target.IsColorPickerExpanded;
        if (next)
        {
            foreach (var stop in Stops)
            {
                if (!ReferenceEquals(stop, target))
                {
                    stop.IsColorPickerExpanded = false;
                }
            }
        }

        target.IsColorPickerExpanded = next;
    }

    private void AddStop()
    {
        var newColor = Stops.Count > 0 ? Stops[^1].Color : Color.FromRgb(0x3B, 0x82, 0xF6);
        var newOffset = Stops.Count > 0 ? Math.Clamp(Stops[^1].Offset * 0.5 + 0.5, 0.0, 1.0) : 1.0;
        Stops.Add(CreateStopVm(newColor, newOffset));
        UpdateStopCanRemove();
        ApplyBrushMutation();
    }

    private void RemoveStop(GradientStopItemViewModel item)
    {
        if (Stops.Count <= 2)
        {
            return;
        }

        Stops.Remove(item);
        UpdateStopCanRemove();
        ApplyBrushMutation();
    }

    private void UpdateStopCanRemove()
    {
        var canRemove = Stops.Count > 2;
        foreach (var stop in Stops)
        {
            stop.CanRemove = canRemove;
        }
    }

    private void RaiseModeVisibility()
    {
        RaisePropertyChanged(nameof(IsNullMode));
        RaisePropertyChanged(nameof(IsSolidMode));
        RaisePropertyChanged(nameof(IsGradientMode));
        RaisePropertyChanged(nameof(IsLinearMode));
        RaisePropertyChanged(nameof(IsRadialMode));
        RaisePropertyChanged(nameof(IsConicMode));
        RaisePropertyChanged(nameof(IsCustomMode));
    }

    private static List<BrushModeOption> BuildModeOptions(Type declaredType, bool includeCustom)
    {
        var list = new List<BrushModeOption>();
        if (declaredType.IsAssignableFrom(typeof(IBrush)) || declaredType.IsInterface || declaredType.IsAbstract || !declaredType.IsValueType)
        {
            list.Add(new BrushModeOption(BrushEditorMode.Null, "Null"));
        }

        if (declaredType.IsAssignableFrom(typeof(SolidColorBrush)))
        {
            list.Add(new BrushModeOption(BrushEditorMode.Solid, "Solid"));
        }

        if (declaredType.IsAssignableFrom(typeof(LinearGradientBrush)))
        {
            list.Add(new BrushModeOption(BrushEditorMode.Linear, "Linear"));
        }

        if (declaredType.IsAssignableFrom(typeof(RadialGradientBrush)))
        {
            list.Add(new BrushModeOption(BrushEditorMode.Radial, "Radial"));
        }

        if (declaredType.IsAssignableFrom(typeof(ConicGradientBrush)))
        {
            list.Add(new BrushModeOption(BrushEditorMode.Conic, "Conic"));
        }

        if (includeCustom)
        {
            list.Add(new BrushModeOption(BrushEditorMode.Custom, "Custom"));
        }

        return list;
    }
}
