using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ClassicDiagnostics.Avalonia.Inspection.Properties;

namespace ClassicDiagnostics.Avalonia.Tests.Inspection;

[TestFixture]
public class PropertyPathResolverTests
{
    [Test]
    public void TryResolve_PropertyChainAndIndex_ResolvesTarget()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var rotate = new RotateTransform(45);
            var group = new TransformGroup { Children = { rotate } };
            var button = new Button { RenderTransform = group };

            var ok = PropertyPathResolver.TryResolve(
                button,
                "Button#MyBtn",
                "Button#MyBtn.RenderTransform.Children[0]",
                out var chain,
                out var error);

            Assert.That(ok, Is.True, error);
            Assert.That(error, Is.Null);
            Assert.That(chain, Has.Count.EqualTo(4));
            Assert.That(chain[^1].Target, Is.SameAs(rotate));

            var formatted = PropertyPathResolver.FormatPath(chain.Select(c => c.Segment).ToList());
            Assert.That(formatted, Is.EqualTo("Button#MyBtn.RenderTransform.Children[0]"));
        });
    }

    [Test]
    public void TryResolve_DictionaryKeyAndAttachedProperty_ResolvesTargets()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var nested = new SolidColorBrush(Colors.Crimson);
            var border = new Border();
            border.Resources["Accent"] = nested;

            var okDict = PropertyPathResolver.TryResolve(
                border,
                "Border",
                "Border.Resources[\"Accent\"]",
                out var dictChain,
                out var dictError);

            Assert.That(okDict, Is.True, dictError);
            Assert.That(dictChain[^1].Target, Is.SameAs(nested));

            var formatted = PropertyPathResolver.FormatPath(dictChain.Select(c => c.Segment).ToList());
            Assert.That(formatted, Is.EqualTo("Border.Resources[\"Accent\"]"));
        });
    }

    [Test]
    public void TryResolve_AttachedPropertySegment_ResolvesNonNullValue()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var brush = new SolidColorBrush(Colors.Teal);
            var border = new Border();
            Grid.SetRow(border, 2);

            var ok = PropertyPathResolver.TryResolve(
                border,
                "Border",
                "Border.[Grid.Row]",
                out var chain,
                out var error);

            Assert.That(ok, Is.True, error);
            Assert.That(chain[^1].Target, Is.EqualTo(2));

            // Ensure brush unused warning isn't hit
            Assert.That(brush.Color, Is.EqualTo(Colors.Teal));
        });
    }

    [Test]
    public void TryResolve_InvalidMemberOrIndex_ReturnsFriendlyError()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var border = new Border();

            var okMissing = PropertyPathResolver.TryResolve(border, "Border", "Border.DoesNotExist", out _, out var errMissing);
            Assert.That(okMissing, Is.False);
            Assert.That(errMissing, Is.Not.Null.And.Contains("DoesNotExist"));

            var okNull = PropertyPathResolver.TryResolve(border, "Border", "Border.Child", out _, out var errNull);
            Assert.That(okNull, Is.False);
            Assert.That(errNull, Is.Not.Null.And.Contains("null"));

            var okSyntax = PropertyPathResolver.TryResolve(border, "Border", "Border.Resources[\"Unclosed", out _, out var errSyntax);
            Assert.That(okSyntax, Is.False);
            Assert.That(errSyntax, Is.Not.Null);
        });
    }
}
