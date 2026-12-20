using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Inspection.Properties;

namespace OpenDevTools.Avalonia.Views.Elements.Properties.Editors.Flyouts;

internal enum TransformEditorMode
{
    None,
    Translate,
    Rotate,
    Scale,
    Skew,
    Matrix,
    Group,
    Custom,
}

internal sealed record TransformModeOption(TransformEditorMode Mode, string Label);

internal sealed class TransformGroupChildViewModel(int index, Transform transform, Action<Transform> onRemove)
{
    public Transform Transform { get; } = transform;

    public string Summary { get; } = $"{index}: {TransformEditorViewModel.FormatTransformSummary(transform)}";

    public RelayCommand RemoveCommand { get; } = new(() => onRemove(transform));
}

internal sealed class TransformEditorViewModel : ObservableObject
{
    public PropertyEditSession Session { get; }

    public IReadOnlyList<TransformModeOption> ModeOptions { get; }

    public TransformModeOption? SelectedModeOption
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && value is not null)
            {
                RaiseModeVisibility();
                if (!_isSyncing)
                {
                    ApplyModeSwitch(value.Mode);
                }
            }
        }
    }

    public TransformEditorMode SelectedMode => SelectedModeOption?.Mode ?? TransformEditorMode.None;

    public bool IsNoneMode => SelectedMode == TransformEditorMode.None;

    public bool IsTranslateMode => SelectedMode == TransformEditorMode.Translate;

    public bool IsRotateMode => SelectedMode == TransformEditorMode.Rotate;

    public bool IsScaleMode => SelectedMode == TransformEditorMode.Scale;

    public bool IsSkewMode => SelectedMode == TransformEditorMode.Skew;

    public bool IsMatrixMode => SelectedMode == TransformEditorMode.Matrix;

    public bool IsGroupMode => SelectedMode == TransformEditorMode.Group;

    public bool IsCustomMode => SelectedMode == TransformEditorMode.Custom;

    // Translate
    public double TranslateX
    {
        get;
        set { if (SetDouble(ref field, value, nameof(TranslateXText))) CommitTranslate(); }
    }

    public string TranslateXText => TranslateX.ToString("0.###", CultureInfo.InvariantCulture);

    public double TranslateY
    {
        get;
        set { if (SetDouble(ref field, value, nameof(TranslateYText))) CommitTranslate(); }
    }

    public string TranslateYText => TranslateY.ToString("0.###", CultureInfo.InvariantCulture);

    // Rotate
    public double Angle
    {
        get;
        set { if (SetDouble(ref field, value, nameof(AngleText))) CommitRotate(); }
    }

    public string AngleText => Angle.ToString("0.###", CultureInfo.InvariantCulture);

    public double CenterX
    {
        get;
        set { if (SetDouble(ref field, value, nameof(CenterXText))) CommitRotate(); }
    }

    public string CenterXText => CenterX.ToString("0.###", CultureInfo.InvariantCulture);

    public double CenterY
    {
        get;
        set { if (SetDouble(ref field, value, nameof(CenterYText))) CommitRotate(); }
    }

    public string CenterYText => CenterY.ToString("0.###", CultureInfo.InvariantCulture);

    // Scale
    public bool IsUniformScale
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    public double ScaleX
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
            RaisePropertyChanged(nameof(ScaleXText));
            if (!_isSyncing)
            {
                if (IsUniformScale)
                {
                    _isSyncing = true;
                    try
                    {
                        ScaleY = value;
                    }
                    finally
                    {
                        _isSyncing = false;
                    }
                }

                CommitScale();
            }
        }
    } = 1.0;

    public string ScaleXText => ScaleX.ToString("0.###", CultureInfo.InvariantCulture);

    public double ScaleY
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
            RaisePropertyChanged(nameof(ScaleYText));
            if (!_isSyncing)
            {
                if (IsUniformScale)
                {
                    _isSyncing = true;
                    try
                    {
                        ScaleX = value;
                    }
                    finally
                    {
                        _isSyncing = false;
                    }
                }

                CommitScale();
            }
        }
    } = 1.0;

    public string ScaleYText => ScaleY.ToString("0.###", CultureInfo.InvariantCulture);

    // Skew
    public double SkewAngleX
    {
        get;
        set { if (SetDouble(ref field, Math.Clamp(value, -89, 89), nameof(SkewAngleXText))) CommitSkew(); }
    }

    public string SkewAngleXText => SkewAngleX.ToString("0.###", CultureInfo.InvariantCulture);

    public double SkewAngleY
    {
        get;
        set { if (SetDouble(ref field, Math.Clamp(value, -89, 89), nameof(SkewAngleYText))) CommitSkew(); }
    }

    public string SkewAngleYText => SkewAngleY.ToString("0.###", CultureInfo.InvariantCulture);

    // Matrix
    public string MatrixText
    {
        get;
        private set => SetProperty(ref field, value);
    } = Matrix.Identity.ToString();

    // Custom
    public string CustomTypeName
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    public string CustomSummary
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    public ObservableCollection<TransformGroupChildViewModel> GroupChildren { get; } = [];

    public RelayCommand ResetTranslateCommand { get; }

    public RelayCommand<string> SetAnglePresetCommand { get; }

    public RelayCommand ResetScaleCommand { get; }

    public RelayCommand ResetSkewCommand { get; }

    public RelayCommand IdentityMatrixCommand { get; }

    public RelayCommand<string> AddGroupChildCommand { get; }

    public RelayCommand DrillInCommand { get; }

    private bool _isSyncing;
    private ITransform? _customOriginalTransform;
    private TransformGroup _currentGroup = new();

    public TransformEditorViewModel(PropertyEditorContext context)
    {
        Session = new PropertyEditSession(context);
        Session.Reverted += (_, _) => LoadFromTransform(Session.OriginalValue as ITransform);

        var initial = context.Entry.Value as ITransform;
        var initialMode = DetectMode(initial);
        if (initialMode == TransformEditorMode.Custom)
        {
            _customOriginalTransform = initial;
        }

        ModeOptions = BuildModeOptions(context.Entry.DeclaredType, initialMode == TransformEditorMode.Custom);

        ResetTranslateCommand = new RelayCommand(() =>
        {
            RunBatch(() =>
            {
                TranslateX = 0;
                TranslateY = 0;
            });
            CommitTranslate();
        });

        SetAnglePresetCommand = new RelayCommand<string>(raw =>
        {
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var angle))
            {
                Angle = angle;
            }
        });

        ResetScaleCommand = new RelayCommand(() =>
        {
            RunBatch(() =>
            {
                ScaleX = 1;
                ScaleY = 1;
            });
            CommitScale();
        });

        ResetSkewCommand = new RelayCommand(() =>
        {
            RunBatch(() =>
            {
                SkewAngleX = 0;
                SkewAngleY = 0;
            });
            CommitSkew();
        });

        IdentityMatrixCommand = new RelayCommand(() =>
        {
            MatrixText = Matrix.Identity.ToString();
            Session.Commit(new MatrixTransform(Matrix.Identity));
        });

        AddGroupChildCommand = new RelayCommand<string>(kind =>
        {
            Transform? child = kind switch
            {
                "Translate" => new TranslateTransform(),
                "Rotate" => new RotateTransform(),
                "Scale" => new ScaleTransform(1, 1),
                "Skew" => new SkewTransform(),
                _ => null,
            };
            if (child is null)
            {
                return;
            }

            var nextGroup = CloneTransformGroup(_currentGroup);
            nextGroup.Children.Add(child);
            _currentGroup = nextGroup;
            SyncGroupChildren();
            Session.Commit(_currentGroup);
        });

        DrillInCommand = new RelayCommand(() => context.OpenDrillIn(), () => context.Entry.CanDrillIn);

        LoadFromTransform(initial);
    }

    public static TransformEditorMode DetectMode(ITransform? value)
    {
        return value switch
        {
            null => TransformEditorMode.None,
            TranslateTransform => TransformEditorMode.Translate,
            RotateTransform => TransformEditorMode.Rotate,
            ScaleTransform => TransformEditorMode.Scale,
            SkewTransform => TransformEditorMode.Skew,
            MatrixTransform => TransformEditorMode.Matrix,
            TransformGroup => TransformEditorMode.Group,
            _ => TransformEditorMode.Custom,
        };
    }

    public static string FormatTransformSummary(object? value)
    {
        return value switch
        {
            null => "(null)",
            TranslateTransform t => $"Translate({t.X:0.#}, {t.Y:0.#})",
            RotateTransform r => $"Rotate({r.Angle:0.#}°)",
            ScaleTransform s => $"Scale({s.ScaleX:0.##}, {s.ScaleY:0.##})",
            SkewTransform sk => $"Skew({sk.AngleX:0.#}°, {sk.AngleY:0.#}°)",
            MatrixTransform m => $"Matrix({m.Matrix.M11:0.##}, {m.Matrix.M12:0.##}, ...)",
            TransformGroup g => $"Group ({g.Children.Count})",
            _ => value.GetType().Name,
        };
    }

    public bool ApplyNumeric(string? text, Action<TransformEditorViewModel, double> setter, string propertyName)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            !double.IsFinite(parsed))
        {
            RaisePropertyChanged(propertyName);
            return false;
        }

        setter(this, parsed);
        return true;
    }

    public bool ApplyMatrixText(string? text)
    {
        try
        {
            var mat = Matrix.Parse(text ?? string.Empty);
            MatrixText = mat.ToString();
            Session.Commit(new MatrixTransform(mat));
            return true;
        }
        catch
        {
            RaisePropertyChanged(nameof(MatrixText));
            return false;
        }
    }

    private void LoadFromTransform(ITransform? value)
    {
        _isSyncing = true;
        try
        {
            var mode = DetectMode(value);
            SelectedModeOption = ModeOptions.FirstOrDefault(o => o.Mode == mode) ?? ModeOptions.FirstOrDefault();

            switch (value)
            {
                case TranslateTransform tx:
                    TranslateX = tx.X;
                    TranslateY = tx.Y;
                    break;

                case RotateTransform rot:
                    Angle = rot.Angle;
                    CenterX = rot.CenterX;
                    CenterY = rot.CenterY;
                    break;

                case ScaleTransform sc:
                    ScaleX = sc.ScaleX;
                    ScaleY = sc.ScaleY;
                    IsUniformScale = Math.Abs(sc.ScaleX - sc.ScaleY) < 0.001;
                    break;

                case SkewTransform sk:
                    SkewAngleX = sk.AngleX;
                    SkewAngleY = sk.AngleY;
                    break;

                case MatrixTransform mat:
                    MatrixText = mat.Matrix.ToString();
                    break;

                case TransformGroup group:
                    _currentGroup = CloneTransformGroup(group);
                    SyncGroupChildren();
                    break;

                case not null:
                    _customOriginalTransform = value;
                    CustomTypeName = value.GetType().Name;
                    CustomSummary = value.ToString() ?? value.GetType().Name;
                    break;
            }
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void ApplyModeSwitch(TransformEditorMode mode)
    {
        switch (mode)
        {
            case TransformEditorMode.None:
                Session.Commit(null);
                break;
            case TransformEditorMode.Translate:
                CommitTranslate();
                break;
            case TransformEditorMode.Rotate:
                CommitRotate();
                break;
            case TransformEditorMode.Scale:
                CommitScale();
                break;
            case TransformEditorMode.Skew:
                CommitSkew();
                break;
            case TransformEditorMode.Matrix:
                Session.Commit(new MatrixTransform(ParseMatrixOrIdentity(MatrixText)));
                break;
            case TransformEditorMode.Group:
                _currentGroup = CloneTransformGroup(_currentGroup);
                SyncGroupChildren();
                Session.Commit(_currentGroup);
                break;
            case TransformEditorMode.Custom when _customOriginalTransform is not null:
                Session.Commit(_customOriginalTransform);
                break;
        }
    }

    private void CommitTranslate() => Session.Commit(new TranslateTransform(TranslateX, TranslateY));

    private void CommitRotate() => Session.Commit(new RotateTransform(Angle, CenterX, CenterY));

    private void CommitScale() => Session.Commit(new ScaleTransform(ScaleX, ScaleY));

    private void CommitSkew() => Session.Commit(new SkewTransform(SkewAngleX, SkewAngleY));

    private void SyncGroupChildren()
    {
        GroupChildren.Clear();
        for (var i = 0; i < _currentGroup.Children.Count; i++)
        {
            var child = _currentGroup.Children[i];
            GroupChildren.Add(new TransformGroupChildViewModel(i, child, target =>
            {
                var nextGroup = CloneTransformGroup(_currentGroup);
                nextGroup.Children.Remove(target);
                _currentGroup = nextGroup;
                SyncGroupChildren();
                Session.Commit(_currentGroup);
            }));
        }
    }

    private static TransformGroup CloneTransformGroup(TransformGroup source)
    {
        var clone = new TransformGroup();
        foreach (var child in source.Children)
        {
            clone.Children.Add(child);
        }

        return clone;
    }

    private bool SetDouble(
        ref double storage,
        double value,
        string textPropertyName,
        [CallerMemberName] string? propertyName = null)
    {
        if (Math.Abs(storage - value) < 0.0001)
        {
            return false;
        }

        storage = value;
        RaisePropertyChanged(propertyName);
        RaisePropertyChanged(textPropertyName);
        return !_isSyncing;
    }

    private void RunBatch(Action action)
    {
        var prev = _isSyncing;
        _isSyncing = true;
        try
        {
            action();
        }
        finally
        {
            _isSyncing = prev;
        }
    }

    private void RaiseModeVisibility()
    {
        RaisePropertyChanged(nameof(SelectedMode));
        RaisePropertyChanged(nameof(IsNoneMode));
        RaisePropertyChanged(nameof(IsTranslateMode));
        RaisePropertyChanged(nameof(IsRotateMode));
        RaisePropertyChanged(nameof(IsScaleMode));
        RaisePropertyChanged(nameof(IsSkewMode));
        RaisePropertyChanged(nameof(IsMatrixMode));
        RaisePropertyChanged(nameof(IsGroupMode));
        RaisePropertyChanged(nameof(IsCustomMode));
    }

    private static Matrix ParseMatrixOrIdentity(string? text)
    {
        try
        {
            return Matrix.Parse(text ?? string.Empty);
        }
        catch
        {
            return Matrix.Identity;
        }
    }

    private static List<TransformModeOption> BuildModeOptions(Type declaredType, bool includeCustom)
    {
        var list = new List<TransformModeOption>();
        if (declaredType.IsAssignableFrom(typeof(ITransform)) || declaredType.IsInterface || declaredType.IsAbstract)
        {
            list.Add(new TransformModeOption(TransformEditorMode.None, "None"));
        }

        if (declaredType.IsAssignableFrom(typeof(TranslateTransform))) list.Add(new TransformModeOption(TransformEditorMode.Translate, "Translate"));
        if (declaredType.IsAssignableFrom(typeof(RotateTransform))) list.Add(new TransformModeOption(TransformEditorMode.Rotate, "Rotate"));
        if (declaredType.IsAssignableFrom(typeof(ScaleTransform))) list.Add(new TransformModeOption(TransformEditorMode.Scale, "Scale"));
        if (declaredType.IsAssignableFrom(typeof(SkewTransform))) list.Add(new TransformModeOption(TransformEditorMode.Skew, "Skew"));
        if (declaredType.IsAssignableFrom(typeof(MatrixTransform))) list.Add(new TransformModeOption(TransformEditorMode.Matrix, "Matrix"));
        if (declaredType.IsAssignableFrom(typeof(TransformGroup))) list.Add(new TransformModeOption(TransformEditorMode.Group, "Group"));
        if (includeCustom) list.Add(new TransformModeOption(TransformEditorMode.Custom, "Custom"));
        return list;
    }
}
