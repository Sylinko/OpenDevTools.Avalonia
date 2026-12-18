using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using ClassicDiagnostics.Avalonia.Internals;
using ClassicDiagnostics.Avalonia.Services;

namespace ClassicDiagnostics.Avalonia.Tests.Services;

[TestFixture]
public class PopupFreezeServiceTests
{
    [Test]
    public void Close_WhenFreezeEnabled_CancelsHostPopupClosing()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var application = Application.Current;
            Assert.That(application, Is.Not.Null);
            if (application is null)
            {
                return;
            }

            var popup = new Popup { Child = new TextBlock { Text = "Host Popup" } };
            var window = new Window { Content = popup };
            window.Show();

            try
            {
                using var registry = new DevToolsRootRegistry(application);
                using var freezeService = new PopupFreezeService(registry);

                popup.Open();
                Assert.That(popup.IsOpen, Is.True);

                freezeService.IsFrozen = true;
                popup.Close();

                Assert.That(popup.IsOpen, Is.True);
                Assert.That(freezeService.FrozenPopupCount, Is.EqualTo(1));

                freezeService.IsFrozen = false;
                popup.Close();
                Assert.That(popup.IsOpen, Is.False);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void Close_WhenFreezeDisabled_AllowsPopupClosing()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var application = Application.Current;
            Assert.That(application, Is.Not.Null);
            if (application is null)
            {
                return;
            }

            var popup = new Popup { Child = new TextBlock { Text = "Normal Popup" } };
            var window = new Window { Content = popup };
            window.Show();

            try
            {
                using var registry = new DevToolsRootRegistry(application);
                using var freezeService = new PopupFreezeService(registry);

                popup.Open();
                Assert.That(popup.IsOpen, Is.True);

                popup.Close();
                Assert.That(popup.IsOpen, Is.False);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void Close_WhenPopupBelongsToDevTools_DoesNotCancelClosing()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var application = Application.Current;
            Assert.That(application, Is.Not.Null);
            if (application is null)
            {
                return;
            }

            var popup = new Popup { Child = new TextBlock { Text = "DevTools Popup" } };
            var devWindow = new TestDevToolsWindow { Content = popup };
            devWindow.Show();

            try
            {
                using var registry = new DevToolsRootRegistry(application);
                using var freezeService = new PopupFreezeService(registry);
                freezeService.IsFrozen = true;

                popup.Open();
                Assert.That(popup.IsOpen, Is.True);

                popup.Close();
                Assert.That(popup.IsOpen, Is.False);
            }
            finally
            {
                devWindow.Close();
            }
        });
    }

    private sealed class TestDevToolsWindow : Window, IDevToolsRoot
    {
    }
}