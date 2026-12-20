using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Styles;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.Changes;
using OpenDevTools.Avalonia.Services.SourceMapping;
using OpenDevTools.Avalonia.Views;
using OpenDevTools.Avalonia.Views.Elements;
using OpenDevTools.Avalonia.Views.Elements.Properties;

namespace OpenDevTools.Avalonia.Tests.Services;

[TestFixture]
public class DevToolsChangeLedgerTests
{
    [Test]
    public void AvaloniaProperty_CoalescesEditsAndRevertsNonLocalViaClearValue()
    {
        var source = new SourceLocation("C:\\fake\\Main.axaml", new Uri("file:///C:/fake/Main.axaml"), 12, 4, SourceOriginKind.Xaml);
        var ledger = new DevToolsChangeLedger(new FakeSourceLocator(_ => source));
        var border = new Border { Name = "Card" };

        var explorer = new PropertiesExplorerViewModel(
            border,
            "Border#Card",
            PropertyEditorRegistry.CreateDefault(),
            ledger,
            [],
            () => false);
        var pane = explorer.CurrentFrame;
        Assert.That(pane, Is.Not.Null);
        var opacityEntry = pane.VisibleEntries.First(e => e.Name == nameof(Border.Opacity));

        Assert.That(opacityEntry.IsSessionModified, Is.False);
        Assert.That(opacityEntry.TrySetValue(0.5, out _), Is.True);
        Assert.That(ledger.TotalCount, Is.EqualTo(1));
        Assert.That(ledger.PendingCount, Is.EqualTo(1));
        Assert.That(opacityEntry.IsSessionModified, Is.True);

        // Second edit coalesces into the same ledger entry keeping original baseline.
        Assert.That(opacityEntry.TrySetValue(0.25, out _), Is.True);
        Assert.That(ledger.TotalCount, Is.EqualTo(1));
        var entry = ledger.Entries[0];
        Assert.That(entry.OriginallyHadLocalValue, Is.False);
        Assert.That(entry.OriginalValue, Is.EqualTo(1.0));
        Assert.That(entry.CurrentValue, Is.EqualTo(0.25));
        Assert.That(entry.SourceLocation, Is.EqualTo(source));

        // Revert restores via ClearValue (not leaving a LocalValue behind).
        Assert.That(ledger.Revert(entry), Is.True);
        Assert.That(ledger.TotalCount, Is.EqualTo(0));
        Assert.That(opacityEntry.Priority, Is.EqualTo(BindingPriority.Unset));
        Assert.That(border.IsSet(Visual.OpacityProperty), Is.False);
        Assert.That(opacityEntry.IsSessionModified, Is.False);
        Assert.That(opacityEntry.Value, Is.EqualTo(1.0));

        explorer.Dispose();
    }

    [Test]
    public void AvaloniaProperty_AutoRemovesWhenReturnedToBaseline()
    {
        var ledger = new DevToolsChangeLedger(new FakeSourceLocator(_ => null));
        var border = new Border { Opacity = 0.8 };

        var explorer = new PropertiesExplorerViewModel(
            border,
            "Border",
            PropertyEditorRegistry.CreateDefault(),
            ledger,
            [],
            () => false);
        var pane = explorer.CurrentFrame;
        Assert.That(pane, Is.Not.Null);
        var opacityEntry = pane.VisibleEntries.First(e => e.Name == nameof(Border.Opacity));

        Assert.That(opacityEntry.TrySetValue(0.3, out _), Is.True);
        Assert.That(ledger.TotalCount, Is.EqualTo(1));
        Assert.That(opacityEntry.IsSessionModified, Is.True);

        // Editing back to the original local value removes the ledger entry automatically.
        Assert.That(opacityEntry.TrySetValue(0.8, out _), Is.True);
        Assert.That(ledger.TotalCount, Is.EqualTo(0));
        Assert.That(opacityEntry.IsSessionModified, Is.False);

        // Non-local property edited then ClearValue'd also returns to baseline and removes entry.
        var marginEntry = pane.VisibleEntries.First(e => e.Name == nameof(Border.Margin));
        Assert.That(marginEntry.TrySetValue(new Thickness(10), out _), Is.True);
        Assert.That(ledger.TotalCount, Is.EqualTo(1));
        marginEntry.ClearValue();
        Assert.That(ledger.TotalCount, Is.EqualTo(0));
        Assert.That(marginEntry.IsSessionModified, Is.False);

        explorer.Dispose();
    }

