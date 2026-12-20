using System.ComponentModel;
using System.Globalization;
using System.Text;
using Avalonia.Animation.Easings;
using Avalonia.Media;
using Avalonia.Media.Transformation;

namespace OpenDevTools.Avalonia.Services.Changes;

internal sealed class DefaultXamlValueSerializer : IXamlValueSerializer
{
    private const double OpacityTolerance = 0.0005;

    public XamlSerializedValue SerializeValue(object? value, Type? declaredType = null)
    {
        if (value is null)
        {
            return Inline("{x:Null}");
        }

        switch (value)
        {
            case string str:
                return Inline(FormatString(str));
            case bool flag:
                return Inline(flag ? "True" : "False");
            case byte v:
                return Inline(v.ToString(CultureInfo.InvariantCulture));
            case sbyte v:
                return Inline(v.ToString(CultureInfo.InvariantCulture));
            case short v:
                return Inline(v.ToString(CultureInfo.InvariantCulture));
            case ushort v:
                return Inline(v.ToString(CultureInfo.InvariantCulture));
            case int v:
                return Inline(v.ToString(CultureInfo.InvariantCulture));
            case uint v:
                return Inline(v.ToString(CultureInfo.InvariantCulture));
            case long v:
                return Inline(v.ToString(CultureInfo.InvariantCulture));
            case ulong v:
                return Inline(v.ToString(CultureInfo.InvariantCulture));
            case float v:
                return Inline(FormatDouble(v));
            case double v:
                return Inline(FormatDouble(v));
            case decimal v:
                return Inline(v.ToString(CultureInfo.InvariantCulture));
            case Enum enumValue:
                return Inline(enumValue.ToString());
            case Thickness thickness:
                return Inline(FormatThickness(thickness));
            case CornerRadius cornerRadius:
                return Inline(FormatCornerRadius(cornerRadius));
            case GridLength gridLength:
                return Inline(FormatGridLength(gridLength));
            case Point point:
                return Inline(FormatPoint(point));
            case Size size:
                return Inline($"{FormatDouble(size.Width)},{FormatDouble(size.Height)}");
            case Vector vector:
                return Inline($"{FormatDouble(vector.X)},{FormatDouble(vector.Y)}");
            case PixelPoint pixelPoint:
                return Inline($"{pixelPoint.X},{pixelPoint.Y}");
            case PixelSize pixelSize:
                return Inline($"{pixelSize.Width},{pixelSize.Height}");
            case Rect rect:
                return Inline(FormatRect(rect));
            case RelativePoint relativePoint:
                return Inline(FormatRelativePoint(relativePoint));
            case RelativeRect relativeRect:
                return Inline(FormatRelativeRect(relativeRect));
            case RelativeScalar relativeScalar:
                return Inline(FormatRelativeScalar(relativeScalar));
            case Matrix matrix:
                return Inline(FormatMatrix(matrix));
            case Color color:
                return Inline(FormatColor(color));
            case ISolidColorBrush solidBrush:
                return SerializeSolidColorBrush(solidBrush);
            case ILinearGradientBrush linearGradient:
                return SerializeLinearGradientBrush(linearGradient);
            case IRadialGradientBrush radialGradient:
                return SerializeRadialGradientBrush(radialGradient);
            case IConicGradientBrush conicGradient:
                return SerializeConicGradientBrush(conicGradient);
            case FontFamily fontFamily:
                return Inline(EscapeXmlAttr(fontFamily.ToString()));
            case Cursor cursor:
                return Inline(EscapeXmlAttr(cursor.ToString()));
            case BoxShadows boxShadows:
                return Inline(FormatBoxShadows(boxShadows));
            case IEasing easing:
                return SerializeEasing(easing);
            case ITransform transform:
                return SerializeTransform(transform);
            case IEffect effect:
                return SerializeEffect(effect);
            case Geometry geometry:
                return SerializeGeometry(geometry);
            case Uri uri:
                return Inline(EscapeXmlAttr(uri.OriginalString));
            case TimeSpan timeSpan:
                return Inline(timeSpan.ToString("c", CultureInfo.InvariantCulture));
            default:
                return SerializeWithTypeConverter(value);
        }
    }

