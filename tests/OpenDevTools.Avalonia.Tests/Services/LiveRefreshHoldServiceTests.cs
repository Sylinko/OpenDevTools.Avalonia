using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Styles;
using OpenDevTools.Avalonia.Inspection.Trees;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.Events;
using OpenDevTools.Avalonia.Services.SourceMapping;
using OpenDevTools.Avalonia.Views;
using OpenDevTools.Avalonia.Views.Elements;
using OpenDevTools.Avalonia.Views.Events;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

namespace OpenDevTools.Avalonia.Tests.Services;

[TestFixture]
public class LiveRefreshHoldServiceTests
{
    private static void WithSession(bool recorderEnabled, Action<DevToolsSession> action)
    {
        AvaloniaTestFixture.RunWithSession(
            action,
            new DevToolsOptions
            {
                PersistSettings = false,
                EventRecorder = new EventRecorderOptions { Enabled = recorderEnabled },
            });
    }

    [Test]
    public void DevToolsWindow_PureControlKeyHold_TogglesRefreshHold_AndIgnoresCompoundModifiers()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            WithSession(
                recorderEnabled: false,
                session =>
                {
                    var window = new DevToolsWindow(session)
                    {
                        Width = 800,
                        Height = 600,
                    };
                    window.Show();
                    try
                    {
                        window.UpdateLayout();
                        Assert.That(session.RefreshHold.IsHeld, Is.False);

                        // Pure LeftCtrl press holds refresh.
                        window.RaiseEvent(
                            new KeyEventArgs
                            {
                                RoutedEvent = InputElement.KeyDownEvent,
                                Key = Key.LeftCtrl,
                                KeyModifiers = KeyModifiers.None,
                            });
                        Assert.That(session.RefreshHold.IsHeld, Is.True);

                        // LeftCtrl release ends hold.
                        window.RaiseEvent(
                            new KeyEventArgs
                            {
                                RoutedEvent = InputElement.KeyUpEvent,
                                Key = Key.LeftCtrl,
                                KeyModifiers = KeyModifiers.None,
                            });
                        Assert.That(session.RefreshHold.IsHeld, Is.False);

                        // Adding Shift while holding Ctrl immediately releases hold.
                        window.RaiseEvent(
                            new KeyEventArgs
                            {
                                RoutedEvent = InputElement.KeyDownEvent,
                                Key = Key.RightCtrl,
                                KeyModifiers = KeyModifiers.None,
                            });
                        Assert.That(session.RefreshHold.IsHeld, Is.True);

                        window.RaiseEvent(
                            new KeyEventArgs
                            {
                                RoutedEvent = InputElement.KeyDownEvent,
                                Key = Key.LeftShift,
                                KeyModifiers = KeyModifiers.Control,
                            });
                        Assert.That(session.RefreshHold.IsHeld, Is.False);

                        // Pressing Ctrl while Shift is already held does not engage hold.
                        window.RaiseEvent(
                            new KeyEventArgs
                            {
                                RoutedEvent = InputElement.KeyDownEvent,
                                Key = Key.LeftCtrl,
                                KeyModifiers = KeyModifiers.Shift,
                            });
                        Assert.That(session.RefreshHold.IsHeld, Is.False);

                        // Self-healing guard releases hold on pointer movement without Ctrl modifier.
                        window.RaiseEvent(
                            new KeyEventArgs
                            {
                                RoutedEvent = InputElement.KeyDownEvent,
                                Key = Key.LeftCtrl,
                                KeyModifiers = KeyModifiers.None,
                            });
                        Assert.That(session.RefreshHold.IsHeld, Is.True);

                        var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
                        window.RaiseEvent(
                            new PointerEventArgs(
                                InputElement.PointerMovedEvent,
                                window,
                                pointer,
                                window,
                                new Point(10, 10),
                                timestamp: 1,
                                PointerPointProperties.None,
                                KeyModifiers.None));
                        Assert.That(session.RefreshHold.IsHeld, Is.False);

                        // Closing the window always releases hold.
                        window.RaiseEvent(
                            new KeyEventArgs
                            {
                                RoutedEvent = InputElement.KeyDownEvent,
                                Key = Key.LeftCtrl,
                                KeyModifiers = KeyModifiers.None,
                            });
                        Assert.That(session.RefreshHold.IsHeld, Is.True);
                    }
                    finally
                    {
                        window.Close();
                    }

                    Assert.That(session.RefreshHold.IsHeld, Is.False);
                });
        });
    }

    [Test]
    public void EventsViewModel_AndElementEventsViewModel_DeferLiveRefreshWhileHeld_AndFlushOnRelease()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            WithSession(
                recorderEnabled: true,
                session =>
                {
                    var button = new Button { Name = "TargetButton" };
                    var hostWindow = new Window { Content = button, Width = 300, Height = 200 };
                    hostWindow.Show();
                    try
                    {
                        hostWindow.UpdateLayout();
                        session.EventRecorder.SetDevToolsWindowOpen(true);
                        session.EventRecorder.SyncRegisteredEvents();
                        session.EventRecorder.Clear();

                        using var eventsVm = new EventsViewModel(session, () => null, _ => { })
                        {
                            IsViewActive = true,
                        };
                        using var elementEventsVm = new ElementEventsViewModel(button, session, () => null, _ => { }, null);

                        eventsVm.RefreshNow();
                        elementEventsVm.RefreshNow();
                        var initialGlobalCount = eventsVm.FilteredEvents.Count;
                        var initialElementCount = elementEventsVm.Events.Count;
                        var initialRecorderCount = session.EventRecorder.Count;

                        session.RefreshHold.SetHeld(true);

                        var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
                        button.RaiseEvent(
                            new PointerPressedEventArgs(
                                button,
                                pointer,
                                hostWindow,
                                new Point(10, 10),
                                timestamp: 10,
                                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                                KeyModifiers.None));
                        Dispatcher.UIThread.RunJobs();

                        Assert.Multiple(() =>
                        {
                            Assert.That(session.EventRecorder.Count, Is.GreaterThan(initialRecorderCount));
                            Assert.That(eventsVm.FilteredEvents.Count, Is.EqualTo(initialGlobalCount));
                            Assert.That(elementEventsVm.Events.Count, Is.EqualTo(initialElementCount));
                        });

                        session.RefreshHold.SetHeld(false);
                        Dispatcher.UIThread.RunJobs();

                        Assert.Multiple(() =>
                        {
                            Assert.That(eventsVm.FilteredEvents.Count, Is.GreaterThan(initialGlobalCount));
                            Assert.That(elementEventsVm.Events.Count, Is.GreaterThan(initialElementCount));
                        });
                    }
                    finally
                    {
                        hostWindow.Close();
                    }
                });
        });
    }

    [Test]
    public void PropertyPaneViewModel_DefersAllPropertyAndCollectionRefreshesWhileHeld_AndFlushesOnRelease()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var hold = new LiveRefreshHoldService();
            var border = new Border { Width = 100 };
            using var explorer = new PropertiesExplorerViewModel(
                border,
                "Border",
                DefaultPropertyEditorRegistry.Create(),
                NullPropertyMutationRecorder.Instance,
                [],
                () => false,
                refreshHold: hold);
            var pane = explorer.NavigationFrames[0];
            var widthEntry = pane.VisibleEntries.First(e => e.Name == nameof(Border.Width));
            var opacityEntry = pane.VisibleEntries.First(e => e.Name == nameof(Border.Opacity));
            Assert.That(widthEntry.Value, Is.EqualTo(100.0));

            pane.BeginEditing(opacityEntry);
            hold.SetHeld(true);

            border.Width = 240;
            border.Opacity = 0.25;
            pane.ProcessPendingRefreshes();
            Assert.Multiple(() =>
            {
                Assert.That(widthEntry.Value, Is.EqualTo(100.0));
                Assert.That(opacityEntry.Value, Is.EqualTo(1.0));
            });

            // Releasing Ctrl flushes non-edited properties while keeping the actively edited entry frozen.
            hold.SetHeld(false);
            Assert.Multiple(() =>
            {
                Assert.That(widthEntry.Value, Is.EqualTo(240.0));
                Assert.That(opacityEntry.Value, Is.EqualTo(1.0));
            });

            pane.EndEditing(opacityEntry);
            Assert.That(opacityEntry.Value, Is.EqualTo(0.25));

            // Collection rebuilds are also deferred until hold release.
            var items = new ObservableCollection<string> { "One" };
            using var listExplorer = new PropertiesExplorerViewModel(
                items,
                "Items",
                DefaultPropertyEditorRegistry.Create(),
                NullPropertyMutationRecorder.Instance,
                [],
                () => false,
                refreshHold: hold);
            var listPane = listExplorer.NavigationFrames[0];
            Assert.That(listPane.VisibleEntries.Count(e => e.Kind == PropertyEntryKind.CollectionItem), Is.EqualTo(1));

            hold.SetHeld(true);
            items.Add("Two");
            listPane.ProcessPendingRefreshes();
            Assert.That(listPane.VisibleEntries.Count(e => e.Kind == PropertyEntryKind.CollectionItem), Is.EqualTo(1));

            hold.SetHeld(false);
            Assert.That(listPane.VisibleEntries.Count(e => e.Kind == PropertyEntryKind.CollectionItem), Is.EqualTo(2));
        });
    }

    [Test]
    public void ElementStylesAndLayoutViewModels_DeferUpdatesWhileHeld_AndFlushOnRelease()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var hold = new LiveRefreshHoldService();
            var border = new Border { Margin = new Thickness(4), Width = 100 };
            var locator = new CompositeSourceLocator([]);

            using var stylesVm = new ElementStylesViewModel(border, locator, null, _ => { }, refreshHold: hold);
            using var layoutVm = new ElementLayoutViewModel(border, refreshHold: hold);

            Assert.That(stylesVm.Classes.Any(c => c.Name == "held-class"), Is.False);
            Assert.That(layoutVm.MarginThickness, Is.EqualTo(new Thickness(4)));

            hold.SetHeld(true);
            border.Classes.Add("held-class");
            border.Margin = new Thickness(20);
            border.Width = 220;
            Dispatcher.UIThread.RunJobs();

            Assert.Multiple(() =>
            {
                Assert.That(stylesVm.Classes.Any(c => c.Name == "held-class"), Is.False);
                Assert.That(layoutVm.MarginThickness, Is.EqualTo(new Thickness(4)));
                Assert.That(layoutVm.WidthConstraint, Does.Contain("100"));
            });

            hold.SetHeld(false);
            Dispatcher.UIThread.RunJobs();

            Assert.Multiple(() =>
            {
                Assert.That(stylesVm.Classes.Any(c => c.Name == "held-class"), Is.True);
                Assert.That(layoutVm.MarginThickness, Is.EqualTo(new Thickness(20)));
                Assert.That(layoutVm.WidthConstraint, Does.Contain("220"));
            });

            // Releasing Ctrl does not override manual FreezeFrames, and unfreezing while Ctrl is held still defers.
            stylesVm.FreezeFrames = true;
            var statusBefore = stylesVm.FramesStatus;
            hold.SetHeld(true);
            border.Background = Brushes.Red;
            hold.SetHeld(false);
            Dispatcher.UIThread.RunJobs();
            Assert.That(stylesVm.FreezeFrames, Is.True);
            Assert.That(stylesVm.FramesStatus, Is.EqualTo(statusBefore));

            hold.SetHeld(true);
            border.Classes.Add("unfreeze-while-held");
            stylesVm.FreezeFrames = false;
            Dispatcher.UIThread.RunJobs();
            Assert.That(stylesVm.Classes.Any(c => c.Name == "unfreeze-while-held"), Is.False);

            hold.SetHeld(false);
            Dispatcher.UIThread.RunJobs();
            Assert.That(stylesVm.Classes.Any(c => c.Name == "unfreeze-while-held"), Is.True);
        });
    }

    [Test]
    public void ElementTreeNode_DefersChildReconcileWhileHeld_AndFlushesOnRelease()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            using var registry = new DevToolsRootRegistry(app);
            var hold = new LiveRefreshHoldService();
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = "First" });

            using var node = new ElementTreeNode(panel, null, ElementsTreeMode.Logical, registry, refreshHold: hold);
            node.EnsureChildrenInitialized();
            Assert.That(node.Children.Count, Is.EqualTo(1));

            hold.SetHeld(true);
            panel.Classes.Add("held-node-class");
            panel.Children.Add(new TextBlock { Text = "Second" });
            Assert.Multiple(() =>
            {
                Assert.That(node.ClassesText, Is.Null.Or.Not.Contain("held-node-class"));
                Assert.That(node.Children.Count, Is.EqualTo(1));
            });

            hold.SetHeld(false);
            Assert.Multiple(() =>
            {
                Assert.That(node.ClassesText, Does.Contain("held-node-class"));
                Assert.That(node.Children.Count, Is.EqualTo(2));
            });

            // Explicit FindOrExpandNodeForTarget must flush pending children even while Ctrl is held.
            var lateChild = new TextBlock { Text = "Late" };
            var window = new Window { Content = panel };
            using var appNode = new ElementTreeNode(app, null, ElementsTreeMode.Logical, registry, refreshHold: hold);
            window.Show();
            try
            {
                registry.RefreshHostTopLevels();
                appNode.EnsureChildrenInitialized();
                var panelNode = appNode.FindOrExpandNodeForTarget(panel);
                Assert.That(panelNode?.Children.Count, Is.EqualTo(2));

                hold.SetHeld(true);
                panel.Children.Add(lateChild);
                Assert.That(panelNode?.Children.Count, Is.EqualTo(2));

                var found = appNode.FindOrExpandNodeForTarget(lateChild);
                Assert.That(found?.Target, Is.SameAs(lateChild));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void ElementTreeDirtyQueue_IsSharedAcrossTree_CoalescesWhileHeld_AndSkipsDisposedNodes()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            using var registry = new DevToolsRootRegistry(app);
            var hold = new LiveRefreshHoldService();
            var branchA = new StackPanel();
            var branchB = new StackPanel();
            var rootPanel = new StackPanel { Children = { branchA, branchB } };

            using var rootNode = new ElementTreeNode(rootPanel, null, ElementsTreeMode.Logical, registry, refreshHold: hold);
            rootNode.EnsureChildrenInitialized();
            var nodeA = rootNode.Children[0];
            var nodeB = rootNode.Children[1];
            nodeA.EnsureChildrenInitialized();
            nodeB.EnsureChildrenInitialized();

            Assert.Multiple(() =>
            {
                Assert.That(nodeA.DirtyQueue, Is.SameAs(rootNode.DirtyQueue));
                Assert.That(nodeB.DirtyQueue, Is.SameAs(rootNode.DirtyQueue));
            });

            hold.SetHeld(true);
            branchA.Classes.Add("dirty-a");
            branchA.Children.Add(new TextBlock { Text = "A1" });
            branchB.Classes.Add("dirty-b");
            branchB.Children.Add(new TextBlock { Text = "B1" });

            Assert.Multiple(() =>
            {
                Assert.That(rootNode.DirtyQueue.PendingClassesCount, Is.EqualTo(2));
                Assert.That(rootNode.DirtyQueue.PendingReconcileCount, Is.EqualTo(2));
            });

            // Remove branchB while held and dispose its node directly to confirm queue unregisters/skips it cleanly.
            nodeB.Dispose();
            Assert.Multiple(() =>
            {
                Assert.That(rootNode.DirtyQueue.PendingClassesCount, Is.EqualTo(1));
                Assert.That(rootNode.DirtyQueue.PendingReconcileCount, Is.EqualTo(1));
            });

            hold.SetHeld(false);
            Assert.Multiple(() =>
            {
                Assert.That(rootNode.DirtyQueue.PendingClassesCount, Is.Zero);
                Assert.That(rootNode.DirtyQueue.PendingReconcileCount, Is.Zero);
                Assert.That(nodeA.ClassesText, Does.Contain("dirty-a"));
                Assert.That(nodeA.Children.Count, Is.EqualTo(1));
            });
        });
    }
}
