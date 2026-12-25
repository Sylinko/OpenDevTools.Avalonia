using System.Collections.ObjectModel;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;

namespace OpenDevTools.Avalonia.Views.Elements.Properties.Editors.Flyouts;

internal sealed class BoxShadowItemViewModel : ObservableObject
{
    private readonly Action _onChanged;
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

                _onChanged();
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

    public IBrush SwatchBrush => new SolidColorBrush(Color);

    public string HexText => DevColorPickerViewModel.FormatHex(Color);

    public double OffsetX
    {
        get;
        set { if (SetDouble(ref field, value, nameof(OffsetXText))) _onChanged(); }
    }

    public string OffsetXText => OffsetX.ToString("0.##", CultureInfo.InvariantCulture);

    public double OffsetY
    {
        get;
        set { if (SetDouble(ref field, value, nameof(OffsetYText))) _onChanged(); }
    }

    public string OffsetYText => OffsetY.ToString("0.##", CultureInfo.InvariantCulture);

    public double Blur
    {
        get;
        set { if (SetDouble(ref field, Math.Max(0.0, value), nameof(BlurText))) _onChanged(); }
    }

    public string BlurText => Blur.ToString("0.##", CultureInfo.InvariantCulture);

    public double Spread
    {
        get;
        set { if (SetDouble(ref field, value, nameof(SpreadText))) _onChanged(); }
    }

    public string SpreadText => Spread.ToString("0.##", CultureInfo.InvariantCulture);

    public bool IsInset
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                _onChanged();
            }
        }
    }

    public RelayCommand RemoveCommand { get; }

    public BoxShadowItemViewModel(
        BoxShadow shadow,
        Action onChanged,
        Action<BoxShadowItemViewModel> onRemove,
        Action<BoxShadowItemViewModel>? onToggleColorPicker = null)
    {
        _onChanged = static () => { };

        Color = shadow.Color;
        OffsetX = shadow.OffsetX;
        OffsetY = shadow.OffsetY;
        Blur = shadow.Blur;
        Spread = shadow.Spread;
        IsInset = shadow.IsInset;

        _onChanged = onChanged;
        RemoveCommand = new RelayCommand(() => onRemove(this));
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

    public BoxShadow ToBoxShadow() => new()
    {
        OffsetX = OffsetX,
        OffsetY = OffsetY,
        Blur = Blur,
        Spread = Spread,
        Color = Color,
        IsInset = IsInset,
    };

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

    public bool ApplyNumeric(string? text, Action<double> setter, string textPropertyName)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            !double.IsFinite(parsed))
        {
            RaisePropertyChanged(textPropertyName);
            return false;
        }

        setter(parsed);
        return true;
    }

    private bool SetDouble(ref double storage, double value, string textPropertyName)
    {
        if (Math.Abs(storage - value) < 0.0001)
        {
            return false;
        }

        storage = value;
        RaisePropertyChanged(textPropertyName);
        return true;
    }
}

internal sealed class BoxShadowsEditorViewModel : ObservableObject
{
    public PropertyEditSession Session { get; }

    public ObservableCollection<BoxShadowItemViewModel> Items { get; } = [];

    public BoxShadows CurrentShadows
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public RelayCommand AddShadowCommand { get; }

    public RelayCommand ClearCommand { get; }

    public BoxShadowsEditorViewModel(PropertyEditorContext context)
    {
        Session = new PropertyEditSession(context);
        Session.Reverted += (_, _) => Load(Session.OriginalValue is BoxShadows bs ? bs : default);

        AddShadowCommand = new RelayCommand(() =>
        {
            Items.Add(CreateItem(new BoxShadow
            {
                OffsetX = 0,
                OffsetY = 4,
                Blur = 10,
                Spread = 0,
                Color = Color.FromArgb(80, 0, 0, 0),
            }));
            CommitItems();
        });

        ClearCommand = new RelayCommand(() =>
        {
            Items.Clear();
            CommitItems();
        });

        Load(context.Entry.Value is BoxShadows init ? init : default);
    }

    public static string FormatSummary(object? value)
    {
        if (value is not BoxShadows bs || bs.Count == 0)
        {
            return "(none)";
        }

        return bs.Count == 1 ? bs[0].ToString() : $"{bs.Count} shadows";
    }

    private void Load(BoxShadows shadows)
    {
        Items.Clear();
        foreach (var shadow in shadows)
        {
            Items.Add(CreateItem(shadow));
        }

        CurrentShadows = shadows;
    }

    private BoxShadowItemViewModel CreateItem(BoxShadow shadow)
    {
        return new BoxShadowItemViewModel(
            shadow,
            CommitItems,
            item =>
            {
                Items.Remove(item);
                CommitItems();
            },
            ToggleColorPicker);
    }

    private void ToggleColorPicker(BoxShadowItemViewModel target)
    {
        var next = !target.IsColorPickerExpanded;
        if (next)
        {
            foreach (var item in Items)
            {
                if (!ReferenceEquals(item, target))
                {
                    item.IsColorPickerExpanded = false;
                }
            }
        }

        target.IsColorPickerExpanded = next;
    }

    private void CommitItems()
    {
        var result = Items.Count == 0
            ? default
            : Items.Count == 1
                ? new BoxShadows(Items[0].ToBoxShadow())
                : new BoxShadows(Items[0].ToBoxShadow(), Items.Skip(1).Select(i => i.ToBoxShadow()).ToArray());
        CurrentShadows = result;
        Session.Commit(result);
    }
}