    [Test]
    public void OriginallyLocalProperty_RevertRestoresLocalValue()
    {
        var ledger = new DevToolsChangeLedger(new FakeSourceLocator(_ => null));
        var border = new Border { Opacity = 0.4 };

        var explorer = new PropertiesExplorerViewModel(
            border,
            "Border",
            PropertyEditorRegistry.CreateDefault(),
            ledger,
            [],
            () => false);
        var pane = explorer.CurrentFrame;
        Assert.That(pane, Is.Not.Null);
        var opacityEntry = pane.VisibleEntries.First(e => e.Name == nameof(Border.Opacity));

        Assert.That(opacityEntry.TrySetValue(0.9, out _), Is.True);
        Assert.That(ledger.TotalCount, Is.EqualTo(1));

        opacityEntry.RevertSessionChangeCommand.Execute(null);
        Assert.That(ledger.TotalCount, Is.EqualTo(0));
        Assert.That(border.Opacity, Is.EqualTo(0.4).Within(0.001));
        Assert.That(opacityEntry.Priority, Is.EqualTo(BindingPriority.LocalValue));
        Assert.That(opacityEntry.IsSessionModified, Is.False);

        explorer.Dispose();
    }

    [Test]
    public void ClrProperty_TracksAndReverts()
    {
        var ledger = new DevToolsChangeLedger(new FakeSourceLocator(_ => null));
        var model = new SampleClrModel { Label = "Initial" };

        var explorer = new PropertiesExplorerViewModel(
            model,
            "SampleClrModel",
            PropertyEditorRegistry.CreateDefault(),
            ledger,
            [],
            () => false);
        var pane = explorer.CurrentFrame;
        Assert.That(pane, Is.Not.Null);
        var labelEntry = pane.VisibleEntries.First(e => e.Name == nameof(SampleClrModel.Label));

        Assert.That(labelEntry.TrySetValue("Updated", out _), Is.True);
        Assert.That(ledger.TotalCount, Is.EqualTo(1));
        Assert.That(model.Label, Is.EqualTo("Updated"));

        Assert.That(ledger.Revert(ledger.Entries[0]), Is.True);
        Assert.That(model.Label, Is.EqualTo("Initial"));
        Assert.That(ledger.TotalCount, Is.EqualTo(0));
        Assert.That(labelEntry.IsSessionModified, Is.False);

        explorer.Dispose();
    }

