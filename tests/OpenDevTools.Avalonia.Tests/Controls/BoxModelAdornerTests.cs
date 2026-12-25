using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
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

    [Test]
    public void ResolveBoxModel_AndComputeInnerBoxRects_SupportContentPresenterAndUseFullBounds()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var presenter = new ContentPresenter
            {
                Width = 120,
                Height = 60,
                Margin = new Thickness(4, 6, 8, 10),
                BorderThickness = new Thickness(2),
                Padding = new Thickness(5, 7, 9, 11),
                IsHitTestVisible = false,
                Content = "Sample",
            };

            var (margin, border, padding) = BoxModelAdorner.ResolveBoxModel(presenter);
            var (paddingRect, contentRect) = BoxModelAdorner.ComputeInnerBoxRects(
                new Rect(0, 0, 120, 60),
                border,
                padding);

            var window = new Window { Width = 300, Height = 200, Content = presenter };
            var adorner = new BoxModelAdorner();
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                adorner.Attach(presenter, sourceLocation: null, hitIndex: 1, hitCount: 1);
                Dispatcher.UIThread.RunJobs();

                using var bitmap = new RenderTargetBitmap(new PixelSize(300, 200), new Vector(96, 96));
                bitmap.Render(window);
            }
            finally
            {
                adorner.Detach();
                window.Close();
            }

            Assert.Multiple(() =>
            {
                Assert.That(margin, Is.EqualTo(new Thickness(4, 6, 8, 10)));
                Assert.That(border, Is.EqualTo(new Thickness(2)));
                Assert.That(padding, Is.EqualTo(new Thickness(5, 7, 9, 11)));
                Assert.That(paddingRect, Is.EqualTo(new Rect(2, 2, 116, 56)));
                Assert.That(contentRect, Is.EqualTo(new Rect(7, 9, 102, 38)));
            });
        });
    }
}