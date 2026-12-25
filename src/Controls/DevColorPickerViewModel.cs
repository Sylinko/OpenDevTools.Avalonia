namespace OpenDevTools.Avalonia.Controls;

internal enum ColorInputFormat
{
    Hex,
    Rgb,
    Hsl,
}

internal sealed record ColorPresetSwatch(Color Color, string Hex, IBrush Brush);

/// <summary>
/// ViewModel for the redesigned Chrome/Figma-style <see cref="DevColorPicker"/> control.
/// Supports HSV spectrum picking, Hue/Alpha sliders, HEX/RGB/HSL editing, preset swatches,
/// one-click revert to original color, and optional null clearing.
/// </summary>
internal sealed class DevColorPickerViewModel : ObservableObject
{
    public static IBrush CheckerboardBrush { get; } = CreateCheckerboardBrush();

    public static IReadOnlyList<ColorPresetSwatch> DefaultPresets { get; } =
    [
        // Row 1: Pure neutral scale (Transparent + 7 steps White -> Black)
        CreatePreset(Colors.Transparent),
        CreatePreset(Colors.White),
        CreatePreset(Color.FromRgb(0xE2, 0xE8, 0xF0)),
        CreatePreset(Color.FromRgb(0xCB, 0xD5, 0xE1)),
        CreatePreset(Color.FromRgb(0x94, 0xA3, 0xB8)),
        CreatePreset(Color.FromRgb(0x47, 0x55, 0x69)),
        CreatePreset(Color.FromRgb(0x1E, 0x29, 0x3B)),
        CreatePreset(Colors.Black),
        // Row 2: 8 spectrum hues (Red -> Pink)
        CreatePreset(Color.FromRgb(0xEF, 0x44, 0x44)),
        CreatePreset(Color.FromRgb(0xF9, 0x73, 0x16)),
        CreatePreset(Color.FromRgb(0xEA, 0xB3, 0x08)),
        CreatePreset(Color.FromRgb(0x22, 0xC5, 0x5E)),
        CreatePreset(Color.FromRgb(0x06, 0xB6, 0xD4)),
        CreatePreset(Color.FromRgb(0x3B, 0x82, 0xF6)),
        CreatePreset(Color.FromRgb(0xA8, 0x55, 0xF7)),
        CreatePreset(Color.FromRgb(0xEC, 0x48, 0x99)),
    ];

