using Avalonia;
using Avalonia.Controls;
using ClassicDiagnostics.Avalonia.Inspection.Trees;
using ClassicDiagnostics.Avalonia.Services;

namespace ClassicDiagnostics.Avalonia.Tests.Inspection;

[TestFixture]
public class ElementTreeTests
{
    [Test]
    public void LogicalTree_WhenChildAddedAndRemoved_UpdatesAutomatically()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var application = Application.Current;
            Assert.That(application, Is.Not.Null);
            if (application is null)
            {
                return;
            }

            var panel = new StackPanel();
            using var registry = new DevToolsRootRegistry(application);
            var window = new Window { Content = panel };
            window.Show();

            try
            {
                using var root = new ElementTreeNode(application, null, ElementsTreeMode.Logical, registry);

                var panelNode = root.FindOrExpandNodeForTarget(panel);
                Assert.That(panelNode, Is.Not.Null);
                if (panelNode is null)
                {
                    return;
                }

                panelNode.EnsureChildrenInitialized();
                Assert.That(panelNode.Children, Is.Empty);

                var button = new Button { Name = "DynamicBtn" };
                panel.Children.Add(button);

                Assert.That(panelNode.Children, Has.Count.EqualTo(1));
                Assert.That(panelNode.Children[0].Target, Is.SameAs(button));
                Assert.That(panelNode.Children[0].ElementName, Is.EqualTo("DynamicBtn"));

                panel.Children.Remove(button);
                Assert.That(panelNode.Children, Is.Empty);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void VisualTree_WhenChildAdded_UpdatesAutomatically()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var application = Application.Current;
            Assert.That(application, Is.Not.Null);
            if (application is null)
            {
                return;
            }

            var panel = new StackPanel();
            using var registry = new DevToolsRootRegistry(application);
            var window = new Window { Content = panel };
            window.Show();

            try
            {
                using var root = new ElementTreeNode(application, null, ElementsTreeMode.Visual, registry);

                var panelNode = root.FindOrExpandNodeForTarget(panel);
                Assert.That(panelNode, Is.Not.Null);
                if (panelNode is null)
                {
                    return;
                }

                panelNode.EnsureChildrenInitialized();
                var textBlock = new TextBlock { Text = "Hello" };
                panel.Children.Add(textBlock);

                Assert.That(panelNode.Children.Any(n => ReferenceEquals(n.Target, textBlock)), Is.True);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void HybridTree_IncludesTemplateVisualChildrenMarkedAsTemplatePart()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var application = Application.Current;
            Assert.That(application, Is.Not.Null);
            if (application is null)
            {
                return;
            }

            var button = new Button { Content = "Click Me" };
            using var registry = new DevToolsRootRegistry(application);
            var window = new Window { Content = button };
            window.Show();
            window.UpdateLayout();

            try
            {
                using var root = new ElementTreeNode(application, null, ElementsTreeMode.Hybrid, registry);

                var buttonNode = root.FindOrExpandNodeForTarget(button);
                Assert.That(buttonNode, Is.Not.Null);
                if (buttonNode is null)
                {
                    return;
                }

                buttonNode.EnsureChildrenInitialized();
                Assert.That(buttonNode.Children.Any(c => c.IsTemplatePart), Is.True);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void SelectVisual_ExpandsAncestorsAndSelectsMatchingNode()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var application = Application.Current;
            Assert.That(application, Is.Not.Null);
            if (application is null)
            {
                return;
            }

            var targetText = new TextBlock { Name = "DeepTarget", Text = "Deep" };
            var inner = new Border { Child = targetText };
            var outer = new StackPanel { Children = { inner } };
            using var registry = new DevToolsRootRegistry(application);
            var window = new Window { Content = outer };
            window.Show();

            try
            {
                using var root = new ElementTreeNode(application, null, ElementsTreeMode.Visual, registry);

                var found = root.FindOrExpandNodeForTarget(targetText);
                Assert.That(found, Is.Not.Null);
                Assert.That(found?.Target, Is.SameAs(targetText));
            }
            finally
            {
                window.Close();
            }
        });
    }
}