using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using Avalonia.Animation.Easings;
using Avalonia.Media;

namespace ClassicDiagnostics.Avalonia.Inspection.Properties;

internal sealed record InstantiableTypeOption(Type Type, string DisplayName, Func<object?> Factory);

internal static class TypeInstantiationCatalog
{
    private const int MaxScannedSubtypes = 80;

    private static readonly ConcurrentDictionary<Type, IReadOnlyList<InstantiableTypeOption>> Cache = new();

    public static IReadOnlyList<InstantiableTypeOption> GetOptionsFor(Type targetType)
    {
        var effectiveType = Nullable.GetUnderlyingType(targetType) ?? targetType;
        return Cache.GetOrAdd(effectiveType, BuildOptionsFor);
    }

    public static bool TryCreateFromText(Type targetType, string? text, out object? value, out string? error)
    {
        value = null;
        error = null;

        var underlying = Nullable.GetUnderlyingType(targetType);
        var effectiveType = underlying ?? targetType;

        if (text is null)
        {
            if (!effectiveType.IsValueType || underlying is not null)
            {
                return true;
            }

            error = $"Value cannot be null for {effectiveType.Name}.";
            return false;
        }

        if (effectiveType == typeof(string) || effectiveType == typeof(object))
        {
            value = text;
            return true;
        }

        if (underlying is not null && string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var trimmed = text.Trim();
        try
        {
            if (effectiveType == typeof(bool))
            {
                value = bool.Parse(trimmed);
                return true;
            }

            if (effectiveType == typeof(int))
            {
                value = int.Parse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture);
                return true;
            }

            if (effectiveType == typeof(long))
            {
                value = long.Parse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture);
                return true;
            }

            if (effectiveType == typeof(double))
            {
                value = ParseDouble(trimmed);
                return true;
            }

            if (effectiveType == typeof(float))
            {
                value = (float)ParseDouble(trimmed);
                return true;
            }

            if (effectiveType == typeof(decimal))
            {
                value = decimal.Parse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture);
                return true;
            }

            if (effectiveType == typeof(Uri))
            {
                value = new Uri(trimmed, UriKind.RelativeOrAbsolute);
                return true;
            }

            if (effectiveType == typeof(TimeSpan))
            {
                value = TimeSpan.Parse(trimmed, CultureInfo.InvariantCulture);
                return true;
            }

            if (effectiveType == typeof(Color))
            {
                value = Color.Parse(trimmed);
                return true;
            }

            if (effectiveType == typeof(SolidColorBrush) || effectiveType == typeof(IBrush) || effectiveType == typeof(Brush))
            {
                value = new SolidColorBrush(Color.Parse(trimmed));
                return true;
            }

            if (effectiveType == typeof(Thickness))
            {
                value = Thickness.Parse(trimmed);
                return true;
            }

            if (effectiveType == typeof(CornerRadius))
            {
                value = CornerRadius.Parse(trimmed);
                return true;
            }

            if (effectiveType == typeof(Point))
            {
                value = Point.Parse(trimmed);
                return true;
            }

            if (effectiveType == typeof(Size))
            {
                value = Size.Parse(trimmed);
                return true;
            }

            if (effectiveType == typeof(Vector))
            {
                value = Vector.Parse(trimmed);
                return true;
            }

            if (effectiveType == typeof(Rect))
            {
                value = Rect.Parse(trimmed);
                return true;
            }

            if (effectiveType == typeof(GridLength))
            {
                value = GridLength.Parse(trimmed);
                return true;
            }

            if (effectiveType == typeof(RelativePoint))
            {
                value = RelativePoint.Parse(trimmed);
                return true;
            }

            if (effectiveType == typeof(Matrix))
            {
                value = Matrix.Parse(trimmed);
                return true;
            }

            if (effectiveType == typeof(FontFamily))
            {
                value = FontFamily.Parse(trimmed);
                return true;
            }

            if (effectiveType.IsEnum)
            {
                value = Enum.Parse(effectiveType, trimmed, ignoreCase: true);
                return true;
            }

            var converter = TypeDescriptor.GetConverter(effectiveType);
            if (converter.CanConvertFrom(typeof(string)))
            {
                value = converter.ConvertFromInvariantString(trimmed);
                return true;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }

