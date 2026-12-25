using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;

namespace OpenDevTools.Avalonia.Views.Elements.Properties.Editors.Flyouts;

internal enum EffectEditorMode
{
    None,
    Blur,
    DropShadow,
    Custom,
}

internal sealed record EffectModeOption(EffectEditorMode Mode, string Label);

internal sealed class EffectEditorViewModel : ObservableObject
{
    public PropertyEditSession Session { get; }

    public IReadOnlyList<EffectModeOption> ModeOptions { get; }

    public EffectModeOption? SelectedModeOption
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

    public EffectEditorMode SelectedMode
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

    public bool IsNoneMode => SelectedMode == EffectEditorMode.None;

    public bool IsBlurMode => SelectedMode == EffectEditorMode.Blur;

    public bool IsDropShadowMode => SelectedMode == EffectEditorMode.DropShadow;

    public bool IsCustomMode => SelectedMode == EffectEditorMode.Custom;

    // Blur
    public double Radius
    {
        get;
        set
        {
            var clamped = Math.Max(0.0, value);
            if (Math.Abs(field - clamped) < 0.0001)
            {
                return;
            }

            field = clamped;
            RaisePropertyChanged();
            RaisePropertyChanged(nameof(RadiusText));
            if (!_isSyncing)
            {
                CommitBlur();
            }
        }
    } = 5.0;

    public string RadiusText => Radius.ToString("0.###", CultureInfo.InvariantCulture);

    // DropShadow
    public double OffsetX
    {
        get;
        set
        {
            if (Math.Abs(field - value) < 0.0001)
            {
                return;
            }

            field = value;
            RaisePropertyChanged();
            RaisePropertyChanged(nameof(OffsetXText));
            if (!_isSyncing)
            {
                CommitDropShadow();
            }
        }
    } = 4.0;

    public string OffsetXText => OffsetX.ToString("0.###", CultureInfo.InvariantCulture);

    public double OffsetY
    {
        get;
        set
        {
            if (Math.Abs(field - value) < 0.0001)
            {
                return;
            }

            field = value;
            RaisePropertyChanged();
            RaisePropertyChanged(nameof(OffsetYText));
            if (!_isSyncing)
            {
                CommitDropShadow();
            }
        }
    } = 4.0;

    public string OffsetYText => OffsetY.ToString("0.###", CultureInfo.InvariantCulture);

    public double BlurRadius
    {
        get;
        set
        {
            var clamped = Math.Max(0.0, value);
            if (Math.Abs(field - clamped) < 0.0001)
            {
                return;
            }

            field = clamped;
            RaisePropertyChanged();
            RaisePropertyChanged(nameof(BlurRadiusText));
            if (!_isSyncing)
            {
                CommitDropShadow();
            }
        }
    } = 8.0;