    public XamlSerializedValue SerializeProperty(
        string ownerElementTag,
        string propertyName,
        object? value,
        Type? declaredType = null,
        bool isAttached = false,
        Type? attachedOwnerType = null)
    {
        var effectiveName = isAttached && attachedOwnerType is not null
            ? $"{attachedOwnerType.Name}.{propertyName}"
            : propertyName;

        var serialized = SerializeValue(value, declaredType);
        return serialized.Kind switch
        {
            XamlSerializedKind.InlineAttribute =>
                new XamlSerializedValue(XamlSerializedKind.InlineAttribute, $"{effectiveName}=\"{serialized.Text}\""),
            XamlSerializedKind.PropertyElement =>
                SerializePropertyElement(ownerElementTag, effectiveName, isAttached && attachedOwnerType is not null, serialized.Text),
            _ => serialized,
        };
    }

    private static XamlSerializedValue SerializePropertyElement(
        string ownerElementTag,
        string effectiveName,
        bool isAttached,
        string innerXml)
    {
        var tagName = isAttached ? effectiveName : $"{ownerElementTag}.{effectiveName}";
        var indentedInner = IndentLines(innerXml, "  ");
        return new XamlSerializedValue(
            XamlSerializedKind.PropertyElement,
            $"<{tagName}>\n{indentedInner}\n</{tagName}>");
    }

    private static XamlSerializedValue SerializeSolidColorBrush(ISolidColorBrush brush)
    {
        var colorText = FormatColor(brush.Color);
        if (Math.Abs(brush.Opacity - 1.0) < OpacityTolerance)
        {
            return Inline(colorText);
        }

        return Element($"<SolidColorBrush Color=\"{colorText}\" Opacity=\"{FormatDouble(brush.Opacity)}\"/>");
    }

    private static XamlSerializedValue SerializeLinearGradientBrush(ILinearGradientBrush brush)
    {
        var attrs = new StringBuilder();
        attrs.Append($"StartPoint=\"{FormatRelativePoint(brush.StartPoint)}\"");
        attrs.Append($" EndPoint=\"{FormatRelativePoint(brush.EndPoint)}\"");
        AppendCommonGradientAttributes(attrs, brush);
        return Element(BuildGradientElement("LinearGradientBrush", attrs.ToString(), brush.GradientStops));
    }

    private static XamlSerializedValue SerializeRadialGradientBrush(IRadialGradientBrush brush)
    {
        var attrs = new StringBuilder();
        attrs.Append($"Center=\"{FormatRelativePoint(brush.Center)}\"");
        attrs.Append($" GradientOrigin=\"{FormatRelativePoint(brush.GradientOrigin)}\"");
        attrs.Append($" RadiusX=\"{FormatRelativeScalar(brush.RadiusX)}\"");
        attrs.Append($" RadiusY=\"{FormatRelativeScalar(brush.RadiusY)}\"");
        AppendCommonGradientAttributes(attrs, brush);
        return Element(BuildGradientElement("RadialGradientBrush", attrs.ToString(), brush.GradientStops));
    }

    private static XamlSerializedValue SerializeConicGradientBrush(IConicGradientBrush brush)
    {
        var attrs = new StringBuilder();
        attrs.Append($"Center=\"{FormatRelativePoint(brush.Center)}\"");
        attrs.Append($" Angle=\"{FormatDouble(brush.Angle)}\"");
        AppendCommonGradientAttributes(attrs, brush);
        return Element(BuildGradientElement("ConicGradientBrush", attrs.ToString(), brush.GradientStops));
    }

    private static void AppendCommonGradientAttributes(StringBuilder attrs, IGradientBrush brush)
    {
        if (brush.SpreadMethod != GradientSpreadMethod.Pad)
        {
            attrs.Append($" SpreadMethod=\"{brush.SpreadMethod}\"");
        }

        if (Math.Abs(brush.Opacity - 1.0) >= OpacityTolerance)
        {
            attrs.Append($" Opacity=\"{FormatDouble(brush.Opacity)}\"");
        }
    }

    private static string BuildGradientElement(string tagName, string attributes, IReadOnlyList<IGradientStop> stops)
    {
        if (stops.Count == 0)
        {
            return $"<{tagName} {attributes}/>";
        }

        var builder = new StringBuilder();
        builder.Append($"<{tagName} {attributes}>");
        foreach (var stop in stops)
        {
            builder.Append($"\n  <GradientStop Offset=\"{FormatDouble(stop.Offset)}\" Color=\"{FormatColor(stop.Color)}\"/>");
        }

        builder.Append($"\n</{tagName}>");
        return builder.ToString();
    }