        error = $"Cannot parse '{trimmed}' as {effectiveType.Name}.";
        return false;
    }

    internal static double ParseDouble(string text)
    {
        if (string.Equals(text, "Auto", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(text, "NaN", StringComparison.OrdinalIgnoreCase))
        {
            return double.NaN;
        }

        if (string.Equals(text, "Infinity", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(text, "+Infinity", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(text, "Inf", StringComparison.OrdinalIgnoreCase))
        {
            return double.PositiveInfinity;
        }

        if (string.Equals(text, "-Infinity", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(text, "-Inf", StringComparison.OrdinalIgnoreCase))
        {
            return double.NegativeInfinity;
        }

        return double.Parse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture);
    }

    private static IReadOnlyList<InstantiableTypeOption> BuildOptionsFor(Type targetType)
    {
        var list = new List<InstantiableTypeOption>();
        var seen = new HashSet<Type>();

        void Add(Type type, string? name = null, Func<object?>? factory = null)
        {
            if (!seen.Add(type))
            {
                return;
            }

            var resolvedFactory = factory ?? CreateDefaultFactory(type);
            if (resolvedFactory is null)
            {
                return;
            }

            list.Add(new InstantiableTypeOption(type, name ?? type.Name, resolvedFactory));
        }

        if (targetType == typeof(object))
        {
            Add(typeof(string), "String", static () => string.Empty);
            Add(typeof(double), "Double", static () => 0.0);
            Add(typeof(int), "Int32", static () => 0);
            Add(typeof(bool), "Boolean", static () => false);
            Add(typeof(Color), "Color", static () => Colors.White);
            Add(typeof(SolidColorBrush), "SolidColorBrush", static () => new SolidColorBrush(Colors.CornflowerBlue));
            Add(typeof(Thickness), "Thickness", static () => default(Thickness));
            Add(typeof(CornerRadius), "CornerRadius", static () => default(CornerRadius));
            Add(typeof(Border), "Border");
            Add(typeof(TextBlock), "TextBlock", static () => new TextBlock { Text = "Item" });
            Add(typeof(Button), "Button", static () => new Button { Content = "Button" });
            return list;
        }

        if (typeof(IBrush).IsAssignableFrom(targetType))
        {
            Add(typeof(SolidColorBrush), "SolidColorBrush", static () => new SolidColorBrush(Colors.CornflowerBlue));
            Add(typeof(LinearGradientBrush), "LinearGradientBrush", static () => new LinearGradientBrush
            {
                GradientStops =
                [
                    new GradientStop(Colors.White, 0),
                    new GradientStop(Colors.Black, 1),
                ],
            });
            Add(typeof(RadialGradientBrush), "RadialGradientBrush", static () => new RadialGradientBrush
            {
                GradientStops =
                [
                    new GradientStop(Colors.White, 0),
                    new GradientStop(Colors.Black, 1),
                ],
            });
            Add(typeof(ConicGradientBrush), "ConicGradientBrush", static () => new ConicGradientBrush
            {
                GradientStops =
                [
                    new GradientStop(Colors.White, 0),
                    new GradientStop(Colors.Black, 1),
                ],
            });
        }
        else if (typeof(ITransform).IsAssignableFrom(targetType))
        {
            Add(typeof(TranslateTransform), "TranslateTransform");
            Add(typeof(RotateTransform), "RotateTransform");
            Add(typeof(ScaleTransform), "ScaleTransform");
            Add(typeof(SkewTransform), "SkewTransform");
            Add(typeof(MatrixTransform), "MatrixTransform");
            Add(typeof(TransformGroup), "TransformGroup");
        }
        else if (typeof(IEasing).IsAssignableFrom(targetType))
        {
            Add(typeof(LinearEasing), "LinearEasing");
            Add(typeof(QuadraticEaseInOut), "QuadraticEaseInOut");
            Add(typeof(CubicEaseInOut), "CubicEaseInOut");
            Add(typeof(QuarticEaseInOut), "QuarticEaseInOut");
            Add(typeof(SineEaseInOut), "SineEaseInOut");
            Add(typeof(ExponentialEaseInOut), "ExponentialEaseInOut");
            Add(typeof(BackEaseOut), "BackEaseOut");
            Add(typeof(BounceEaseOut), "BounceEaseOut");
            Add(typeof(ElasticEaseOut), "ElasticEaseOut");
            // Use object initializer: Avalonia 12's 4-arg SplineEasing(x1, y1, x2, y2) ctor has an upstream bug
            // where this.Y1 = y2 is assigned instead of this.Y2 = y2.
            Add(typeof(SplineEasing), "SplineEasing", static () => new SplineEasing { X1 = 0.25, Y1 = 0.1, X2 = 0.25, Y2 = 1.0 });
            Add(typeof(SpringEasing), "SpringEasing", static () => new SpringEasing { Mass = 1.0, Stiffness = 200.0, Damping = 15.0, InitialVelocity = 0.0 });
        }
        else if (targetType == typeof(Control))
        {
            Add(typeof(TextBlock), "TextBlock", static () => new TextBlock { Text = "Item" });
            Add(typeof(Button), "Button", static () => new Button { Content = "Button" });
            Add(typeof(Border), "Border");
            Add(typeof(StackPanel), "StackPanel");
            Add(typeof(Grid), "Grid");
        }
        else if (targetType == typeof(string))
        {
            Add(typeof(string), "String", static () => string.Empty);
            return list;
        }
        else if (targetType.IsValueType)
        {
            Add(targetType, targetType.Name, () => Activator.CreateInstance(targetType));
            return list;
        }

        if (targetType is { IsAbstract: false, IsInterface: false })
        {
            Add(targetType);
        }

        // Scan target assembly for additional concrete subtypes with parameterless ctors.
        var assembliesToScan = new HashSet<Assembly> { targetType.Assembly };
        if (targetType.Namespace?.StartsWith("Avalonia", StringComparison.Ordinal) == true)
        {
            assembliesToScan.Add(typeof(Control).Assembly);
            assembliesToScan.Add(typeof(IBrush).Assembly);
        }

        foreach (var assembly in assembliesToScan)
        {
            Type[] types;
            try
            {
                types = assembly.GetExportedTypes();
            }
            catch
            {
                continue;
            }

            foreach (var candidate in types)
            {
                if (list.Count >= MaxScannedSubtypes)
                {
                    break;
                }

                if (candidate.IsAbstract || candidate.IsInterface || candidate.IsGenericTypeDefinition ||
                    !targetType.IsAssignableFrom(candidate))
                {
                    continue;
                }

                Add(candidate);
            }
        }

        return list;
    }

    private static Func<object?>? CreateDefaultFactory(Type type)
    {
        if (type == typeof(string))
        {
            return static () => string.Empty;
        }

        if (type.IsValueType)
        {
            return () => Activator.CreateInstance(type);
        }

        var ctor = type.GetConstructor(Type.EmptyTypes);
        if (ctor is null || !ctor.IsPublic)
        {
            return null;
        }

        return () => Activator.CreateInstance(type);
    }
}
