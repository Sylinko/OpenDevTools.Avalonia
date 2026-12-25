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
    public void FilterMatcher_RegexTimeout_TripsCircuitBreakerAndResetsOnPatternChange()
    {
        var matcher = new FilterMatcher { UseRegex = true, FilterText = @"^(a+)+$" };
        var evilInput = new string('a', 40) + "!";

        Assert.That(matcher.Matches(evilInput), Is.False);
        Assert.That(matcher.HasRegexError, Is.True);

        // Subsequent calls must short-circuit immediately without retrying the timed-out regex.
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 50; i++)
        {
            Assert.That(matcher.Matches(evilInput), Is.False);
        }

        sw.Stop();
        Assert.That(sw.ElapsedMilliseconds, Is.LessThan(50));

        // Changing the pattern resets the circuit breaker.
        matcher.FilterText = "hello";
        Assert.Multiple(() =>
        {
            Assert.That(matcher.HasRegexError, Is.False);
            Assert.That(matcher.Matches("say hello"), Is.True);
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

    [Test]
    public void DeepTreeSearch_FindsNodeDeeperThan16Levels_WithoutExpandingUnrelatedSibling()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var leaf = new TextBlock { Name = "DeepLeaf", Text = "FindMe" };
            Control current = leaf;
            for (var i = 0; i < 22; i++)
            {
                current = new Border { Child = current };
            }

            var unrelatedBranch = new Border { Child = new Border { Child = new TextBlock { Text = "Other" } } };
            var rootPanel = new StackPanel { Children = { unrelatedBranch, current } };
            using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
            var hostWindow = new Window { Width = 300, Height = 200, Content = rootPanel };
            hostWindow.Show();
            hostWindow.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            using var elementsVm = new ElementsViewModel(session);
            try
            {
                elementsVm.TreeFilter.FilterText = "#DeepLeaf";
                using (Assert.EnterMultipleScope())
                {
                    Assert.That(elementsVm.FindStatusText, Is.EqualTo("1/1"));
                    Assert.That(elementsVm.SelectedNode?.Target, Is.SameAs(leaf));
                }

                var hostNode = elementsVm.RootNodes[0].Children.FirstOrDefault(n => ReferenceEquals(n.Target, hostWindow));
                Assert.That(hostNode, Is.Not.Null);
                var unrelatedNode = hostNode?.Children
                    .SelectMany(static c => c.Children)
                    .FirstOrDefault(n => ReferenceEquals(n.Target, unrelatedBranch));
                if (unrelatedNode is not null)
                {
                    Assert.That(unrelatedNode.IsExpanded, Is.False);
                }
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }
}
