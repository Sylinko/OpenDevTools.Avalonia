using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using ClassicDiagnostics.Avalonia.Inspection.Properties;
using ClassicDiagnostics.Avalonia.Views.Elements.Properties.Editors;

namespace ClassicDiagnostics.Avalonia.Tests.Inspection;

[TestFixture]
public class SpecializedPropertyEditorsTests
{
    public abstract class CustomBase;

    public sealed class CustomDerivedA : CustomBase;

    private sealed class RichTarget
    {
        public Color AccentColor { get; set; } = Colors.CornflowerBlue;

        public IBrush Fill { get; set; } = new SolidColorBrush(Colors.Crimson);

        public ITransform Transform { get; set; } = new RotateTransform(30);

        public IEasing? Easing { get; set; } = EasingEditorProvider.CreateDefaultSpring();

        public BoxShadows Shadows { get; set; } = BoxShadows.Parse("0 4 12 0 #44000000");

        public IEffect? Effect { get; set; } = new BlurEffect { Radius = 6 };

        public Geometry? ClipGeometry { get; set; } = Geometry.Parse("M 0,0 L 40,0 L 20,40 Z");

        public CustomBase? CustomItem { get; set; }
    }

    [Test]
    public void Registry_ResolvesAllSpecializedProvidersAndInstantiatesInlineAndFlyout()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var registry = PropertyEditorRegistry.CreateDefault();
            var target = new RichTarget();
            using var explorer = new PropertiesExplorerViewModel(
                target,
                "RichTarget",
                registry,
                NullPropertyMutationRecorder.Instance,
                [],
                () => false);

            var pane = explorer.NavigationFrames[0];

            var expectations = new (string Name, Type ProviderType)[]
            {
                (nameof(RichTarget.AccentColor), typeof(BrushEditorProvider)),
                (nameof(RichTarget.Fill), typeof(BrushEditorProvider)),
                (nameof(RichTarget.Transform), typeof(TransformEditorProvider)),
                (nameof(RichTarget.Easing), typeof(EasingEditorProvider)),
                (nameof(RichTarget.Shadows), typeof(BoxShadowsEditorProvider)),
                (nameof(RichTarget.Effect), typeof(EffectEditorProvider)),
                (nameof(RichTarget.ClipGeometry), typeof(GeometryEditorProvider)),
                (nameof(RichTarget.CustomItem), typeof(PolymorphicTypeSwitcherEditorProvider)),
            };

            foreach (var (name, expectedType) in expectations)
            {
                var entry = pane.VisibleEntries.First(e => e.Name == name);
                var provider = registry.Resolve(entry);
                Assert.That(provider, Is.InstanceOf(expectedType), $"Unexpected provider for {name}");

                var context = new PropertyEditorContext(
                    entry,
                    explorer,
                    () => { },
                    v => (entry.TrySetValue(v, out var err), err));

                var inlineEditor = provider.CreateInlineEditor(context);
                Assert.That(inlineEditor.ValueControl, Is.Not.Null, $"Inline view null for {name}");
                Assert.That(provider.CreateFlyoutEditor(context), Is.Not.Null, $"Flyout editor null for {name}");
            }
        });
    }

    [Test]
    public void EasingDefaults_PreserveDistinctSplineY1Y2AndProduceFiniteSpringProgress()
    {
        var spline = EasingEditorProvider.CreateDefaultSpline();
        Assert.That(spline.Y1, Is.EqualTo(0.1).Within(0.0001));
        Assert.That(spline.Y2, Is.EqualTo(1.0).Within(0.0001));
        Assert.That(double.IsFinite(spline.Ease(0.5)), Is.True);

        var spring = EasingEditorProvider.CreateDefaultSpring();
        Assert.That(spring.Mass, Is.GreaterThan(0));
        Assert.That(spring.Stiffness, Is.GreaterThan(0));
        Assert.That(double.IsFinite(spring.Ease(0.5)), Is.True);

        var catalogEasing = TypeInstantiationCatalog.GetOptionsFor(typeof(IEasing));
        var catalogSpline = catalogEasing.First(o => o.Type == typeof(SplineEasing)).Factory() as SplineEasing;
        Assert.That(catalogSpline, Is.Not.Null);
        Assert.That(catalogSpline?.Y1, Is.Not.EqualTo(catalogSpline?.Y2));

        var catalogSpring = catalogEasing.First(o => o.Type == typeof(SpringEasing)).Factory() as SpringEasing;
        Assert.That(catalogSpring, Is.Not.Null);
        Assert.That(double.IsFinite(catalogSpring?.Ease(0.5) ?? double.NaN), Is.True);
    }

    [Test]
    public void AvaloniaControls_ResolveSpecializedEditorsAndCommitMutations()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var registry = PropertyEditorRegistry.CreateDefault();
            var border = new Border
            {
                Background = new SolidColorBrush(Colors.Blue),
                RenderTransform = new RotateTransform(15),
                BoxShadow = BoxShadows.Parse("0 2 6 0 #33000000"),
                Effect = new BlurEffect { Radius = 4 },
                Clip = Geometry.Parse("M 0,0 L 10,10 Z"),
            };

            using var explorer = new PropertiesExplorerViewModel(
                border,
                "Border",
                registry,
                NullPropertyMutationRecorder.Instance,
                [],
                () => false);

            var pane = explorer.NavigationFrames[0];
            Assert.That(registry.Resolve(pane.VisibleEntries.First(e => e.Name == nameof(Border.Background))), Is.InstanceOf<BrushEditorProvider>());
            Assert.That(registry.Resolve(pane.VisibleEntries.First(e => e.Name == nameof(Visual.RenderTransform))), Is.InstanceOf<TransformEditorProvider>());
            Assert.That(registry.Resolve(pane.VisibleEntries.First(e => e.Name == nameof(Border.BoxShadow))), Is.InstanceOf<BoxShadowsEditorProvider>());
            Assert.That(registry.Resolve(pane.VisibleEntries.First(e => e.Name == nameof(Visual.Effect))), Is.InstanceOf<EffectEditorProvider>());
            Assert.That(registry.Resolve(pane.VisibleEntries.First(e => e.Name == nameof(Visual.Clip))), Is.InstanceOf<GeometryEditorProvider>());

            // Switching Brush -> Linear -> Null commits cleanly.
            var bgEntry = pane.VisibleEntries.First(e => e.Name == nameof(Border.Background));
            Assert.That(bgEntry.TrySetValue(new LinearGradientBrush
            {
                GradientStops = [new GradientStop(Colors.Red, 0), new GradientStop(Colors.Yellow, 1)],
            }, out _), Is.True);
            Assert.That(border.Background, Is.InstanceOf<LinearGradientBrush>());

            Assert.That(bgEntry.TrySetValue(null, out _), Is.True);
            Assert.That(border.Background, Is.Null);

            // Ensure derived custom type is discovered cleanly by TypeInstantiationCatalog.
            var customOpts = TypeInstantiationCatalog.GetOptionsFor(typeof(CustomBase));
            Assert.That(customOpts.Any(o => o.Type == typeof(CustomDerivedA)), Is.True);
        });
    }
}