    public string BlurRadiusText => BlurRadius.ToString("0.###", CultureInfo.InvariantCulture);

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
                CommitDropShadow();
            }
        }
    } = 0.6;

    public string OpacityText => Opacity.ToString("0.##", CultureInfo.InvariantCulture);

    private bool _syncingColorPicker;

    public Color ShadowColor
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(ShadowColorBrush));
                RaisePropertyChanged(nameof(ShadowColorHex));
                if (!_syncingColorPicker && ColorPicker is { } picker)
                {
                    picker.SetColorFromExternal(value);
                }

                if (!_isSyncing)
                {
                    CommitDropShadow();
                }
            }
        }
    } = Colors.Black;

    public bool IsColorPickerExpanded
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && value && ColorPicker is null)
            {
                var picker = new DevColorPickerViewModel(ShadowColor, showFooter: false);
                picker.UserColorChanged += color =>
                {
                    _syncingColorPicker = true;
                    try
                    {
                        ShadowColor = color;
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

    public IBrush ShadowColorBrush => new SolidColorBrush(ShadowColor);

    public string ShadowColorHex => DevColorPickerViewModel.FormatHex(ShadowColor);

    public string CustomTypeName
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    public RelayCommand DrillInCommand { get; }

    private bool _isSyncing;
    private IEffect? _customOriginalEffect;

    public EffectEditorViewModel(PropertyEditorContext context)
    {
        Session = new PropertyEditSession(context);
        Session.Reverted += (_, _) => LoadFromEffect(Session.OriginalValue as IEffect);

        var initial = context.Entry.Value as IEffect;
        var initialMode = DetectMode(initial);
        if (initialMode == EffectEditorMode.Custom)
        {
            _customOriginalEffect = initial;
        }

        ModeOptions = BuildModeOptions(context.Entry.DeclaredType, initialMode == EffectEditorMode.Custom);
        DrillInCommand = new RelayCommand(() => context.OpenDrillIn(), () => context.Entry.CanDrillIn);
        ToggleColorPickerCommand = new RelayCommand(() => IsColorPickerExpanded = !IsColorPickerExpanded);

        LoadFromEffect(initial);
    }

    public static EffectEditorMode DetectMode(IEffect? effect)
    {
        return effect switch
        {
            null => EffectEditorMode.None,
            DropShadowDirectionEffect => EffectEditorMode.Custom,
            IBlurEffect => EffectEditorMode.Blur,
            IDropShadowEffect => EffectEditorMode.DropShadow,
            _ => EffectEditorMode.Custom,
        };
    }

    public static string FormatSummary(object? value)
    {
        return value switch
        {
            null => "(null)",
            DropShadowDirectionEffect dsd => $"DropShadowDir({dsd.Direction:0.#}°, {dsd.ShadowDepth:0.#})",
            IBlurEffect blur => $"Blur({blur.Radius:0.##})",
            IDropShadowEffect ds => $"DropShadow({ds.OffsetX:0.##}, {ds.OffsetY:0.##}, blur {ds.BlurRadius:0.##})",
            _ => value.GetType().Name,
        };
    }

    public bool ApplyNumeric(string? text, Action<EffectEditorViewModel, double> setter, string textPropertyName)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            !double.IsFinite(parsed))
        {
            RaisePropertyChanged(textPropertyName);
            return false;
        }

        setter(this, parsed);
        return true;
    }

    public bool ApplyHexColor(string? text)
    {
        if (!DevColorPickerViewModel.TryParseColor(text, out var parsed))
        {
            RaisePropertyChanged(nameof(ShadowColorHex));
            return false;
        }

        ShadowColor = parsed;
        return true;
    }

    private void LoadFromEffect(IEffect? effect)
    {
        _isSyncing = true;
        try
        {
            var detectedMode = DetectMode(effect);
            SelectedMode = detectedMode;
            SelectedModeOption = ModeOptions.FirstOrDefault(o => o.Mode == detectedMode) ?? ModeOptions.FirstOrDefault();
            switch (effect)
            {
                case DropShadowDirectionEffect dsd:
                    _customOriginalEffect = dsd;
                    CustomTypeName = dsd.GetType().Name;
                    break;
                case IBlurEffect blur:
                    Radius = blur.Radius;
                    break;
                case IDropShadowEffect ds:
                    OffsetX = ds.OffsetX;
                    OffsetY = ds.OffsetY;
                    BlurRadius = ds.BlurRadius;
                    Opacity = ds.Opacity;
                    ShadowColor = ds.Color;
                    break;
                case not null:
                    _customOriginalEffect = effect;
                    CustomTypeName = effect.GetType().Name;
                    break;
            }
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void ApplyModeSwitch(EffectEditorMode mode)
    {
        switch (mode)
        {
            case EffectEditorMode.None:
                Session.Commit(null);
                break;
            case EffectEditorMode.Blur:
                CommitBlur();
                break;
            case EffectEditorMode.DropShadow:
                CommitDropShadow();
                break;
            case EffectEditorMode.Custom when _customOriginalEffect is not null:
                Session.Commit(_customOriginalEffect);
                break;
        }
    }

    private void CommitBlur()
    {
        Session.Commit(new BlurEffect { Radius = Radius });
    }

    private void CommitDropShadow()
    {
        Session.Commit(new DropShadowEffect
        {
            OffsetX = OffsetX,
            OffsetY = OffsetY,
            BlurRadius = BlurRadius,
            Opacity = Opacity,
            Color = ShadowColor,
        });
    }

    private void RaiseModeVisibility()
    {
        RaisePropertyChanged(nameof(IsNoneMode));
        RaisePropertyChanged(nameof(IsBlurMode));
        RaisePropertyChanged(nameof(IsDropShadowMode));
        RaisePropertyChanged(nameof(IsCustomMode));
    }

    private static List<EffectModeOption> BuildModeOptions(Type declaredType, bool includeCustom)
    {
        var list = new List<EffectModeOption>();
        if (!declaredType.IsValueType || Nullable.GetUnderlyingType(declaredType) is not null)
        {
            list.Add(new EffectModeOption(EffectEditorMode.None, "None"));
        }

        if (declaredType.IsAssignableFrom(typeof(BlurEffect))) list.Add(new EffectModeOption(EffectEditorMode.Blur, "Blur"));
        if (declaredType.IsAssignableFrom(typeof(DropShadowEffect))) list.Add(new EffectModeOption(EffectEditorMode.DropShadow, "DropShadow"));
        if (includeCustom) list.Add(new EffectModeOption(EffectEditorMode.Custom, "Custom"));
        return list;
    }
}
