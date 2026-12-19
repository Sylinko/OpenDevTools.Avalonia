using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ClassicDiagnostics.Avalonia.Services.Changes;

namespace ClassicDiagnostics.Avalonia.Tests.Services;

[TestFixture]
public class DefaultXamlValueSerializerTests
{
    private readonly DefaultXamlValueSerializer _serializer = new();

    [Test]
    public void SerializeValue_PrimitivesAndStrings_FormatCorrectly()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_serializer.SerializeValue(null).Text, Is.EqualTo("{x:Null}"));
            Assert.That(_serializer.SerializeValue(true).Text, Is.EqualTo("True"));
            Assert.That(_serializer.SerializeValue(false).Text, Is.EqualTo("False"));
            Assert.That(_serializer.SerializeValue(42).Text, Is.EqualTo("42"));
            Assert.That(_serializer.SerializeValue(1.5).Text, Is.EqualTo("1.5"));
            Assert.That(_serializer.SerializeValue(double.NaN).Text, Is.EqualTo("NaN"));
            Assert.That(_serializer.SerializeValue(double.PositiveInfinity).Text, Is.EqualTo("Infinity"));
            Assert.That(_serializer.SerializeValue(double.NegativeInfinity).Text, Is.EqualTo("-Infinity"));
            Assert.That(_serializer.SerializeValue("A & B <\"C\">").Text, Is.EqualTo("A &amp; B &lt;&quot;C&quot;&gt;"));
            Assert.That(_serializer.SerializeValue("{literal}").Text, Is.EqualTo("{}{literal}"));
            Assert.That(_serializer.SerializeValue(HorizontalAlignment.Center).Text, Is.EqualTo("Center"));
            Assert.That(_serializer.SerializeValue(SampleFlags.Alpha | SampleFlags.Gamma).Text, Is.EqualTo("Alpha, Gamma"));
        });
    }

    [Test]
    public void SerializeValue_LayoutAndGeometryStructs_UseCompactInvariantForms()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_serializer.SerializeValue(new Thickness(8)).Text, Is.EqualTo("8"));
            Assert.That(_serializer.SerializeValue(new Thickness(12, 8)).Text, Is.EqualTo("12,8"));
            Assert.That(_serializer.SerializeValue(new Thickness(1, 2, 3, 4)).Text, Is.EqualTo("1,2,3,4"));
            Assert.That(_serializer.SerializeValue(new CornerRadius(6)).Text, Is.EqualTo("6"));
            Assert.That(_serializer.SerializeValue(new CornerRadius(1, 2, 3, 4)).Text, Is.EqualTo("1,2,3,4"));
            Assert.That(_serializer.SerializeValue(GridLength.Auto).Text, Is.EqualTo("Auto"));
            Assert.That(_serializer.SerializeValue(new GridLength(1, GridUnitType.Star)).Text, Is.EqualTo("*"));
            Assert.That(_serializer.SerializeValue(new GridLength(2.5, GridUnitType.Star)).Text, Is.EqualTo("2.5*"));
            Assert.That(_serializer.SerializeValue(new GridLength(120, GridUnitType.Pixel)).Text, Is.EqualTo("120"));
            Assert.That(_serializer.SerializeValue(new Point(3.5, 4)).Text, Is.EqualTo("3.5,4"));
            Assert.That(_serializer.SerializeValue(new Rect(1, 2, 30, 40)).Text, Is.EqualTo("1,2,30,40"));
            Assert.That(_serializer.SerializeValue(new RelativePoint(0.25, 1.0, RelativeUnit.Relative)).Text, Is.EqualTo("25%,100%"));
            Assert.That(_serializer.SerializeValue(new RelativePoint(10, 20, RelativeUnit.Absolute)).Text, Is.EqualTo("10,20"));
            Assert.That(_serializer.SerializeValue(new FontFamily("Inter")).Text, Is.EqualTo("Inter"));
            Assert.That(_serializer.SerializeValue(new Cursor(StandardCursorType.Hand)).Text, Is.EqualTo("Hand"));
        });
    }

    [Test]
    public void SerializeValue_ColorsAndBrushes_UseInlineOrPropertyElement()
    {
        var opaqueColor = _serializer.SerializeValue(Color.FromRgb(0x1E, 0x29, 0x3B));
        var alphaColor = _serializer.SerializeValue(Color.FromArgb(0x80, 0x1E, 0x29, 0x3B));
        var opaqueBrush = _serializer.SerializeValue(new SolidColorBrush(Color.FromRgb(0xFF, 0x00, 0xAA)));
        var translucentBrush = _serializer.SerializeValue(new SolidColorBrush(Color.FromRgb(0xFF, 0x00, 0xAA), 0.5));
        var linearGradient = _serializer.SerializeValue(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Colors.Red, 0),
                new GradientStop(Colors.Blue, 1),
            ],
        });
        var radialGradient = _serializer.SerializeValue(new RadialGradientBrush
        {
            Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.5, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.75, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Colors.White, 0),
                new GradientStop(Colors.Black, 1),
            ],
        });
        var conicGradient = _serializer.SerializeValue(new ConicGradientBrush
        {
            Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            Angle = 45,
            GradientStops =
            [
                new GradientStop(Colors.Yellow, 0),
                new GradientStop(Colors.Green, 1),
            ],
        });

        Assert.Multiple(() =>
        {
            Assert.That(opaqueColor.Text, Is.EqualTo("#1E293B"));
            Assert.That(alphaColor.Text, Is.EqualTo("#801E293B"));
            Assert.That(opaqueBrush.Kind, Is.EqualTo(XamlSerializedKind.InlineAttribute));
            Assert.That(opaqueBrush.Text, Is.EqualTo("#FF00AA"));
            Assert.That(translucentBrush.Kind, Is.EqualTo(XamlSerializedKind.PropertyElement));
            Assert.That(translucentBrush.Text, Is.EqualTo("<SolidColorBrush Color=\"#FF00AA\" Opacity=\"0.5\"/>"));
            Assert.That(linearGradient.Kind, Is.EqualTo(XamlSerializedKind.PropertyElement));
            Assert.That(linearGradient.Text, Does.Contain("<LinearGradientBrush StartPoint=\"0%,0%\" EndPoint=\"100%,100%\">"));
            Assert.That(linearGradient.Text, Does.Contain("<GradientStop Offset=\"0\" Color=\"#FF0000\"/>"));
            Assert.That(radialGradient.Text, Does.Contain("<RadialGradientBrush"));
            Assert.That(radialGradient.Text, Does.Contain("RadiusX=\"50%\""));
            Assert.That(radialGradient.Text, Does.Contain("RadiusY=\"75%\""));
            Assert.That(conicGradient.Text, Does.Contain("<ConicGradientBrush Center=\"50%,50%\" Angle=\"45\">"));
        });
    }

    [Test]
    public void SerializeValue_TransformsEffectsShadowsEasingsAndGeometries()
    {
        var rotate = _serializer.SerializeValue(new RotateTransform(45, 10, 20));
        var scale = _serializer.SerializeValue(new ScaleTransform(1.5, 0.5));
        var translate = _serializer.SerializeValue(new TranslateTransform(12, -6));
        var skew = _serializer.SerializeValue(new SkewTransform(10, 5));
        var matrix = _serializer.SerializeValue(new MatrixTransform(Matrix.Identity));
        var group = _serializer.SerializeValue(new TransformGroup
        {
            Children = [new TranslateTransform(4, 8), new RotateTransform(90)],
        });

        var blur = _serializer.SerializeValue(new BlurEffect { Radius = 12 });
        var dropShadow = _serializer.SerializeValue(new DropShadowEffect
        {
            OffsetX = 2,
            OffsetY = 4,
            BlurRadius = 8,
            Color = Color.FromArgb(0x40, 0x00, 0x00, 0x00),
            Opacity = 0.8,
        });
        var directionShadow = _serializer.SerializeValue(new DropShadowDirectionEffect
        {
            Direction = 315,
            ShadowDepth = 5,
            BlurRadius = 10,
            Color = Colors.Black,
            Opacity = 0.5,
        });

        var shadows = new BoxShadows(
            new BoxShadow { OffsetX = 0, OffsetY = 2, Blur = 6, Spread = 0, Color = Color.FromArgb(0x33, 0, 0, 0) },
            [new BoxShadow { IsInset = true, OffsetX = 1, OffsetY = 1, Blur = 3, Spread = 0, Color = Colors.Red }]);
        var serializedShadows = _serializer.SerializeValue(shadows);

        var cubic = _serializer.SerializeValue(new CubicEaseOut());
        // Use object initializer to avoid Avalonia's SplineEasing ctor bug where Y2 overwrites Y1.
        var spline = _serializer.SerializeValue(new SplineEasing { X1 = 0.25, Y1 = 0.1, X2 = 0.25, Y2 = 1.0 });
        var spring = _serializer.SerializeValue(new SpringEasing(1.5, 200, 15, 2));

        var rectGeo = _serializer.SerializeValue(new RectangleGeometry(new Rect(0, 0, 20, 10)));
        var ellipseGeo = _serializer.SerializeValue(new EllipseGeometry(new Rect(2, 4, 12, 12)));
        var lineGeo = _serializer.SerializeValue(new LineGeometry(new Point(0, 0), new Point(10, 20)));

        Assert.Multiple(() =>
        {
            Assert.That(rotate.Text, Is.EqualTo("<RotateTransform Angle=\"45\" CenterX=\"10\" CenterY=\"20\"/>"));
            Assert.That(scale.Text, Is.EqualTo("<ScaleTransform ScaleX=\"1.5\" ScaleY=\"0.5\"/>"));
            Assert.That(translate.Text, Is.EqualTo("<TranslateTransform X=\"12\" Y=\"-6\"/>"));
            Assert.That(skew.Text, Is.EqualTo("<SkewTransform AngleX=\"10\" AngleY=\"5\"/>"));
            Assert.That(matrix.Text, Does.StartWith("<MatrixTransform Matrix=\"1,0,0,1,0,0\""));
            Assert.That(group.Text, Does.Contain("<TransformGroup>"));
            Assert.That(group.Text, Does.Contain("  <TranslateTransform X=\"4\" Y=\"8\"/>"));
            Assert.That(group.Text, Does.Contain("  <RotateTransform Angle=\"90\"/>"));

            Assert.That(blur.Text, Is.EqualTo("<BlurEffect Radius=\"12\"/>"));
            Assert.That(dropShadow.Text, Is.EqualTo("<DropShadowEffect OffsetX=\"2\" OffsetY=\"4\" BlurRadius=\"8\" Color=\"#40000000\" Opacity=\"0.8\"/>"));
            Assert.That(directionShadow.Text, Does.Contain("<DropShadowDirectionEffect Direction=\"315\" ShadowDepth=\"5\""));

            Assert.That(serializedShadows.Kind, Is.EqualTo(XamlSerializedKind.InlineAttribute));
            Assert.That(serializedShadows.Text, Is.EqualTo("0 2 6 0 #33000000, inset 1 1 3 0 #FF0000"));

            Assert.That(cubic.Text, Is.EqualTo("CubicEaseOut"));
            Assert.That(spline.Text, Is.EqualTo("0.25,0.1,0.25,1"));
            Assert.That(spring.Kind, Is.EqualTo(XamlSerializedKind.PropertyElement));
            Assert.That(spring.Text, Is.EqualTo("<SpringEasing Mass=\"1.5\" Stiffness=\"200\" Damping=\"15\" InitialVelocity=\"2\"/>"));

            Assert.That(rectGeo.Text, Is.EqualTo("<RectangleGeometry Rect=\"0,0,20,10\"/>"));
            Assert.That(ellipseGeo.Text, Is.EqualTo("<EllipseGeometry Rect=\"2,4,12,12\"/>"));
            Assert.That(lineGeo.Text, Is.EqualTo("<LineGeometry StartPoint=\"0,0\" EndPoint=\"10,20\"/>"));
        });
    }

    [Test]
    public void SerializeProperty_HandlesInlineAttachedPropertyElementAndUnsupported()
    {
        var inline = _serializer.SerializeProperty("Border", "Padding", new Thickness(12, 8));
        var attached = _serializer.SerializeProperty("Border", "Row", 2, isAttached: true, attachedOwnerType: typeof(Grid));
        var element = _serializer.SerializeProperty("Border", "Background", new SolidColorBrush(Colors.Black, 0.5));
        var unsupported = _serializer.SerializeProperty("Border", "Tag", new CustomUnserializableObject());

        Assert.Multiple(() =>
        {
            Assert.That(inline.Kind, Is.EqualTo(XamlSerializedKind.InlineAttribute));
            Assert.That(inline.Text, Is.EqualTo("Padding=\"12,8\""));
            Assert.That(attached.Kind, Is.EqualTo(XamlSerializedKind.InlineAttribute));
            Assert.That(attached.Text, Is.EqualTo("Grid.Row=\"2\""));
            Assert.That(element.Kind, Is.EqualTo(XamlSerializedKind.PropertyElement));
            Assert.That(element.Text, Is.EqualTo("<Border.Background>\n  <SolidColorBrush Color=\"#000000\" Opacity=\"0.5\"/>\n</Border.Background>"));
            Assert.That(unsupported.Kind, Is.EqualTo(XamlSerializedKind.Unsupported));
            Assert.That(unsupported.IsSupported, Is.False);
            Assert.That(unsupported.Reason, Is.Not.Null.And.Not.Empty);
        });
    }

    [Flags]
    private enum SampleFlags
    {
        None = 0,
        Alpha = 1,
        Gamma = 4,
    }

    private sealed class CustomUnserializableObject;
}
