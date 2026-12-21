using System.Globalization;
using Avalonia.Animation.Easings;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Inspection.Properties;

namespace OpenDevTools.Avalonia.Views.Elements.Properties.Editors.Flyouts;

internal sealed record EasingPresetOption(string Label, Func<IEasing?> Factory, bool IsCustom = false);

internal sealed class EasingEditorViewModel : ObservableObject
{
    private static readonly IReadOnlyList<EasingPresetOption> StandardPresets =
    [
        new("(null)", static () => null),
        new("LinearEasing", static () => new LinearEasing()),
        new("QuadraticEaseIn", static () => new QuadraticEaseIn()),
        new("QuadraticEaseOut", static () => new QuadraticEaseOut()),
        new("QuadraticEaseInOut", static () => new QuadraticEaseInOut()),
        new("CubicEaseIn", static () => new CubicEaseIn()),
        new("CubicEaseOut", static () => new CubicEaseOut()),
        new("CubicEaseInOut", static () => new CubicEaseInOut()),
        new("QuarticEaseInOut", static () => new QuarticEaseInOut()),
        new("SineEaseInOut", static () => new SineEaseInOut()),
        new("ExponentialEaseInOut", static () => new ExponentialEaseInOut()),
        new("CircularEaseInOut", static () => new CircularEaseInOut()),
        new("BackEaseIn", static () => new BackEaseIn()),
        new("BackEaseOut", static () => new BackEaseOut()),
        new("BackEaseInOut", static () => new BackEaseInOut()),
        new("BounceEaseOut", static () => new BounceEaseOut()),
        new("BounceEaseInOut", static () => new BounceEaseInOut()),
        new("ElasticEaseOut", static () => new ElasticEaseOut()),
        new("SplineEasing", CreateDefaultSpline),
        new("SpringEasing", CreateDefaultSpring),
    ];

    public PropertyEditSession Session { get; }

    public IReadOnlyList<EasingPresetOption> Presets { get; }