    private static XamlSerializedValue SerializeEasing(IEasing easing)
    {
        switch (easing)
        {
            // Easing.Parse("x1,y1,x2,y2") uses SplineEasing(KeySpline.Parse(...)), which safely bypasses
            // Avalonia 12's buggy 4-double SplineEasing constructor (this.Y1 = y2).
            case SplineEasing spline:
                return Inline($"{FormatDouble(spline.X1)},{FormatDouble(spline.Y1)},{FormatDouble(spline.X2)},{FormatDouble(spline.Y2)}");
            case SpringEasing spring:
                return Element(
                    $"<SpringEasing Mass=\"{FormatDouble(spring.Mass)}\" Stiffness=\"{FormatDouble(spring.Stiffness)}\" Damping=\"{FormatDouble(spring.Damping)}\" InitialVelocity=\"{FormatDouble(spring.InitialVelocity)}\"/>");
            default:
            {
                var type = easing.GetType();
                if (string.Equals(type.Namespace, typeof(IEasing).Namespace, StringComparison.Ordinal))
                {
                    return Inline(type.Name);
                }

                return Unsupported($"Custom easing '{type.Name}' cannot be serialized to XAML.");
            }
        }
    }

    private static XamlSerializedValue SerializeTransform(ITransform transform)
    {
        switch (transform)
        {
            case RotateTransform rotate:
            {
                var builder = new StringBuilder();
                builder.Append($"<RotateTransform Angle=\"{FormatDouble(rotate.Angle)}\"");
                if (Math.Abs(rotate.CenterX) > double.Epsilon)
                {
                    builder.Append($" CenterX=\"{FormatDouble(rotate.CenterX)}\"");
                }

                if (Math.Abs(rotate.CenterY) > double.Epsilon)
                {
                    builder.Append($" CenterY=\"{FormatDouble(rotate.CenterY)}\"");
                }

                builder.Append("/>");
                return Element(builder.ToString());
            }
            case ScaleTransform scale:
                return Element($"<ScaleTransform ScaleX=\"{FormatDouble(scale.ScaleX)}\" ScaleY=\"{FormatDouble(scale.ScaleY)}\"/>");
            case TranslateTransform translate:
                return Element($"<TranslateTransform X=\"{FormatDouble(translate.X)}\" Y=\"{FormatDouble(translate.Y)}\"/>");
            case SkewTransform skew:
                return Element($"<SkewTransform AngleX=\"{FormatDouble(skew.AngleX)}\" AngleY=\"{FormatDouble(skew.AngleY)}\"/>");
            case MatrixTransform matrixTransform:
                return Element($"<MatrixTransform Matrix=\"{FormatMatrix(matrixTransform.Matrix)}\"/>");
            case TransformGroup group:
                return SerializeTransformGroup(group);
            case TransformOperations operations:
            {
                var text = operations.ToString();
                if (!string.IsNullOrWhiteSpace(text) && !IsFallbackTypeString(operations.GetType(), text))
                {
                    return Inline(EscapeXmlAttr(text));
                }

                return Unsupported($"TransformOperations '{text}' cannot be serialized to XAML.");
            }
            default:
                return Unsupported($"Custom transform '{transform.GetType().Name}' cannot be serialized to XAML.");
        }
    }

    private static XamlSerializedValue SerializeTransformGroup(TransformGroup group)
    {
        if (group.Children.Count == 0)
        {
            return Element("<TransformGroup/>");
        }

        var builder = new StringBuilder();
        builder.Append("<TransformGroup>");
        foreach (var child in group.Children)
        {
            var serialized = SerializeTransform(child);
            if (!serialized.IsSupported || serialized.Kind != XamlSerializedKind.PropertyElement)
            {
                return Unsupported($"TransformGroup child '{child.GetType().Name}' cannot be serialized to XAML.");
            }

            builder.Append('\n');
            builder.Append(IndentLines(serialized.Text, "  "));
        }

        builder.Append("\n</TransformGroup>");
        return Element(builder.ToString());
    }

