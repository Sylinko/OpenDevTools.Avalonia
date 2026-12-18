using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using ClassicDiagnostics.Avalonia.Controls;

namespace ClassicDiagnostics.Avalonia.Tests.Controls;

[TestFixture]
public class BoxModelAdornerTests
{
    [Test]
    public void Attach_WhenTargetIsTopLevelWindow_DoesNotSetSelfAsAdornedElement()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var window = new Window
            {
                Width = 400,
                Height = 300,
                Content = new Border { Width = 100, Height = 100 },
            };
            window.Show();
            window.UpdateLayout();

            var adorner = new BoxModelAdorner();
            try
            {
                adorner.Attach(window, sourceLocation: null, hitIndex: 1, hitCount: 1);
                Assert.That(AdornerLayer.GetAdornedElement(adorner), Is.Null);
                Assert.That(adorner.Parent, Is.Not.Null);
            }
            finally
            {
                adorner.Detach();
                window.Close();
            }
        });
    }
}