    public EasingPresetOption? SelectedPreset
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && value is not null && !_isSyncing)
            {
                var next = value.Factory();
                var (ok, _) = Session.Commit(next);
                if (ok)
                {
                    LoadEasing(next, selectPreset: false);
                }
            }
        }
    }

    public IEasing? CurrentEasing
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(IsSplineMode));
                RaisePropertyChanged(nameof(IsSpringMode));
                RaisePropertyChanged(nameof(IsCustomMode));
                BumpRevision();
            }
        }
    }

    public int CurveRevision
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool IsSplineMode => CurrentEasing is SplineEasing;

    public bool IsSpringMode => CurrentEasing is SpringEasing;

    public bool IsCustomMode => CurrentEasing is not null && SelectedPreset?.IsCustom == true;

    public string CustomTypeName
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    // SplineEasing parameters
    public double X1
    {
        get;
        set { if (SetParam(ref field, Math.Clamp(value, 0, 1), nameof(X1), nameof(X1Text))) CommitSpline(); }
    } = 0.25;

    public string X1Text => X1.ToString("0.###", CultureInfo.InvariantCulture);

    public double Y1
    {
        get;
        set { if (SetParam(ref field, value, nameof(Y1), nameof(Y1Text))) CommitSpline(); }
    } = 0.1;

    public string Y1Text => Y1.ToString("0.###", CultureInfo.InvariantCulture);

    public double X2
    {
        get;
        set { if (SetParam(ref field, Math.Clamp(value, 0, 1), nameof(X2), nameof(X2Text))) CommitSpline(); }
    } = 0.25;

    public string X2Text => X2.ToString("0.###", CultureInfo.InvariantCulture);

    public double Y2
    {
        get;
        set { if (SetParam(ref field, value, nameof(Y2), nameof(Y2Text))) CommitSpline(); }
    } = 1.0;

    public string Y2Text => Y2.ToString("0.###", CultureInfo.InvariantCulture);

    // SpringEasing parameters
    public double Mass
    {
        get;
        set { if (SetParam(ref field, Math.Max(0.1, value), nameof(Mass), nameof(MassText))) CommitSpring(); }
    } = 1.0;

    public string MassText => Mass.ToString("0.###", CultureInfo.InvariantCulture);

    public double Stiffness
    {
        get;
        set { if (SetParam(ref field, Math.Max(1.0, value), nameof(Stiffness), nameof(StiffnessText))) CommitSpring(); }
    } = 200.0;

    public string StiffnessText => Stiffness.ToString("0.###", CultureInfo.InvariantCulture);

    public double Damping
    {
        get;
        set { if (SetParam(ref field, Math.Max(0.1, value), nameof(Damping), nameof(DampingText))) CommitSpring(); }
    } = 15.0;

    public string DampingText => Damping.ToString("0.###", CultureInfo.InvariantCulture);

    public double InitialVelocity
    {
        get;
        set { if (SetParam(ref field, value, nameof(InitialVelocity), nameof(InitialVelocityText))) CommitSpring(); }
    }

    public string InitialVelocityText => InitialVelocity.ToString("0.###", CultureInfo.InvariantCulture);

    public RelayCommand<string> ApplyCssPresetCommand { get; }

    public RelayCommand DrillInCommand { get; }

    private bool _isSyncing;

    public EasingEditorViewModel(PropertyEditorContext context)
    {
        Session = new PropertyEditSession(context);
        Session.Reverted += (_, _) => LoadEasing(Session.OriginalValue as IEasing, selectPreset: true);

        var initial = context.Entry.Value as IEasing;
        var declaredType = Nullable.GetUnderlyingType(context.Entry.DeclaredType) ?? context.Entry.DeclaredType;
        var allowNull = !context.Entry.DeclaredType.IsValueType || Nullable.GetUnderlyingType(context.Entry.DeclaredType) is not null;
        var list = StandardPresets
            .Where(p =>
            {
                var sample = p.Factory();
                return sample is null ? allowNull : declaredType.IsInstanceOfType(sample);
            })
            .ToList();
        if (initial is not null)
        {
            var typeName = initial.GetType().Name;
            var hasMatch = list.Any(p => string.Equals(p.Label, typeName, StringComparison.Ordinal));
            if (!hasMatch)
            {
                var captured = initial;
                list.Insert(0, new EasingPresetOption($"Custom ({typeName})", () => captured, IsCustom: true));
            }
        }

        Presets = list;

        ApplyCssPresetCommand = new RelayCommand<string>(preset =>
        {
            switch (preset)
            {
                case "ease":
                    ApplySplineValues(0.25, 0.1, 0.25, 1.0);
                    break;
                case "ease-in-out":
                    ApplySplineValues(0.42, 0.0, 0.58, 1.0);
                    break;
                case "fast-out-slow-in":
                    ApplySplineValues(0.4, 0.0, 0.2, 1.0);
                    break;
            }
        });

        DrillInCommand = new RelayCommand(() => context.OpenDrillIn(), () => context.Entry.CanDrillIn);

        LoadEasing(initial, selectPreset: true);
    }

    public bool ApplyNumeric(string? text, Action<EasingEditorViewModel, double> setter, string textPropertyName)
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

    // Always construct SplineEasing via parameterless ctor + properties:
    // Avalonia 12's 4-arg constructor has a bug assigning Y1 = y2.
    public static SplineEasing CreateDefaultSpline() => new()
    {
        X1 = 0.25,
        Y1 = 0.1,
        X2 = 0.25,
        Y2 = 1.0,
    };

    public static SpringEasing CreateDefaultSpring() => new()
    {
        Mass = 1.0,
        Stiffness = 200.0,
        Damping = 15.0,
        InitialVelocity = 0.0,
    };

    private void LoadEasing(IEasing? easing, bool selectPreset)
    {
        _isSyncing = true;
        try
        {
            if (selectPreset)
            {
                if (easing is null)
                {
                    SelectedPreset = Presets.FirstOrDefault(p => p.Label == "(null)");
                }
                else
                {
                    var typeName = easing.GetType().Name;
                    SelectedPreset = Presets.FirstOrDefault(p => string.Equals(p.Label, typeName, StringComparison.Ordinal))
                        ?? Presets.FirstOrDefault(p => p.IsCustom)
                        ?? Presets[0];
                }
            }

            CurrentEasing = easing;
            CustomTypeName = easing?.GetType().Name ?? string.Empty;

            if (easing is SplineEasing spline)
            {
                X1 = spline.X1;
                Y1 = spline.Y1;
                X2 = spline.X2;
                Y2 = spline.Y2;
            }
            else if (easing is SpringEasing spring)
            {
                Mass = Math.Max(0.1, spring.Mass);
                Stiffness = Math.Max(1.0, spring.Stiffness);
                Damping = Math.Max(0.1, spring.Damping);
                InitialVelocity = spring.InitialVelocity;
            }

            RaisePropertyChanged(nameof(IsCustomMode));
            BumpRevision();
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void ApplySplineValues(double x1, double y1, double x2, double y2)
    {
        _isSyncing = true;
        try
        {
            X1 = x1;
            Y1 = y1;
            X2 = x2;
            Y2 = y2;
        }
        finally
        {
            _isSyncing = false;
        }

        CommitSpline();
    }

    private void CommitSpline()
    {
        // Always instantiate a fresh easing instead of mutating Session.OriginalValue in place so Revert stays exact.
        var spline = new SplineEasing
        {
            X1 = X1,
            Y1 = Y1,
            X2 = X2,
            Y2 = Y2,
        };
        CurrentEasing = spline;
        BumpRevision();
        Session.Commit(spline);
    }

    private void CommitSpring()
    {
        // Always instantiate a fresh easing instead of mutating Session.OriginalValue in place so Revert stays exact.
        var spring = new SpringEasing
        {
            Mass = Mass,
            Stiffness = Stiffness,
            Damping = Damping,
            InitialVelocity = InitialVelocity,
        };
        CurrentEasing = spring;
        BumpRevision();
        Session.Commit(spring);
    }

    private bool SetParam(ref double storage, double value, string propertyName, string textPropertyName)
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

    private void BumpRevision()
    {
        CurveRevision++;
    }
}