    private static XamlSerializedValue SerializeEffect(IEffect effect)
    {
        return effect switch
        {
            IBlurEffect blur =>
                Element($"<BlurEffect Radius=\"{FormatDouble(blur.Radius)}\"/>"),
            DropShadowDirectionEffect directionShadow =>
                Element(
                    $"<DropShadowDirectionEffect Direction=\"{FormatDouble(directionShadow.Direction)}\" ShadowDepth=\"{FormatDouble(directionShadow.ShadowDepth)}\" BlurRadius=\"{FormatDouble(directionShadow.BlurRadius)}\" Color=\"{FormatColor(directionShadow.Color)}\" Opacity=\"{FormatDouble(directionShadow.Opacity)}\"/>"),
            IDropShadowEffect dropShadow =>
                Element(
                    $"<DropShadowEffect OffsetX=\"{FormatDouble(dropShadow.OffsetX)}\" OffsetY=\"{FormatDouble(dropShadow.OffsetY)}\" BlurRadius=\"{FormatDouble(dropShadow.BlurRadius)}\" Color=\"{FormatColor(dropShadow.Color)}\" Opacity=\"{FormatDouble(dropShadow.Opacity)}\"/>"),
            _ => Unsupported($"Custom effect '{effect.GetType().Name}' cannot be serialized to XAML."),
        };
    }

    private static XamlSerializedValue SerializeGeometry(Geometry geometry)
    {
        switch (geometry)
        {
            case RectangleGeometry rectGeo:
                return Element($"<RectangleGeometry Rect=\"{FormatRect(rectGeo.Rect)}\"/>");
            case EllipseGeometry ellipseGeo:
                return Element($"<EllipseGeometry Rect=\"{FormatRect(ellipseGeo.Rect)}\"/>");
            case LineGeometry lineGeo:
                return Element($"<LineGeometry StartPoint=\"{FormatPoint(lineGeo.StartPoint)}\" EndPoint=\"{FormatPoint(lineGeo.EndPoint)}\"/>");
            case PathGeometry pathGeo:
            {
                var text = pathGeo.ToString();
                if (!string.IsNullOrWhiteSpace(text) && !IsFallbackTypeString(pathGeo.GetType(), text))
                {
                    return Inline(EscapeXmlAttr(text));
                }

                return Unsupported("PathGeometry data does not have a compact XAML string representation.");
            }
            case StreamGeometry streamGeo:
            {
                var text = streamGeo.ToString();
                if (!string.IsNullOrWhiteSpace(text) && !IsFallbackTypeString(streamGeo.GetType(), text))
                {
                    return Inline(EscapeXmlAttr(text));
                }

                return Unsupported("StreamGeometry path data cannot be reconstructed at runtime.");
            }
            default:
                return Unsupported($"Geometry '{geometry.GetType().Name}' cannot be serialized to XAML.");
        }
    }

    private static XamlSerializedValue SerializeWithTypeConverter(object value)
    {
        var type = value.GetType();
        var converter = TypeDescriptor.GetConverter(type);
        if (converter.CanConvertTo(typeof(string)) && converter.CanConvertFrom(typeof(string)))
        {
            try
            {
                var converted = converter.ConvertToString(context: null, CultureInfo.InvariantCulture, value);
                if (converted is not null && !IsFallbackTypeString(type, converted))
                {
                    return Inline(FormatString(converted));
                }
            }
            catch
            {
                // Fall through to unsupported below.
            }
        }

        return Unsupported($"Type '{type.Name}' does not have a standard XAML representation.");
    }

    private static bool IsFallbackTypeString(Type type, string text)
    {
        return string.Equals(text, type.FullName, StringComparison.Ordinal) ||
               string.Equals(text, type.Name, StringComparison.Ordinal);
    }

    private static string FormatString(string text)
    {
        var escaped = EscapeXmlAttr(text);
        return text.StartsWith('{') ? "{}" + escaped : escaped;
    }

    private static string EscapeXmlAttr(string text)
    {
        return text
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("\r", "&#xD;", StringComparison.Ordinal)
            .Replace("\n", "&#xA;", StringComparison.Ordinal);
    }

