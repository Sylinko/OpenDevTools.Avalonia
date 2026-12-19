using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ClassicDiagnostics.Avalonia.Controls;
using ClassicDiagnostics.Avalonia.Services;
using ClassicDiagnostics.Avalonia.Views;
using ClassicDiagnostics.Avalonia.Views.Elements;

namespace ClassicDiagnostics.Avalonia.Tests.Views;

[TestFixture]
public class ElementsViewSearchTests
{
    [Test]
    public void OpenAndFocusSearch_OpensBarAndFocusesTreeSearchBox()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
            var window = new DevToolsWindow(session)
            {
                Width = 1000,
                Height = 640,
            };
            window.Show();
            try
            {
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var elementsView = window.GetVisualDescendants().OfType<ElementsView>().FirstOrDefault();
                Assert.That(elementsView, Is.Not.Null);
                if (elementsView is null)
                {
                    return;
                }

                var searchBox = elementsView.FindControl<FilterTextBox>("TreeSearchBox");
                Assert.That(searchBox, Is.Not.Null, "Source-generated x:Name field TreeSearchBox must be populated.");
                Assert.That(elementsView.ViewModel?.IsSearchOpen, Is.False);

                elementsView.OpenAndFocusSearch();
                Assert.That(elementsView.ViewModel?.IsSearchOpen, Is.True);

                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                Assert.That(searchBox?.IsVisible, Is.True);
                Assert.That(searchBox?.IsKeyboardFocusWithin, Is.True, "TreeSearchBox should receive keyboard focus when opened.");
            }
            finally
            {
                window.Close();
            }
        });
    }
}
