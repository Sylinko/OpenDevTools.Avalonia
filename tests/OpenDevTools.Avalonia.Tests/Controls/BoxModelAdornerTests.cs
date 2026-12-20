using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Internals;

namespace OpenDevTools.Avalonia.Tests.Controls;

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

    [Test]
    public void BoxModelAdorner_IsIsolatedFromHostEventsEvenWhenAttachedToHostWindow()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var content = new Border { Width = 100, Height = 50 };
            var hostWindow = new Window
            {
                Width = 300,
                Height = 200,
                Content = content,
            };
            var adorner = new BoxModelAdorner();
            try
            {
                hostWindow.Show();
                Dispatcher.UIThread.RunJobs();
                hostWindow.UpdateLayout();

                adorner.Attach(content, null, 0, 0);
                Dispatcher.UIThread.RunJobs();

                Assert.Multiple(() =>
                {
                    Assert.That(AvaloniaInternals.IsHostEventTarget(adorner), Is.False);
                    Assert.That(AvaloniaInternals.DoesBelongToDevTools(adorner), Is.True);
                });
            }
            finally
            {
                adorner.Detach();
                hostWindow.Close();
            }
        });
    }
}