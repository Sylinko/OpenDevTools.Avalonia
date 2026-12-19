using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using ClassicDiagnostics.Avalonia.Controls;

namespace ClassicDiagnostics.Avalonia.Tests.Controls;

[TestFixture]
public class ControlGroupAndAdaptiveBarTests
{
    [Test]
    public void ControlGroup_MergesBordersAndAssignsEndRadii_AndUpdatesOnVisibilityChange()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var group = new ControlGroup
            {
                Orientation = Orientation.Horizontal,
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1),
            };

            var first = new ToggleButton { Content = "A" };
            var middle = new ToggleButton { Content = "B" };
            var last = new ToggleButton { Content = "C" };

            group.Children.Add(first);
            group.Children.Add(middle);
            group.Children.Add(last);

            var window = new Window { Content = group };
            window.Show();
            try
            {
                Assert.That(first.Margin, Is.EqualTo(new Thickness(0)));
                Assert.That(first.CornerRadius, Is.EqualTo(new CornerRadius(4, 0, 0, 4)));

                Assert.That(middle.Margin, Is.EqualTo(new Thickness(-1, 0, 0, 0)));
                Assert.That(middle.CornerRadius, Is.EqualTo(new CornerRadius(0)));

                Assert.That(last.Margin, Is.EqualTo(new Thickness(-1, 0, 0, 0)));
                Assert.That(last.CornerRadius, Is.EqualTo(new CornerRadius(0, 4, 4, 0)));

                // Hide last -> middle becomes the new right end cap.
                last.IsVisible = false;
                Assert.That(middle.CornerRadius, Is.EqualTo(new CornerRadius(0, 4, 4, 0)));

                // Hide middle -> first becomes single item with full radius.
                middle.IsVisible = false;
                Assert.That(first.CornerRadius, Is.EqualTo(new CornerRadius(4)));

                // Re-attach lifecycle preserves listeners.
                window.Content = null;
                window.Content = group;
                window.UpdateLayout();

                last.IsVisible = true;
                Assert.That(first.CornerRadius, Is.EqualTo(new CornerRadius(4, 0, 0, 4)));
                Assert.That(last.CornerRadius, Is.EqualTo(new CornerRadius(0, 4, 4, 0)));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void AdaptiveBar_TogglesCompactWithHysteresis_WithoutOscillation()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var bar = new AdaptiveBar
            {
                CompactThreshold = 320,
                CompactHysteresis = 12,
            };

            // Unmeasured width (<= 0) must not flip into compact.
            bar.UpdateCompactForWidth(0);
            Assert.That(bar.IsCompact, Is.False);
            Assert.That(bar.Classes.Contains(":compact"), Is.False);

            // Above threshold stays expanded.
            bar.UpdateCompactForWidth(340);
            Assert.That(bar.IsCompact, Is.False);

            // Below threshold enters compact.
            bar.UpdateCompactForWidth(319);
            Assert.That(bar.IsCompact, Is.True);
            Assert.That(bar.Classes.Contains(":compact"), Is.True);

            // Inside hysteresis band [320, 332) MUST stay compact (prevents oscillation).
            bar.UpdateCompactForWidth(320);
            Assert.That(bar.IsCompact, Is.True);
            bar.UpdateCompactForWidth(331);
            Assert.That(bar.IsCompact, Is.True);

            // Reaching threshold + hysteresis exits compact.
            bar.UpdateCompactForWidth(332);
            Assert.That(bar.IsCompact, Is.False);
            Assert.That(bar.Classes.Contains(":compact"), Is.False);
        });
    }
}