    public Color Color
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(BaseOpaqueColor));
                RaisePropertyChanged(nameof(CurrentBrush));
                RaisePropertyChanged(nameof(HasChanged));
                RaisePropertyChanged(nameof(ShowFooter));
                RevertCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public Color OriginalColor
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(OriginalBrush));
                RaisePropertyChanged(nameof(OriginalTooltip));
                RaisePropertyChanged(nameof(HasChanged));
                RaisePropertyChanged(nameof(ShowFooter));
                RevertCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasExternalChanges
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(HasChanged));
                RaisePropertyChanged(nameof(ShowFooter));
                RevertCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasChanged => HasExternalChanges || Color != OriginalColor;

    public double Hue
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
            if (!_isSyncing)
            {
                ApplyFromHsv(notifyUser: true);
            }
        }
    }

    public double Saturation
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
            if (!_isSyncing)
            {
                ApplyFromHsv(notifyUser: true);
            }
        }
    }

    public double Value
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
            if (!_isSyncing)
            {
                ApplyFromHsv(notifyUser: true);
            }
        }
    }

    public double Alpha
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
            if (!_isSyncing)
            {
                ApplyFromHsv(notifyUser: true);
            }
        }
    }

    public Color BaseOpaqueColor => Color.FromRgb(Color.R, Color.G, Color.B);

    public IBrush CurrentBrush => new SolidColorBrush(Color);

    public IBrush OriginalBrush => new SolidColorBrush(OriginalColor);

    public DevToolTipContent OriginalTooltip => new($"Original: {FormatHex(OriginalColor)}", "Click to revert");

    public ColorInputFormat InputFormat
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(IsHexFormat));
                RaisePropertyChanged(nameof(IsChannelFormat));
                RaisePropertyChanged(nameof(Channel1Label));
                RaisePropertyChanged(nameof(Channel2Label));
                RaisePropertyChanged(nameof(Channel3Label));
                RaisePropertyChanged(nameof(AlphaChannelLabel));
                SyncTextFields();
            }
        }
    } = ColorInputFormat.Hex;

    public bool IsHexFormat => InputFormat == ColorInputFormat.Hex;

    public bool IsChannelFormat => InputFormat != ColorInputFormat.Hex;

    public string HexText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "#FFFFFFFF";

    public string Channel1Text
    {
        get;
        private set => SetProperty(ref field, value);
    } = "255";

    public string Channel2Text
    {
        get;
        private set => SetProperty(ref field, value);
    } = "255";

    public string Channel3Text
    {
        get;
        private set => SetProperty(ref field, value);
    } = "255";

    public string AlphaChannelText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "255";

    public string Channel1Label => InputFormat == ColorInputFormat.Hsl ? "H" : "R";

    public string Channel2Label => InputFormat == ColorInputFormat.Hsl ? "S" : "G";

    public string Channel3Label => InputFormat == ColorInputFormat.Hsl ? "L" : "B";

    public string AlphaChannelLabel => InputFormat == ColorInputFormat.Hsl ? "A%" : "A";

    public bool CanSetNull
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(ShowFooter));
                SetNullCommand.RaiseCanExecuteChanged();
            }
        }
    }

    private readonly bool _isFooterAllowed;

    public bool ShowFooter => _isFooterAllowed && (HasChanged || CanSetNull);

    public IReadOnlyList<ColorPresetSwatch> Presets => DefaultPresets;

    public RelayCommand<ColorPresetSwatch> SelectPresetCommand { get; }

    public RelayCommand RevertCommand { get; }

    public RelayCommand SetNullCommand { get; }

    public event Action<Color>? UserColorChanged;

    public event EventHandler? RevertRequested;

    public event EventHandler? NullRequested;

    private bool _isSyncing;

    public DevColorPickerViewModel(Color initialColor, bool canSetNull = false, bool showFooter = true)
    {
        _isFooterAllowed = showFooter;
        SelectPresetCommand = new RelayCommand<ColorPresetSwatch>(preset =>
        {
            if (preset is not null)
            {
                ApplyColor(preset.Color, preserveHue: false, notifyUser: true);
            }
        });
        RevertCommand = new RelayCommand(Revert, () => HasChanged);
        SetNullCommand = new RelayCommand(() => NullRequested?.Invoke(this, EventArgs.Empty), () => CanSetNull);

        OriginalColor = initialColor;
        CanSetNull = canSetNull;
        ApplyColor(initialColor, preserveHue: false, notifyUser: false);
    }

    public void SetColorFromExternal(Color color)
    {
        ApplyColor(color, preserveHue: true, notifyUser: false);
    }

    public void ResetOriginalColor(Color color)
    {
        OriginalColor = color;
        ApplyColor(color, preserveHue: false, notifyUser: false);
    }

    public void Revert()
    {
        ApplyColor(OriginalColor, preserveHue: false, notifyUser: RevertRequested is null);
        RevertRequested?.Invoke(this, EventArgs.Empty);
    }

    public bool ApplyHexText(string? text)
    {
        if (!TryParseColor(text, out var parsed))
        {
            SyncTextFields();
            return false;
        }

        ApplyColor(parsed, preserveHue: false, notifyUser: true);
        return true;
    }

    public bool ApplyChannelText(int channelIndex, string? text)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            !double.IsFinite(parsed))
        {
            SyncTextFields();
            return false;
        }

        if (InputFormat == ColorInputFormat.Rgb)
        {
            var r = Color.R;
            var g = Color.G;
            var b = Color.B;
            var a = Color.A;
            var byteVal = (byte)Math.Clamp(Math.Round(parsed), 0, 255);
            switch (channelIndex)
            {
                case 0: r = byteVal; break;
                case 1: g = byteVal; break;
                case 2: b = byteVal; break;
                case 3: a = byteVal; break;
                default: return false;
            }

            ApplyColor(Color.FromArgb(a, r, g, b), preserveHue: false, notifyUser: true);
            return true;
        }

        if (InputFormat == ColorInputFormat.Hsl)
        {
            RgbToHsl(Color, out var h, out var s, out var l);
            if (s <= 0.0001)
            {
                h = Hue;
            }

            var a = Color.A / 255.0;
            switch (channelIndex)
            {
                case 0: h = Math.Clamp(parsed, 0.0, 360.0); break;
                case 1: s = Math.Clamp(parsed / 100.0, 0.0, 1.0); break;
                case 2: l = Math.Clamp(parsed / 100.0, 0.0, 1.0); break;
                case 3: a = Math.Clamp(parsed / 100.0, 0.0, 1.0); break;
                default: return false;
            }

            var rgb = HslToRgb(h, s, l, (byte)Math.Round(a * 255.0));
            _isSyncing = true;
            try
            {
                // Preserve user's explicit hue when saturation/lightness hits achromatic edge.
                Hue = h;
                RgbToHsv(rgb, out _, out var sv, out var vv);
                Saturation = sv;
                Value = vv;
                Alpha = a;
                Color = rgb;
                SyncTextFields();
            }
            finally
            {
                _isSyncing = false;
            }

            UserColorChanged?.Invoke(Color);
            return true;
        }

        return false;
    }

    public static string FormatHex(Color color)
    {
        return color.A == 255
            ? $"#{color.R:X2}{color.G:X2}{color.B:X2}"
            : $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    public static bool TryParseColor(string? text, out Color color)
    {
        color = Colors.Transparent;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (Color.TryParse(trimmed, out color))
        {
            return true;
        }

        if (!trimmed.StartsWith('#') && Color.TryParse($"#{trimmed}", out color))
        {
            return true;
        }

        return false;
    }

    public static Color HsvToRgb(double hue, double saturation, double value, byte alpha = 255)
    {
        var h = ((hue % 360.0) + 360.0) % 360.0;
        var s = Math.Clamp(saturation, 0.0, 1.0);
        var v = Math.Clamp(value, 0.0, 1.0);

        var c = v * s;
        var x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
        var m = v - c;

        var (r1, g1, b1) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };

        return Color.FromArgb(
            alpha,
            (byte)Math.Clamp(Math.Round((r1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((g1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((b1 + m) * 255.0), 0, 255));
    }

    public static void RgbToHsv(Color color, out double hue, out double saturation, out double value)
    {
        var r = color.R / 255.0;
        var g = color.G / 255.0;
        var b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        value = max;
        saturation = max <= 0.000001 ? 0.0 : delta / max;

        if (delta <= 0.000001)
        {
            hue = 0.0;
            return;
        }

        if (Math.Abs(max - r) < 0.000001)
        {
            hue = 60.0 * (((g - b) / delta) % 6.0);
        }
        else if (Math.Abs(max - g) < 0.000001)
        {
            hue = 60.0 * ((b - r) / delta + 2.0);
        }
        else
        {
            hue = 60.0 * ((r - g) / delta + 4.0);
        }

        if (hue < 0.0)
        {
            hue += 360.0;
        }
    }

    public static Color HslToRgb(double hue, double saturation, double lightness, byte alpha = 255)
    {
        var h = ((hue % 360.0) + 360.0) % 360.0;
        var s = Math.Clamp(saturation, 0.0, 1.0);
        var l = Math.Clamp(lightness, 0.0, 1.0);

        var c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
        var x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
        var m = l - c * 0.5;

        var (r1, g1, b1) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };

        return Color.FromArgb(
            alpha,
            (byte)Math.Clamp(Math.Round((r1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((g1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((b1 + m) * 255.0), 0, 255));
    }

    public static void RgbToHsl(Color color, out double hue, out double saturation, out double lightness)
    {
        var r = color.R / 255.0;
        var g = color.G / 255.0;
        var b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        lightness = (max + min) * 0.5;
        if (delta <= 0.000001)
        {
            hue = 0.0;
            saturation = 0.0;
            return;
        }

        saturation = delta / (1.0 - Math.Abs(2.0 * lightness - 1.0));
        if (Math.Abs(max - r) < 0.000001)
        {
            hue = 60.0 * (((g - b) / delta) % 6.0);
        }
        else if (Math.Abs(max - g) < 0.000001)
        {
            hue = 60.0 * ((b - r) / delta + 2.0);
        }
        else
        {
            hue = 60.0 * ((r - g) / delta + 4.0);
        }

        if (hue < 0.0)
        {
            hue += 360.0;
        }
    }

    private void ApplyFromHsv(bool notifyUser)
    {
        var alphaByte = (byte)Math.Clamp(Math.Round(Alpha * 255.0), 0, 255);
        var next = HsvToRgb(Hue, Saturation, Value, alphaByte);
        Color = next;
        SyncTextFields();

        if (notifyUser)
        {
            UserColorChanged?.Invoke(next);
        }
    }

    private void ApplyColor(Color color, bool preserveHue, bool notifyUser)
    {
        _isSyncing = true;
        try
        {
            RgbToHsv(color, out var h, out var s, out var v);
            // Keep existing hue when picking black/white/gray so the spectrum canvas does not snap to red.
            if (s > 0.0001 && v > 0.0001)
            {
                Hue = h;
            }
            else if (!preserveHue && s > 0.0001)
            {
                Hue = h;
            }

            Saturation = s;
            Value = v;
            Alpha = color.A / 255.0;
            Color = color;
            SyncTextFields();
        }
        finally
        {
            _isSyncing = false;
        }

        if (notifyUser)
        {
            UserColorChanged?.Invoke(color);
        }
    }

    private void SyncTextFields()
    {
        HexText = FormatHex(Color);

        if (InputFormat == ColorInputFormat.Hsl)
        {
            RgbToHsl(Color, out var h, out var s, out var l);
            var effectiveH = s <= 0.0001 ? Hue : h;
            Channel1Text = Math.Round(effectiveH).ToString(CultureInfo.InvariantCulture);
            Channel2Text = Math.Round(s * 100.0).ToString(CultureInfo.InvariantCulture);
            Channel3Text = Math.Round(l * 100.0).ToString(CultureInfo.InvariantCulture);
            AlphaChannelText = Math.Round(Color.A / 255.0 * 100.0).ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            Channel1Text = Color.R.ToString(CultureInfo.InvariantCulture);
            Channel2Text = Color.G.ToString(CultureInfo.InvariantCulture);
            Channel3Text = Color.B.ToString(CultureInfo.InvariantCulture);
            AlphaChannelText = Color.A.ToString(CultureInfo.InvariantCulture);
        }
    }

    private static ColorPresetSwatch CreatePreset(Color color)
    {
        return new ColorPresetSwatch(color, FormatHex(color), new SolidColorBrush(color));
    }

    private static IBrush CreateCheckerboardBrush()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing
        {
            Brush = new SolidColorBrush(Color.FromRgb(220, 224, 230)),
            Geometry = new RectangleGeometry(new Rect(0, 0, 8, 8)),
        });
        group.Children.Add(new GeometryDrawing
        {
            Brush = new SolidColorBrush(Color.FromRgb(176, 182, 190)),
            Geometry = Geometry.Parse("M 0 0 L 4 0 L 4 4 L 0 4 Z M 4 4 L 8 4 L 8 8 L 4 8 Z"),
        });

        return new DrawingBrush(group)
        {
            DestinationRect = new RelativeRect(0, 0, 8, 8, RelativeUnit.Absolute),
            SourceRect = new RelativeRect(0, 0, 8, 8, RelativeUnit.Absolute),
            TileMode = TileMode.Tile,
        };
    }
}