    [Test]
    public void SubObjectMutation_UsesRootTargetForSourceLocationAndRevertForRootTarget()
    {
        var rootSource = new SourceLocation("C:\\fake\\View.axaml", new Uri("file:///C:/fake/View.axaml"), 20, 8, SourceOriginKind.Xaml);
        var ledger = new DevToolsChangeLedger(new FakeSourceLocator(target => target is Border ? rootSource : null));
        var brush = new SolidColorBrush(Colors.Red);
        var border = new Border { Name = "Host", Background = brush };

        var explorer = new PropertiesExplorerViewModel(
            border,
            "Border#Host",
            PropertyEditorRegistry.CreateDefault(),
            ledger,
            [],
            () => false);
        var rootPane = explorer.CurrentFrame;
        Assert.That(rootPane, Is.Not.Null);
        var backgroundEntry = rootPane.VisibleEntries.First(e => e.Name == nameof(Border.Background));
        explorer.OpenEntry(rootPane, backgroundEntry);

        var brushPane = explorer.CurrentFrame;
        Assert.That(brushPane, Is.Not.Null);
        Assert.That(brushPane.Target, Is.SameAs(brush));

        var brushOpacityEntry = brushPane.VisibleEntries.First(e => e.Name == nameof(Brush.Opacity));
        Assert.That(brushOpacityEntry.TrySetValue(0.35, out _), Is.True);

        Assert.That(ledger.TotalCount, Is.EqualTo(1));
        var change = ledger.Entries[0];
        Assert.That(change.IsSubObjectChange, Is.True);
        Assert.That(change.SourceLocation, Is.EqualTo(rootSource));
        Assert.That(change.RootElementDescription, Is.EqualTo("Border#Host"));

        var reverted = ledger.RevertForRootTarget(border);
        Assert.That(reverted, Is.EqualTo(1));
        Assert.That(ledger.TotalCount, Is.EqualTo(0));
        Assert.That(brush.Opacity, Is.EqualTo(1.0));
        Assert.That(brushOpacityEntry.IsSessionModified, Is.False);

        explorer.Dispose();
    }

    [Test]
    public void StylesClasses_TracksCoalescesAndReverts()
    {
        var ledger = new DevToolsChangeLedger(new FakeSourceLocator(_ => null));
        var button = new Button();
        button.Classes.Add("existing");

        using var stylesVm = new ElementStylesViewModel(
            button,
            new FakeSourceLocator(_ => null),
            clipboard: null,
            navigateToProperty: _ => { },
            mutationRecorder: ledger);

        // Add then remove the same class -> coalesces back to 0 entries.
        stylesVm.NewClassName = "accent";
        stylesVm.AddClass();
        Assert.That(ledger.TotalCount, Is.EqualTo(1));
        Assert.That(ledger.Entries[0].IsStyleClassChange, Is.True);
        Assert.That(ledger.Entries[0].PropertyName, Is.EqualTo("accent"));

        stylesVm.RemoveClass("accent");
        Assert.That(ledger.TotalCount, Is.EqualTo(0));

        // Remove an existing class and revert all -> class is restored without re-recording.
        stylesVm.RemoveClass("existing");
        Assert.That(button.Classes.Contains("existing"), Is.False);
        Assert.That(ledger.TotalCount, Is.EqualTo(1));

        var reverted = ledger.RevertAll();
        Assert.That(reverted, Is.EqualTo(1));
        Assert.That(ledger.TotalCount, Is.EqualTo(0));
        Assert.That(button.Classes.Contains("existing"), Is.True);
    }

    [Test]
    public void PropertyPaneView_LeftAccentRailFollowsSessionModifiedNotLocalValue()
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
            // Opacity starts as a LocalValue, NOT modified in DevTools.
            var border = new Border { Opacity = 0.6, Width = 80, Height = 40 };
            var hostWindow = new Window { Width = 300, Height = 200, Content = border };
            hostWindow.Show();

            var devWindow = new DevToolsWindow(session)
            {
                Width = 1080,
                Height = 680,
            };
            devWindow.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                session.RootRegistry.RefreshHostTopLevels();

                var elementsVm = devWindow.ViewModel.Elements;
                elementsVm.SelectTarget(border);
                elementsVm.SelectedDetailsTab = ElementsDetailsTab.Properties;
                devWindow.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var paneView = devWindow.GetVisualDescendants().OfType<PropertyPaneView>().First();
                var paneVm = paneView.ViewModel;
                Assert.That(paneVm, Is.Not.Null);
                if (paneVm is null)
                {
                    return;
                }

                paneVm.Filter.FilterText = nameof(Border.Opacity);
                devWindow.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var opacityEntry = paneVm.VisibleEntries.First(e => e.Name == nameof(Border.Opacity));
                Assert.That(opacityEntry.IsLocalValue, Is.True);
                Assert.That(opacityEntry.IsSessionModified, Is.False);