    private static string FormatDouble(double value)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }

        if (double.IsPositiveInfinity(value))
        {
            return "Infinity";
        }

        if (double.IsNegativeInfinity(value))
        {
            return "-Infinity";
        }

        if (value == 0.0)
        {
            return "0";
        }

        return value.ToString("G", CultureInfo.InvariantCulture);
    }

    private static string FormatThickness(Thickness thickness)
    {
        if (NearlyEqual(thickness.Left, thickness.Top) &&
            NearlyEqual(thickness.Top, thickness.Right) &&
            NearlyEqual(thickness.Right, thickness.Bottom))
        {
            return FormatDouble(thickness.Left);
        }

        if (NearlyEqual(thickness.Left, thickness.Right) &&
            NearlyEqual(thickness.Top, thickness.Bottom))
        {
            return $"{FormatDouble(thickness.Left)},{FormatDouble(thickness.Top)}";
        }

        return $"{FormatDouble(thickness.Left)},{FormatDouble(thickness.Top)},{FormatDouble(thickness.Right)},{FormatDouble(thickness.Bottom)}";
    }

    private static string FormatCornerRadius(CornerRadius radius)
    {
        if (NearlyEqual(radius.TopLeft, radius.TopRight) &&
            NearlyEqual(radius.TopRight, radius.BottomRight) &&
            NearlyEqual(radius.BottomRight, radius.BottomLeft))
        {
            return FormatDouble(radius.TopLeft);
        }

        return $"{FormatDouble(radius.TopLeft)},{FormatDouble(radius.TopRight)},{FormatDouble(radius.BottomRight)},{FormatDouble(radius.BottomLeft)}";
    }

    private static string FormatGridLength(GridLength gridLength)
    {
        return gridLength.GridUnitType switch
        {
            GridUnitType.Auto => "Auto",
            GridUnitType.Star => NearlyEqual(gridLength.Value, 1.0) ? "*" : $"{FormatDouble(gridLength.Value)}*",
            _ => FormatDouble(gridLength.Value),
        };
    }

    private static string FormatPoint(Point point)
    {
        return $"{FormatDouble(point.X)},{FormatDouble(point.Y)}";
    }

    private static string FormatRect(Rect rect)
    {
        return $"{FormatDouble(rect.X)},{FormatDouble(rect.Y)},{FormatDouble(rect.Width)},{FormatDouble(rect.Height)}";
    }

    private static string FormatRelativePoint(RelativePoint point)
    {
        if (point.Unit == RelativeUnit.Relative)
        {
            return $"{FormatDouble(point.Point.X * 100.0)}%,{FormatDouble(point.Point.Y * 100.0)}%";
        }

        return $"{FormatDouble(point.Point.X)},{FormatDouble(point.Point.Y)}";
    }

    private static string FormatRelativeRect(RelativeRect rect)
    {
        var value = rect.Rect;
        if (rect.Unit == RelativeUnit.Relative)
        {
            return $"{FormatDouble(value.X * 100.0)}%,{FormatDouble(value.Y * 100.0)}%,{FormatDouble(value.Width * 100.0)}%,{FormatDouble(value.Height * 100.0)}%";
        }

        return FormatRect(value);
    }

    private static string FormatRelativeScalar(RelativeScalar scalar)
    {
        return scalar.Unit == RelativeUnit.Relative
            ? $"{FormatDouble(scalar.Scalar * 100.0)}%"
            : FormatDouble(scalar.Scalar);
    }

    private static string FormatMatrix(Matrix matrix)
    {
        return $"{FormatDouble(matrix.M11)},{FormatDouble(matrix.M12)},{FormatDouble(matrix.M21)},{FormatDouble(matrix.M22)},{FormatDouble(matrix.M31)},{FormatDouble(matrix.M32)}";
    }

    private static string FormatColor(Color color)
    {
        return color.A == byte.MaxValue
            ? $"#{color.R:X2}{color.G:X2}{color.B:X2}"
            : $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    private static string FormatBoxShadows(BoxShadows shadows)
    {
        var builder = new StringBuilder();
        foreach (var shadow in shadows)
        {
            if (builder.Length > 0)
            {
                builder.Append(", ");
            }

            if (shadow.IsInset)
            {
                builder.Append("inset ");
            }

            builder.Append(FormatDouble(shadow.OffsetX));
            builder.Append(' ');
            builder.Append(FormatDouble(shadow.OffsetY));
            builder.Append(' ');
            builder.Append(FormatDouble(shadow.Blur));
            builder.Append(' ');
            builder.Append(FormatDouble(shadow.Spread));
            builder.Append(' ');
            builder.Append(FormatColor(shadow.Color));
        }

        return builder.Length == 0 ? "none" : builder.ToString();
    }

    private static bool NearlyEqual(double left, double right)
    {
        return Math.Abs(left - right) < 1e-9;
    }

    private static string IndentLines(string text, string indent)
    {
        return indent + text.Replace("\n", "\n" + indent, StringComparison.Ordinal);
    }

    private static XamlSerializedValue Inline(string text)
    {
        return new XamlSerializedValue(XamlSerializedKind.InlineAttribute, text);
    }

    private static XamlSerializedValue Element(string text)
    {
        return new XamlSerializedValue(XamlSerializedKind.PropertyElement, text);
    }

    private static XamlSerializedValue Unsupported(string reason)
    {
        return new XamlSerializedValue(XamlSerializedKind.Unsupported, string.Empty, reason);
    }
}
