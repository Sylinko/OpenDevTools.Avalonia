using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Views;
using OpenDevTools.Avalonia.Views.Elements;

namespace OpenDevTools.Avalonia.Tests.Views;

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

    [Test]
    public void FilterMatcher_InvalidatesBeforeNotifyAndNotifiesHasActiveFilter()
    {
        var matcher = new FilterMatcher { UseRegex = true, FilterText = "alpha" };
        Assert.That(matcher.Matches("alpha"), Is.True);

        var matchedDuringChanged = false;
        var sawHasActiveFilter = false;
        matcher.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FilterMatcher.FilterText))
            {
                matchedDuringChanged = matcher.Matches("alpha");
            }

            if (e.PropertyName == nameof(FilterMatcher.HasActiveFilter))
            {
                sawHasActiveFilter = true;
            }
        };

        matcher.FilterText = "beta";
        Assert.Multiple(() =>
        {
            Assert.That(matchedDuringChanged, Is.False);
            Assert.That(sawHasActiveFilter, Is.True);
        });
    }

    [Test]
    public void ShellSelectView_DeactivatesElementEventsWhenLeavingElementsTab()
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
            var hostButton = new Button { Content = "Host" };
            var hostWindow = new Window { Width = 200, Height = 120, Content = hostButton };
            var window = new DevToolsWindow(session);
            hostWindow.Show();
            try
            {
                var shell = window.ViewModel;
                shell.Elements.SelectTarget(hostButton);
                shell.Elements.SelectedDetailsTab = ElementsDetailsTab.Events;

                Assert.Multiple(() =>
                {
                    Assert.That(shell.Elements.IsViewActive, Is.True);
                    Assert.That(shell.Elements.CurrentEvents?.IsViewActive, Is.True);
                });

                shell.SelectView(DevToolsViewKind.Events);
                Assert.Multiple(() =>
                {
                    Assert.That(shell.Elements.IsViewActive, Is.False);
                    Assert.That(shell.Elements.CurrentEvents?.IsViewActive, Is.False);
                    Assert.That(shell.Events.IsViewActive, Is.True);
                });
            }
            finally
            {
                window.Close();
                hostWindow.Close();
            }
        });
    }
}