                var row = paneView.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("dev-prop-row"));
                var rail = row.GetVisualDescendants().OfType<Border>().First(b => Math.Abs(b.Width - 2.0) < 0.01);
                var changesTab = devWindow.ViewModel.Tabs.First(t => t.Kind == DevToolsViewKind.Changes);
                Assert.That(rail.IsVisible, Is.False);
                Assert.That(changesTab.BadgeCount, Is.EqualTo(0));

                Assert.That(opacityEntry.TrySetValue(0.2, out _), Is.True);
                devWindow.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.That(opacityEntry.IsSessionModified, Is.True);
                Assert.That(rail.IsVisible, Is.True);
                Assert.That(changesTab.BadgeCount, Is.EqualTo(1));

                opacityEntry.RevertSessionChange();
                devWindow.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.That(opacityEntry.IsSessionModified, Is.False);
                Assert.That(rail.IsVisible, Is.False);
                Assert.That(changesTab.BadgeCount, Is.EqualTo(0));
            }
            finally
            {
                devWindow.Close();
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void OverflowTabBar_ShowsBadgeOnlyWhenCountPositive()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var item = new FakeOverflowTabItem("Changes", DevIconKind.Changes);
            var bar = new OverflowTabBar
            {
                Width = 240,
                Height = 28,
                ItemsSource = [item],
            };
            var window = new Window
            {
                Width = 300,
                Height = 80,
                Content = bar,
            };
            window.Show();
            try
            {
                window.UpdateLayout();

                var badge = bar.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("dev-tab-badge"));
                var badgeText = badge.Child as TextBlock;
                Assert.That(badge.IsVisible, Is.False);

                item.BadgeCount = 5;
                window.UpdateLayout();
                Assert.That(badge.IsVisible, Is.True);
                Assert.That(badgeText?.Text, Is.EqualTo("5"));

                item.BadgeCount = 120;
                window.UpdateLayout();
                Assert.That(badgeText?.Text, Is.EqualTo("99+"));

                item.BadgeCount = 0;
                window.UpdateLayout();
                Assert.That(badge.IsVisible, Is.False);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void PropertyPaneView_ThreeColumnActionsAlignRightToLeftAndScaleWithDensity()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var options = new DevToolsOptions { PersistSettings = false };
            using var session = new DevToolsSession(app, options);
            session.Settings.Density = DevToolsDensity.Comfortable;

            var border = new Border
            {
                Background = new SolidColorBrush(Colors.CornflowerBlue),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                DataContext = new VeryLongSampleViewModelTypeForTruncationVerification(),
                Width = 100,
                Height = 40,
            };
            var hostWindow = new Window { Width = 300, Height = 200, Content = border };
            hostWindow.Show();

            var devWindow = new DevToolsWindow(session)
            {
                Width = 1080,
                Height = 680,
            };
            devWindow.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                session.RootRegistry.RefreshHostTopLevels();

                var elementsVm = devWindow.ViewModel.Elements;
                elementsVm.SelectTarget(border);
                elementsVm.SelectedDetailsTab = ElementsDetailsTab.Properties;
                devWindow.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var paneView = devWindow.GetVisualDescendants().OfType<PropertyPaneView>().First();
                var paneVm = paneView.ViewModel;
                Assert.That(paneVm, Is.Not.Null);
                if (paneVm is null)
                {
                    return;
                }

                // Modify Background so it has Pin + Undo + Inspect (>).
                var bgEntry = paneVm.VisibleEntries.First(e => e.Name == nameof(Border.Background));
                Assert.That(bgEntry.TrySetValue(new SolidColorBrush(Colors.MediumPurple), out _), Is.True);
                devWindow.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var rows = paneView.GetVisualDescendants()
                    .OfType<Border>()
                    .Where(b => b.Classes.Contains("dev-prop-row") && b.Tag is PropertyEntry)
                    .ToList();

                var bgRow = rows.First(r => r.Tag is PropertyEntry { Name: nameof(Border.Background) });
                var btRow = rows.First(r => r.Tag is PropertyEntry { Name: nameof(Border.BorderThickness) });
                var cornerRow = rows.First(r => r.Tag is PropertyEntry { Name: nameof(Border.CornerRadius) });
                var dcRow = rows.First(r => r.Tag is PropertyEntry { Name: nameof(Border.DataContext) });

                var bgButtons = bgRow.GetVisualDescendants().OfType<Button>().ToList();
                Assert.That(bgButtons.Any(b => b.Content is DevIcon { Kind: DevIconKind.Reset }), Is.False);

                // Thickness CommitTextBox hosts its Edit button in InnerRightContent and centers text vertically.
                var btBox = btRow.GetVisualDescendants().OfType<CommitTextBox>().First();
                Assert.That((btBox.InnerRightContent as Button)?.Content, Is.TypeOf<DevIcon>());
                Assert.That(((btBox.InnerRightContent as Button)?.Content as DevIcon)?.Kind, Is.EqualTo(DevIconKind.Edit));
                var btPresenter = btBox.GetVisualDescendants().OfType<global::Avalonia.Controls.Presenters.TextPresenter>().First();
                Assert.That(btPresenter.VerticalAlignment, Is.EqualTo(global::Avalonia.Layout.VerticalAlignment.Center));
                var btPresenterCenterY = btPresenter.TranslatePoint(new Point(0, btPresenter.Bounds.Height * 0.5), btBox)?.Y ?? 0;
                Assert.That(btPresenterCenterY, Is.EqualTo(btBox.Bounds.Height * 0.5).Within(1.0));

                // Long DataContext summary stays inside EditorHost and does not bleed over the Edit button.
                var dcHost = dcRow.GetVisualDescendants().OfType<PropertyRowEditorHost>().First();
                var dcText = dcHost.GetVisualDescendants().OfType<TextBlock>().First();
                var dcEditBtn = dcHost.GetVisualDescendants().OfType<Button>().First(b => b.Content is DevIcon { Kind: DevIconKind.Edit });
                var dcTextRight = dcText.TranslatePoint(new Point(dcText.Bounds.Width, 0), paneView)?.X ?? 0;
                var dcEditLeft = dcEditBtn.TranslatePoint(default, paneView)?.X ?? 0;
                Assert.That(dcTextRight, Is.LessThanOrEqualTo(dcEditLeft + 0.5));

                // Row ContextMenu uses "Clear value" with Brush icon, "Inspect" wording, and icons on all items.
                var contextMenu = bgRow.ContextMenu;
                Assert.That(contextMenu, Is.Not.Null);
                if (contextMenu is not null)
                {
                    var menuItems = contextMenu.Items.OfType<MenuItem>().Where(m => m.Header as string != "-").ToList();
                    Assert.That(menuItems.Any(m => m.Header as string == "Inspect" && m.Icon is DevIcon { Kind: DevIconKind.ChevronRight }), Is.True);
                    Assert.That(menuItems.Any(m => m.Header as string == "Clear value" && m.Icon is DevIcon { Kind: DevIconKind.Brush }), Is.True);
                    Assert.That(menuItems.All(m => m.Icon is DevIcon), Is.True);
                }

                var bgHost = bgRow.GetVisualDescendants().OfType<PropertyRowEditorHost>().First();
                var bgPin = bgButtons.First(b => b.Classes.Contains("dev-pin-btn"));
                var btPin = btRow.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("dev-pin-btn"));
                var cornerPin = cornerRow.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("dev-pin-btn"));
                var bgUndo = bgButtons.First(b => b.Content is DevIcon { Kind: DevIconKind.Undo });
                var bgDrill = bgButtons.First(b => b.Classes.Contains("dev-drill-btn"));

                var bgSlots = bgRow.GetVisualDescendants().OfType<Panel>().Where(p => p.Classes.Contains("dev-row-action-slot")).ToList();
                var btSlots = btRow.GetVisualDescendants().OfType<Panel>().Where(p => p.Classes.Contains("dev-row-action-slot")).ToList();
                var bgUndoSlot = bgSlots[0];
                var bgDrillSlot = bgSlots[1];
                var btDrillSlot = btSlots[1];

                var bgHostRight = bgHost.TranslatePoint(new Point(bgHost.Bounds.Width, 0), paneView)?.X ?? 0;
                var bgPinLeft = bgPin.TranslatePoint(default, paneView)?.X ?? 0;
                var bgPinRight = bgPin.TranslatePoint(new Point(bgPin.Bounds.Width, 0), paneView)?.X ?? 0;
                var btPinLeft = btPin.TranslatePoint(default, paneView)?.X ?? 0;
                var cornerPinLeft = cornerPin.TranslatePoint(default, paneView)?.X ?? 0;
                var bgUndoSlotLeft = bgUndoSlot.TranslatePoint(default, paneView)?.X ?? 0;
                var bgUndoSlotRight = bgUndoSlot.TranslatePoint(new Point(bgUndoSlot.Bounds.Width, 0), paneView)?.X ?? 0;
                var bgDrillSlotLeft = bgDrillSlot.TranslatePoint(default, paneView)?.X ?? 0;
                var bgDrillSlotRight = bgDrillSlot.TranslatePoint(new Point(bgDrillSlot.Bounds.Width, 0), paneView)?.X ?? 0;
                var btDrillSlotRight = btDrillSlot.TranslatePoint(new Point(btDrillSlot.Bounds.Width, 0), paneView)?.X ?? 0;

                Assert.That(bgHostRight, Is.LessThan(bgPinLeft));
                Assert.That(bgPinRight, Is.EqualTo(bgUndoSlotLeft).Within(0.5));
                Assert.That(bgUndoSlotRight, Is.EqualTo(bgDrillSlotLeft).Within(0.5));
                Assert.That(bgPinLeft, Is.EqualTo(btPinLeft).Within(0.5));
                Assert.That(bgPinLeft, Is.EqualTo(cornerPinLeft).Within(0.5));
                Assert.That(bgDrillSlotRight, Is.EqualTo(btDrillSlotRight).Within(0.5));
                Assert.That(bgDrillSlotRight, Is.LessThanOrEqualTo(paneView.Bounds.Width));

                Assert.That((bgUndo.Content as DevIcon)?.Size, Is.EqualTo(14.0).Within(0.01));
                Assert.That((bgDrill.Content as DevIcon)?.Size, Is.EqualTo(15.0).Within(0.01));

                // Value column width is resizable and moves ValueColumnResizer accordingly.
                var valueResizer = paneView.GetVisualDescendants().OfType<Border>().First(b => b.Name == "ValueColumnResizer");
                var initialHostWidth = bgHost.Bounds.Width;
                var initialResizerLeft = valueResizer.Margin.Left;

                paneVm.ValueColumnWidth = 180;
                devWindow.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var resizedHostWidth = bgHost.Bounds.Width;
                Assert.That(resizedHostWidth, Is.EqualTo(180).Within(1.0));
                Assert.That(resizedHostWidth, Is.LessThan(initialHostWidth));
                Assert.That(valueResizer.Margin.Left, Is.LessThan(initialResizerLeft));
                Assert.That(session.Settings.PropertyValueColumnWidth, Is.EqualTo(180).Within(0.1));
            }
            finally
            {
                devWindow.Close();
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void ChangeLedger_DoesNotKeepDeadTargetsAliveAndKeepsDistinctCollectionAdds()
    {
        var ledger = new DevToolsChangeLedger(new CompositeSourceLocator([]));

        var list = new List<string>();
        ledger.RecordMutation(new PropertyMutationRecord(
            Target: list,
            PropertyPath: "Items",
            PropertyName: "Items",
            AvaloniaProperty: null,
            OldValue: null,
            NewValue: "first",
            Timestamp: DateTimeOffset.UtcNow,
            EntryKind: PropertyEntryKind.CollectionItem,
            MutationKind: PropertyMutationKind.CollectionAdd));

        ledger.RecordMutation(new PropertyMutationRecord(
            Target: list,
            PropertyPath: "Items",
            PropertyName: "Items",
            AvaloniaProperty: null,
            OldValue: null,
            NewValue: "second",
            Timestamp: DateTimeOffset.UtcNow,
            EntryKind: PropertyEntryKind.CollectionItem,
            MutationKind: PropertyMutationKind.CollectionAdd));

        Assert.That(ledger.Entries, Has.Count.EqualTo(2));

        var weakTarget = RecordTemporaryTarget(ledger);
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.That(weakTarget.TryGetTarget(out _), Is.False);
        ledger.PruneDeadTargets();
        Assert.That(ledger.Entries, Has.Count.EqualTo(2));
    }

    [Test]
    public void XamlSerializerAndExportService_EscapeNewlinesAndStripSubObjectNames()
    {
        var serializer = new DefaultXamlValueSerializer();
        var serialized = serializer.SerializeProperty("TextBlock", "Text", "line1\r\nline2", typeof(string), false, null);
        Assert.That(serialized.Text, Is.EqualTo("Text=\"line1&#xD;&#xA;line2\""));

        var exportService = new ChangeExportService(serializer, new SourceSnippetReader());
        var root = new Border { Name = "Card" };
        var sub = new SolidColorBrush(Colors.Red);
        var entry = new ChangeEntry(
            Guid.NewGuid(),
            sub,
            root,
            "SolidColorBrush#AccentBrush",
            "Border#Card",
            "Background.Color",
            "Grid.Color",
            PropertyEntryKind.ClrProperty,
            PropertyMutationKind.SetValue,
            avaloniaProperty: null,
            clrProperty: null,
            clrField: null,
            isAttached: true,
            isStyleClassChange: false,
            sourceLocation: null,
            originalValue: Colors.Blue,
            originalPriority: null,
            originallyHadLocalValue: true,
            originalClassPresent: false,
            currentValue: new SolidColorBrush(Colors.Green),
            isCleared: false,
            currentClassPresent: false,
            lastModifiedAt: DateTimeOffset.UtcNow,
            rootElementTypeName: "Border");

        var xaml = exportService.FormatEntryXaml(entry);
        Assert.That(xaml, Does.Not.Contain("#AccentBrush"));
        Assert.That(xaml, Does.Not.Contain("Grid.Grid."));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<object> RecordTemporaryTarget(DevToolsChangeLedger ledger)
    {
        var temp = new object();
        ledger.RecordMutation(new PropertyMutationRecord(
            Target: temp,
            PropertyPath: "TempProp",
            PropertyName: "TempProp",
            AvaloniaProperty: null,
            OldValue: 1,
            NewValue: 2,
            Timestamp: DateTimeOffset.UtcNow,
            EntryKind: PropertyEntryKind.ClrProperty));
        return new WeakReference<object>(temp);
    }

    private sealed class FakeSourceLocator(Func<object, SourceLocation?> locate) : ISourceLocator
    {
        public SourceLocation? Locate(object target) => locate(target);

        public SourceLocation? LocateResource(IResourceDictionary dictionary, object key) => null;
    }

    private sealed class SampleClrModel
    {
        public string Label { get; set; } = string.Empty;
    }

    private sealed class VeryLongSampleViewModelTypeForTruncationVerification;

    private sealed class FakeOverflowTabItem : ObservableObject, IOverflowTabItem
    {
        public FakeOverflowTabItem(string title, DevIconKind iconKind)
        {
            Title = title;
            IconKind = iconKind;
            SelectCommand = new RelayCommand(() => { });
        }

        public string Title { get; }

        public DevIconKind IconKind { get; }

        public bool IsSelected => false;

        public int BadgeCount
        {
            get;
            set => SetProperty(ref field, value);
        }

        public ICommand SelectCommand { get; }
    }
}
