using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Trees;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.Changes;
using OpenDevTools.Avalonia.Services.SourceMapping;
using OpenDevTools.Avalonia.Views.Elements;
using OpenDevTools.Avalonia.Views.Elements.Properties;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

namespace OpenDevTools.Avalonia.Tests.Inspection;

[TestFixture]
public class PropertiesExplorerTests
{
    private sealed class SampleObject
    {
        private string _secret = "hidden-value";

        public string Title { get; set; } = "Initial";

        public bool IsEnabledFlag { get; set; } = true;

        public int Count { get; set; } = 3;

        private int HiddenNumber { get; set; } = 42;

        public string ReadSecret() => _secret;

        public int ReadHiddenNumber() => HiddenNumber;
    }

    private sealed class CustomEditorProvider : IPropertyEditorProvider
    {
        public int Priority => 500;

        public bool CanEdit(PropertyEntry entry) => entry.Name == "Title";

        public Control CreateInlineEditor(PropertyEditorContext context) => new TextBlock { Text = "CUSTOM" };
    }

    [Test]
    public void AvaloniaProperty_EditRecordsMutationAndClearValueRestoresDefault()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var recorder = new InMemoryPropertyMutationRecorder();
            var button = new Button { Width = 100 };
            using var explorer = CreateExplorer(button, "Button", recorder);
            var pane = explorer.NavigationFrames[0];

            var widthEntry = pane.VisibleEntries.First(e => e.Name == nameof(Control.Width));
            Assert.That(widthEntry.Priority, Is.EqualTo(BindingPriority.LocalValue));
            Assert.That(widthEntry.CanClearValue, Is.True);

            var ok = widthEntry.TrySetValue(240.0, out var error);
            Assert.That(ok, Is.True, error);
            Assert.That(button.Width, Is.EqualTo(240.0));
            Assert.That(recorder.Records, Has.Count.EqualTo(1));
            Assert.That(recorder.Records[0].OldValue, Is.EqualTo(100.0));
            Assert.That(recorder.Records[0].NewValue, Is.EqualTo(240.0));

            widthEntry.ClearValue();
            Assert.That(double.IsNaN(button.Width), Is.True);
            Assert.That(widthEntry.CanClearValue, Is.False);
            Assert.That(recorder.Records, Has.Count.EqualTo(2));

            var directEntry = pane.VisibleEntries.First(e => e.AvaloniaProperty is { IsDirect: true });
            Assert.That(directEntry.CanClearValue, Is.False);
        });
    }

    [Test]
    public void NonPublicMembersAndInterfaces_ToggleCleanly()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var showInterfaces = false;
            var sample = new SampleObject();
            using var explorer = new PropertiesExplorerViewModel(
                sample,
                "SampleObject",
                DefaultPropertyEditorRegistry.Create(),
                NullPropertyMutationRecorder.Instance,
                [],
                () => showInterfaces);
            var pane = explorer.NavigationFrames[0];

            Assert.That(pane.VisibleEntries.Any(e => e.Name == "_secret"), Is.False);
            Assert.That(pane.VisibleEntries.Any(e => e.Name == "HiddenNumber"), Is.False);

            pane.ShowNonPublicMembers = true;
            Assert.That(pane.VisibleEntries.Any(e => e.Name == "_secret"), Is.True);
            Assert.That(pane.VisibleEntries.Any(e => e.Name == "HiddenNumber"), Is.True);

            var button = new Button();
            using var btnExplorer = new PropertiesExplorerViewModel(
                button,
                "Button",
                DefaultPropertyEditorRegistry.Create(),
                NullPropertyMutationRecorder.Instance,
                [],
                () => showInterfaces);
            Assert.That(btnExplorer.NavigationFrames[0].VisibleEntries.Any(e => e.Kind == PropertyEntryKind.InterfaceInfo), Is.False);

            showInterfaces = true;
            btnExplorer.RefreshImplementedInterfacesVisibility();
            Assert.That(btnExplorer.NavigationFrames[0].VisibleEntries.Any(e => e.Kind == PropertyEntryKind.InterfaceInfo), Is.True);
        });
    }

    [Test]
    public void Collection_AddReorderRemove_AndReadOnlyDetection()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var list = new AvaloniaList<string> { "Alpha", "Beta" };
            using var explorer = CreateExplorer(list, "Items");
            var pane = explorer.NavigationFrames[0];

            Assert.That(pane.PaneKind, Is.EqualTo(PropertyPaneKind.Collection));
            Assert.That(pane.IsReadOnlyCollection, Is.False);
            Assert.That(pane.VisibleEntries.Count(e => e.Kind == PropertyEntryKind.CollectionItem), Is.EqualTo(2));

            pane.NewItemText = "Gamma";
            pane.AddCollectionItemCommand.Execute(null);
            Assert.That(list, Is.EqualTo(new[] { "Alpha", "Beta", "Gamma" }));

            var gammaEntry = pane.VisibleEntries.First(e => e.Name == "[2]");
            gammaEntry.MoveUpCommand.Execute(null);
            Assert.That(list, Is.EqualTo(new[] { "Alpha", "Gamma", "Beta" }));

            var firstEntry = pane.VisibleEntries.First(e => e.Name == "[0]");
            firstEntry.RemoveItemCommand.Execute(null);
            Assert.That(list, Is.EqualTo(new[] { "Gamma", "Beta" }));

            var readOnly = new ReadOnlyCollection<string>(["One", "Two"]);
            using var roExplorer = CreateExplorer(readOnly, "ReadOnlyItems");
            Assert.That(roExplorer.NavigationFrames[0].IsReadOnlyCollection, Is.True);
            Assert.That(roExplorer.NavigationFrames[0].CanAddCollectionItem, Is.False);
        });
    }

    [Test]
    public void Dictionary_AddEditRemove_WorksOnResourceDictionary()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var dict = new ResourceDictionary
            {
                ["Primary"] = new SolidColorBrush(Colors.Blue),
            };
            using var explorer = CreateExplorer(dict, "Resources");
            var pane = explorer.NavigationFrames[0];

            Assert.That(pane.PaneKind, Is.EqualTo(PropertyPaneKind.Dictionary));
            Assert.That(pane.IsReadOnlyCollection, Is.False);
            Assert.That(pane.VisibleEntries.Any(e => e.Kind == PropertyEntryKind.DictionaryEntry && e.Name == "Primary"), Is.True);

            pane.NewDictionaryKeyText = "Label";
            pane.NewItemText = "Hello";
            pane.AddDictionaryEntryCommand.Execute(null);
            Assert.That(dict.ContainsKey("Label"), Is.True);
            Assert.That(dict["Label"], Is.EqualTo("Hello"));

            var labelEntry = pane.VisibleEntries.First(e => e.Kind == PropertyEntryKind.DictionaryEntry && e.Name == "Label");
            Assert.That(labelEntry.TrySetValue("Updated", out var err), Is.True, err);
            Assert.That(dict["Label"], Is.EqualTo("Updated"));

            labelEntry.RemoveItemCommand.Execute(null);
            Assert.That(dict.ContainsKey("Label"), Is.False);
        });
    }

    [Test]
    public void NavigationSafety_SelectedEntryHasZeroSideEffects_AndFilteringPreservesChildFrame()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var transform = new RotateTransform(30);
            var button = new Button { RenderTransform = transform };
            using var explorer = CreateExplorer(button, "Button");
            var rootPane = explorer.NavigationFrames[0];

            Assert.That(explorer.Mode, Is.EqualTo(PropertiesExplorerMode.DrillIn));
            Assert.That(explorer.NavigationFrames, Has.Count.EqualTo(1));

            var transformEntry = rootPane.VisibleEntries.First(e => e.Name == nameof(Visual.RenderTransform));
            Assert.That(transformEntry.CanDrillIn, Is.True);

            // Setting SelectedEntry programmatically MUST NOT open a child frame.
            rootPane.SelectedEntry = transformEntry;
            Assert.That(explorer.NavigationFrames, Has.Count.EqualTo(1));

            // Explicit user intent opens child frame.
            rootPane.RequestOpenEntry(transformEntry);
            Assert.That(explorer.NavigationFrames, Has.Count.EqualTo(2));
            Assert.That(explorer.CurrentFrame?.Target, Is.SameAs(transform));
            Assert.That(explorer.AddressText, Is.EqualTo("Button.RenderTransform"));

            // Filtering pane 0 so RenderTransform disappears MUST NOT close pane 1.
            rootPane.Filter.FilterText = "ZZZZ_NO_MATCH";
            Assert.That(rootPane.VisibleEntries, Is.Empty);
            Assert.That(explorer.NavigationFrames, Has.Count.EqualTo(2));
            Assert.That(explorer.CurrentFrame?.Target, Is.SameAs(transform));

            // Switching Drill-In <-> Columns MUST preserve NavigationFrames stack.
            explorer.Mode = PropertiesExplorerMode.Columns;
            Assert.That(explorer.NavigationFrames, Has.Count.EqualTo(2));
            explorer.Mode = PropertiesExplorerMode.DrillIn;
            Assert.That(explorer.NavigationFrames, Has.Count.EqualTo(2));

            // Auto-refresh MUST preserve depth.
            button.Content = "Changed";
            rootPane.FlushPendingRefresh();
            Assert.That(explorer.NavigationFrames, Has.Count.EqualTo(2));

            // Back / Forward / Up / NavigateByPath / NavigateToProperty
            explorer.NavigateBack();
            Assert.That(explorer.NavigationFrames, Has.Count.EqualTo(1));
            Assert.That(explorer.CanGoForward, Is.True);

            explorer.NavigateForward();
            Assert.That(explorer.NavigationFrames, Has.Count.EqualTo(2));

            explorer.NavigateUp();
            Assert.That(explorer.NavigationFrames, Has.Count.EqualTo(1));

            Assert.That(explorer.NavigateByPath("Button.RenderTransform"), Is.True);
            Assert.That(explorer.NavigationFrames, Has.Count.EqualTo(2));

            rootPane.Filter.FilterText = string.Empty;
            explorer.NavigateToProperty(Control.WidthProperty);
            Assert.That(explorer.NavigationFrames, Has.Count.EqualTo(1));
            Assert.That(explorer.NavigationFrames[0].SelectedEntry?.AvaloniaProperty, Is.SameAs(Control.WidthProperty));
        });
    }

    [Test]
    public void EditorRegistry_PriorityOverrideAndBuiltInEditors_InstantiateCleanly()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var registry = DefaultPropertyEditorRegistry.Create();
            var sample = new SampleObject();
            using var explorer = new PropertiesExplorerViewModel(
                sample,
                "SampleObject",
                registry,
                NullPropertyMutationRecorder.Instance,
                [],
                () => false);

            var titleEntry = explorer.NavigationFrames[0].VisibleEntries.First(e => e.Name == nameof(SampleObject.Title));
            var defaultProvider = registry.Resolve(titleEntry);
            Assert.That(defaultProvider, Is.InstanceOf<StringAndUriPropertyEditorProvider>());

            registry.Register(new CustomEditorProvider());
            var overriddenProvider = registry.Resolve(titleEntry);
            Assert.That(overriddenProvider, Is.InstanceOf<CustomEditorProvider>());

            // Verify all built-in inline editors construct without throwing for Button.
            var button = new Button
            {
                Background = new SolidColorBrush(Colors.CornflowerBlue),
                Padding = new Thickness(8, 4),
                CornerRadius = new CornerRadius(4),
                Cursor = new Cursor(StandardCursorType.Hand),
                Content = "OK",
            };
            using var btnExplorer = CreateExplorer(button, "Button");
            foreach (var entry in btnExplorer.NavigationFrames[0].VisibleEntries.Take(40))
            {
                var provider = btnExplorer.EditorRegistry.Resolve(entry);
                var inlineEditor = provider.CreateInlineEditor(new PropertyEditorContext(
                    entry,
                    btnExplorer,
                    () => { },
                    v => (entry.TrySetValue(v, out var err), err)));
                Assert.That(inlineEditor, Is.Not.Null, $"Expected editor control for {entry.Name}");
            }
        });
    }

    [Test]
    public void ElementsViewModel_DefaultsToHybridTreeMode()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var application = Application.Current;
            Assert.That(application, Is.Not.Null);
            if (application is null)
            {
                return;
            }

            using var session = new DevToolsSession(application, new DevToolsOptions { PersistSettings = false });
            using var vm = new ElementsViewModel(session);

            Assert.That(vm.TreeMode, Is.EqualTo(ElementsTreeMode.Hybrid));
            Assert.That(vm.IsHybridMode, Is.True);
            Assert.That(vm.IsVisualMode, Is.False);
            Assert.That(vm.IsLogicalMode, Is.False);
            Assert.That(vm.TreeTitle, Is.EqualTo("Hybrid Tree"));
        });
    }

    [Test]
    public void ElementsViewModel_PreservesPropertiesAndStylesFiltersAcrossSelection_AndDrillInOmitsStaleText()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var application = Application.Current;
            Assert.That(application, Is.Not.Null);
            if (application is null)
            {
                return;
            }

            var button = new Button { Margin = new Thickness(4) };
            var border = new Border
            {
                Margin = new Thickness(8),
                Background = new SolidColorBrush(Colors.SteelBlue),
            };
            var hostWindow = new Window
            {
                Width = 300,
                Height = 200,
                Content = new StackPanel { Children = { button, border } },
            };

            // Create session BEFORE Show() so DevToolsRootRegistry captures hostWindow via WindowOpenedEvent in headless mode.
            using var session = new DevToolsSession(application, new DevToolsOptions { PersistSettings = false });
            hostWindow.Show();

            try
            {
                Dispatcher.UIThread.RunJobs();
                hostWindow.UpdateLayout();
                session.RootRegistry.RefreshHostTopLevels();
                using var vm = new ElementsViewModel(session);
                Dispatcher.UIThread.RunJobs();

                vm.SelectTarget(button);
                var btnRoot = vm.CurrentProperties?.NavigationFrames[0];
                vm.SelectedDetailsTab = ElementsDetailsTab.Styles;
                var btnStyles = vm.CurrentStyles;
                Assert.That(btnRoot, Is.Not.Null);
                Assert.That(btnStyles, Is.Not.Null);
                if (btnRoot is null || btnStyles is null)
                {
                    return;
                }

                // Verify read-only and CLR filters work and ResetFilterOptionsCommand restores defaults.
                Assert.That(btnRoot.VisibleEntries.Any(e => e.Name == nameof(Visual.Bounds) && e.IsReadOnly), Is.True);
                btnRoot.ShowReadOnlyProperties = false;
                Assert.That(btnRoot.VisibleEntries.Any(e => e.Name == nameof(Visual.Bounds)), Is.False);
                btnRoot.ShowClrMembers = false;
                Assert.That(btnRoot.VisibleEntries.Any(e => e.Kind is PropertyEntryKind.ClrProperty or PropertyEntryKind.ClrField), Is.False);
                Assert.That(btnRoot.HasCustomFilterOptions, Is.True);
                Assert.That(btnRoot.ResetFilterOptionsCommand.CanExecute(null), Is.True);

                btnRoot.ResetFilterOptionsCommand.Execute(null);
                Assert.Multiple(() =>
                {
                    Assert.That(btnRoot.HasCustomFilterOptions, Is.False);
                    Assert.That(btnRoot.ShowReadOnlyProperties, Is.True);
                    Assert.That(btnRoot.ShowClrMembers, Is.True);
                    Assert.That(btnRoot.VisibleEntries.Any(e => e.Name == nameof(Visual.Bounds)), Is.True);
                });

                btnRoot.Filter.FilterText = "Margin";
                btnRoot.Filter.UseCaseSensitive = true;
                btnRoot.Filter.UseWholeWord = true;
                btnRoot.ShowUnsetProperties = false;
                btnRoot.ShowReadOnlyProperties = false;
                btnRoot.ShowAttachedProperties = false;
                btnRoot.ShowClrMembers = false;
                btnRoot.ShowNonPublicMembers = true;

                btnStyles.Filter.FilterText = "Background";
                btnStyles.Filter.UseRegex = true;
                btnStyles.ShowInactiveFrames = true;

                // Switch selection to Border: all Properties & Styles filter states persist.
                vm.SelectTarget(border);
                var borderStyles = vm.CurrentStyles;
                vm.SelectedDetailsTab = ElementsDetailsTab.Properties;
                var borderRoot = vm.CurrentProperties?.NavigationFrames[0];
                Assert.That(borderRoot, Is.Not.Null);
                Assert.That(borderStyles, Is.Not.Null);
                if (borderRoot is null || borderStyles is null)
                {
                    return;
                }

                Assert.Multiple(() =>
                {
                    Assert.That(borderRoot.Filter.FilterText, Is.EqualTo("Margin"));
                    Assert.That(borderRoot.Filter.UseCaseSensitive, Is.True);
                    Assert.That(borderRoot.Filter.UseWholeWord, Is.True);
                    Assert.That(borderRoot.Filter.UseRegex, Is.False);
                    Assert.That(borderRoot.ShowUnsetProperties, Is.False);
                    Assert.That(borderRoot.ShowReadOnlyProperties, Is.False);
                    Assert.That(borderRoot.ShowAttachedProperties, Is.False);
                    Assert.That(borderRoot.ShowClrMembers, Is.False);
                    Assert.That(borderRoot.ShowNonPublicMembers, Is.True);
                    Assert.That(borderRoot.ShowOnlyModified, Is.False);
                    Assert.That(borderRoot.VisibleEntries.Any(e => e.Name == nameof(Border.Margin)), Is.True);
                    Assert.That(borderRoot.VisibleEntries.All(e => e.Name.Contains("Margin", StringComparison.Ordinal)), Is.True);

                    Assert.That(borderStyles.Filter.FilterText, Is.EqualTo("Background"));
                    Assert.That(borderStyles.Filter.UseRegex, Is.True);
                    Assert.That(borderStyles.ShowInactiveFrames, Is.True);
                });

                // Only modified in session filters down to session-edited properties and persists on drill-in.
                var marginEntry = borderRoot.VisibleEntries.First(e => e.Name == nameof(Border.Margin));
                Assert.That(marginEntry.TrySetValue(new Thickness(16), out _), Is.True);
                borderRoot.Filter.FilterText = string.Empty;
                borderRoot.ShowOnlyModified = true;
                Assert.Multiple(() =>
                {
                    Assert.That(borderRoot.VisibleEntries.Count, Is.EqualTo(1));
                    Assert.That(borderRoot.VisibleEntries[0].Name, Is.EqualTo(nameof(Border.Margin)));
                });

                // Disable ShowOnlyModified temporarily to open Background sub-object, then re-enable before drilling in.
                borderRoot.ShowOnlyModified = false;
                var bgEntry = borderRoot.VisibleEntries.First(e => e.Name == nameof(Border.Background));
                borderRoot.Filter.FilterText = "Background";
                borderRoot.ShowOnlyModified = true;
                vm.CurrentProperties?.OpenEntry(borderRoot, bgEntry);

                var childPane = vm.CurrentProperties?.CurrentFrame;
                Assert.That(childPane, Is.Not.Null);
                Assert.That(childPane, Is.Not.SameAs(borderRoot));
                Assert.Multiple(() =>
                {
                    Assert.That(childPane?.Filter.FilterText, Is.Empty);
                    Assert.That(childPane?.Filter.UseCaseSensitive, Is.True);
                    Assert.That(childPane?.Filter.UseWholeWord, Is.True);
                    Assert.That(childPane?.ShowUnsetProperties, Is.False);
                    Assert.That(childPane?.ShowReadOnlyProperties, Is.False);
                    Assert.That(childPane?.ShowAttachedProperties, Is.False);
                    Assert.That(childPane?.ShowClrMembers, Is.False);
                    Assert.That(childPane?.ShowNonPublicMembers, Is.True);
                    Assert.That(childPane?.ShowOnlyModified, Is.True);
                });

                // Clearing ShowOnlyModified on child pane reveals SolidColorBrush entries.
                if (childPane is not null)
                {
                    childPane.ShowOnlyModified = false;
                    Assert.That(childPane.VisibleEntries.Count, Is.GreaterThan(0));
                }
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void PropertiesAndEditors_HandleNegativeFlagsNonListEnumerableAndGenericDictionary()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var container = new CollectionContainer();
            var registry = DefaultPropertyEditorRegistry.Create();
            using var explorer = new PropertiesExplorerViewModel(
                container,
                "Container",
                registry,
                NullPropertyMutationRecorder.Instance,
                [],
                () => false);
            var rootPane = explorer.NavigationFrames[0];

            // Signed negative [Flags] enum does not throw OverflowException.
            var flagsEntry = rootPane.VisibleEntries.First(e => e.Name == nameof(CollectionContainer.Permissions));
            var flagsProvider = registry.Resolve(flagsEntry);
            Assert.That(flagsProvider, Is.InstanceOf<FlagsEnumPropertyEditorProvider>());
            var context = new PropertyEditorContext(
                flagsEntry,
                explorer,
                () => { },
                v => (flagsEntry.TrySetValue(v, out var err), err));
            var editor = flagsProvider.CreateInlineEditor(context);
            Assert.That(editor, Is.InstanceOf<Button>());
            if (editor is Button button)
            {
                Assert.DoesNotThrow(() => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            }

            // Non-IList IEnumerable (HashSet<string>) renders real snapshot values.
            var tagsEntry = rootPane.VisibleEntries.First(e => e.Name == nameof(CollectionContainer.Tags));
            tagsEntry.OpenEntryCommand.Execute(null);
            var tagsPane = explorer.CurrentFrame;
            Assert.That(tagsPane, Is.Not.Null);
            if (tagsPane is not null)
            {
                var tagValues = tagsPane.VisibleEntries
                    .Where(e => e.Kind == PropertyEntryKind.CollectionItem)
                    .Select(e => e.Value?.ToString())
                    .ToList();
                Assert.That(tagValues, Is.EquivalentTo(["alpha", "beta"]));
            }

            explorer.GoBackCommand.Execute(null);

            // Generic IDictionary<int, string> renders real snapshot values.
            var lookupEntry = rootPane.VisibleEntries.First(e => e.Name == nameof(CollectionContainer.Lookup));
            lookupEntry.OpenEntryCommand.Execute(null);
            var lookupPane = explorer.CurrentFrame;
            Assert.That(lookupPane, Is.Not.Null);
            if (lookupPane is not null)
            {
                var answerEntry = lookupPane.VisibleEntries.First(e => e.Name == "42");
                Assert.That(answerEntry.Value, Is.EqualTo("answer"));
            }
        });
    }

    [Test]
    public void ContainerPane_SwitchesSections_SortsThreeState_BlocksReorder_AndInspectsComplexKey()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var list = new List<string> { "Charlie", "Alpha", "Bravo" };
            using var explorer = CreateExplorer(list, "Items");
            var pane = explorer.NavigationFrames[0];

            Assert.Multiple(() =>
            {
                Assert.That(pane.IsContainerPane, Is.True);
                Assert.That(pane.IsShowingContainerElements, Is.True);
                Assert.That(pane.VisibleEntries.All(e => e.Kind == PropertyEntryKind.CollectionItem), Is.True);
                Assert.That(pane.VisibleEntries.All(e => !e.ShowGroupHeader), Is.True);
            });

            // Switch to Properties section: only container object properties appear.
            pane.SwitchToPropertiesCommand.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(pane.IsShowingObjectProperties, Is.True);
                Assert.That(pane.VisibleEntries.Any(e => e.Name == nameof(List<string>.Count)), Is.True);
                Assert.That(pane.VisibleEntries.Any(e => e.Kind == PropertyEntryKind.CollectionItem), Is.False);
            });

            pane.SwitchToElementsCommand.Execute(null);
            Assert.That(pane.VisibleEntries.Select(e => e.Value), Is.EqualTo(new[] { "Charlie", "Alpha", "Bravo" }));

            // Three-state Value sort: Ascending -> Descending -> None; reorder disabled while sorted.
            pane.SortByValueCommand.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(pane.VisibleEntries.Select(e => e.Value), Is.EqualTo(new[] { "Alpha", "Bravo", "Charlie" }));
                Assert.That(pane.VisibleEntries.All(e => e.IsReorderBlockedByView), Is.True);
                Assert.That(pane.VisibleEntries.All(e => !e.CanMoveUp && !e.CanMoveDown), Is.True);
            });

            pane.SortByValueCommand.Execute(null);
            Assert.That(pane.VisibleEntries.Select(e => e.Value), Is.EqualTo(new[] { "Charlie", "Bravo", "Alpha" }));

            pane.SortByValueCommand.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(pane.VisibleEntries.Select(e => e.Value), Is.EqualTo(new[] { "Charlie", "Alpha", "Bravo" }));
                Assert.That(pane.VisibleEntries.All(e => !e.IsReorderBlockedByView), Is.True);
            });

            // Filtering also blocks reorder.
            pane.Filter.FilterText = "Alpha";
            Assert.That(pane.VisibleEntries.All(e => e.IsReorderBlockedByView), Is.True);

            // Complex Dictionary key supports InspectKeyCommand.
            var dict = new ResourceDictionary
            {
                [typeof(Button)] = "ButtonStyle",
            };
            using var dictExplorer = CreateExplorer(dict, "Resources");
            var dictPane = dictExplorer.NavigationFrames[0];
            var typeKeyEntry = dictPane.VisibleEntries.Single();
            Assert.Multiple(() =>
            {
                Assert.That(typeKeyEntry.Name, Is.EqualTo("typeof(Button)"));
                Assert.That(typeKeyEntry.CanInspectKey, Is.True);
            });

            typeKeyEntry.InspectKeyCommand.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(dictExplorer.NavigationFrames, Has.Count.EqualTo(2));
                Assert.That(dictExplorer.CurrentFrame?.Target, Is.EqualTo(typeof(Button)));
            });
        });
    }

    [Test]
    public void ContainerPane_ScopesAddButton_AndReordersAtomically()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var ledger = new DevToolsChangeLedger(new CompositeSourceLocator([]));
            var list = new List<string> { "Zero", "One", "Two", "Three" };
            using var explorer = CreateExplorer(list, "Items", ledger);
            var pane = explorer.NavigationFrames[0];

            // ShowAddItemButton is true only in Elements section of mutable containers.
            Assert.That(pane.ShowAddItemButton, Is.True);
            pane.SwitchToPropertiesCommand.Execute(null);
            Assert.That(pane.ShowAddItemButton, Is.False);
            pane.SwitchToElementsCommand.Execute(null);
            Assert.That(pane.ShowAddItemButton, Is.True);

            // Dictionary behaves identically for Add button scoping.
            var dict = new Dictionary<string, int> { ["a"] = 1 };
            using var dictExplorer = CreateExplorer(dict, "Dict");
            var dictPane = dictExplorer.NavigationFrames[0];
            Assert.That(dictPane.ShowAddItemButton, Is.True);
            dictPane.SwitchToPropertiesCommand.Execute(null);
            Assert.That(dictPane.ShowAddItemButton, Is.False);

            // Non-growable containers never show Add button.
            using var arrayExplorer = CreateExplorer(new[] { 1, 2 }, "Array");
            Assert.That(arrayExplorer.NavigationFrames[0].ShowAddItemButton, Is.False);
            using var readOnlyExplorer = CreateExplorer(new System.Collections.ObjectModel.ReadOnlyCollection<int>([1, 2]), "ReadOnly");
            Assert.That(readOnlyExplorer.NavigationFrames[0].ShowAddItemButton, Is.False);

            // Empty mutable list keeps column header and Add button visible on Elements (including when filtered).
            using var emptyExplorer = CreateExplorer(new List<string>(), "Empty");
            var emptyPane = emptyExplorer.NavigationFrames[0];
            Assert.Multiple(() =>
            {
                Assert.That(emptyPane.ShowContainerColumnHeader, Is.True);
                Assert.That(emptyPane.ShowAddItemButton, Is.True);
            });
            emptyPane.Filter.FilterText = "missing";
            Assert.Multiple(() =>
            {
                Assert.That(emptyPane.ShowContainerColumnHeader, Is.True);
                Assert.That(emptyPane.ShowAddItemButton, Is.True);
            });
            emptyPane.Filter.FilterText = string.Empty;
            emptyPane.SwitchToPropertiesCommand.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(emptyPane.ShowContainerColumnHeader, Is.False);
                Assert.That(emptyPane.ShowAddItemButton, Is.False);
            });

            // Unevaluated Deferred sequence hides column header.
            using var deferredExplorer = CreateExplorer(Enumerable.Range(0, 5).Select(i => i), "Deferred");
            Assert.That(deferredExplorer.NavigationFrames[0].ShowContainerColumnHeader, Is.False);

            // MoveCollectionItemTo performs atomic single move + single ledger entry.
            var movedDown = pane.MoveCollectionItemTo(pane.VisibleEntries[0], 2);
            Assert.Multiple(() =>
            {
                Assert.That(movedDown, Is.True);
                Assert.That(list, Is.EqualTo(new[] { "One", "Two", "Zero", "Three" }));
                Assert.That(pane.VisibleEntries.Select(e => e.Value), Is.EqualTo(new[] { "One", "Two", "Zero", "Three" }));
                Assert.That(ledger.Entries, Has.Count.EqualTo(1));
                Assert.That(ledger.Entries[0].LastMutationKind, Is.EqualTo(PropertyMutationKind.CollectionMove));
            });

            var movedUp = pane.MoveCollectionItemTo(pane.VisibleEntries[2], 0);
            Assert.Multiple(() =>
            {
                Assert.That(movedUp, Is.True);
                Assert.That(list, Is.EqualTo(new[] { "Zero", "One", "Two", "Three" }));
                Assert.That(ledger.Entries, Has.Count.EqualTo(2));
                Assert.That(ledger.Entries[1].LastMutationKind, Is.EqualTo(PropertyMutationKind.CollectionMove));
            });

            // Reorder blocked when sorted or filtered.
            pane.SortByValueCommand.Execute(null);
            Assert.That(pane.MoveCollectionItemTo(pane.VisibleEntries[0], 2), Is.False);
            pane.SortByValueCommand.Execute(null);
            pane.SortByValueCommand.Execute(null);
            pane.Filter.FilterText = "Zero";
            Assert.That(pane.MoveCollectionItemTo(pane.VisibleEntries[0], 1), Is.False);

            // Pure insertion-to-target index helper.
            Assert.Multiple(() =>
            {
                Assert.That(OpenDevTools.Avalonia.Views.Elements.Properties.CollectionReorderDragHandler.ComputeTargetIndex(0, 0), Is.EqualTo(0));
                Assert.That(OpenDevTools.Avalonia.Views.Elements.Properties.CollectionReorderDragHandler.ComputeTargetIndex(0, 1), Is.EqualTo(0));
                Assert.That(OpenDevTools.Avalonia.Views.Elements.Properties.CollectionReorderDragHandler.ComputeTargetIndex(0, 2), Is.EqualTo(1));
                Assert.That(OpenDevTools.Avalonia.Views.Elements.Properties.CollectionReorderDragHandler.ComputeTargetIndex(0, 4), Is.EqualTo(3));
                Assert.That(OpenDevTools.Avalonia.Views.Elements.Properties.CollectionReorderDragHandler.ComputeTargetIndex(2, 0), Is.EqualTo(0));
                Assert.That(OpenDevTools.Avalonia.Views.Elements.Properties.CollectionReorderDragHandler.ComputeTargetIndex(2, 2), Is.EqualTo(2));
                Assert.That(OpenDevTools.Avalonia.Views.Elements.Properties.CollectionReorderDragHandler.ComputeTargetIndex(2, 3), Is.EqualTo(2));
                Assert.That(OpenDevTools.Avalonia.Views.Elements.Properties.CollectionReorderDragHandler.ComputeTargetIndex(2, 4), Is.EqualTo(3));
            });
        });
    }

    [Test]
    public void PropertyPaneViewModel_ShowOnlyModified_RebuildsWhenLedgerChangesExternally()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var ledger = new DevToolsChangeLedger(new CompositeSourceLocator([]));
            var button = new Button { Width = 100 };
            using var explorer = CreateExplorer(button, "Button", ledger);
            var pane = explorer.NavigationFrames[0];
            pane.ShowOnlyModified = true;

            Assert.That(pane.VisibleEntries.Any(e => e.Name == nameof(Control.Width)), Is.False);

            ledger.RecordMutation(new PropertyMutationRecord(
                Target: button,
                PropertyPath: "Button.Width",
                PropertyName: nameof(Control.Width),
                AvaloniaProperty: Control.WidthProperty,
                OldValue: 100.0,
                NewValue: 220.0,
                Timestamp: DateTimeOffset.UtcNow,
                OldPriority: BindingPriority.LocalValue,
                HadLocalValue: true));

            Assert.That(pane.VisibleEntries.Any(e => e.Name == nameof(Control.Width)), Is.True);

            var entry = ledger.Entries[0];
            ledger.Revert(entry);

            Assert.That(pane.VisibleEntries.Any(e => e.Name == nameof(Control.Width)), Is.False);
        });
    }

    [Test]
    public void NavigationHistory_SupportsAuxiliaryKeyAndSetDrillIn_BackAndForward()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var dict = new ResourceDictionary
            {
                [typeof(Button)] = "Btn",
            };
            using var dictExplorer = CreateExplorer(dict, "Resources");
            var dictPane = dictExplorer.NavigationFrames[0];
            dictPane.VisibleEntries.Single().InspectKeyCommand.Execute(null);
            Assert.That(dictExplorer.CurrentFrame?.Target, Is.EqualTo(typeof(Button)));

            dictExplorer.GoBackCommand.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(dictExplorer.AddressError, Is.Null);
                Assert.That(dictExplorer.CurrentFrame?.Target, Is.SameAs(dict));
            });

            dictExplorer.GoForwardCommand.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(dictExplorer.AddressError, Is.Null);
                Assert.That(dictExplorer.CurrentFrame?.Target, Is.EqualTo(typeof(Button)));
            });

            var set = new HashSet<Button> { new() { Name = "SetBtn" } };
            using var setExplorer = CreateExplorer(set, "Buttons");
            var setPane = setExplorer.NavigationFrames[0];
            var setEntry = setPane.VisibleEntries.Single();
            setEntry.OpenEntryCommand.Execute(null);
            Assert.That(setExplorer.CurrentFrame?.Target, Is.InstanceOf<Button>());
            setExplorer.GoBackCommand.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(setExplorer.AddressError, Is.Null);
                Assert.That(setExplorer.CurrentFrame?.Target, Is.SameAs(set));
            });
            setExplorer.GoForwardCommand.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(setExplorer.AddressError, Is.Null);
                Assert.That(setExplorer.CurrentFrame?.Target, Is.InstanceOf<Button>());
            });
        });
    }

    [Test]
    public void ContainerPane_CanPin_FilterBarCount_FocusAvaloniaProperty_AndPathCulture()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var list = new List<string> { "one" };
            using var explorer = CreateExplorer(list, "Items");
            var pane = explorer.NavigationFrames[0];
            Assert.That(pane.VisibleEntries[0].CanPin, Is.False);
            pane.SwitchToPropertiesCommand.Execute(null);
            Assert.That(pane.VisibleEntries.First(e => e.Name == nameof(List<string>.Count)).CanPin, Is.True);

            using var buttonExplorer = CreateExplorer(new Button(), "Btn");
            var buttonPane = buttonExplorer.NavigationFrames[0];
            var filterBarCountNotified = false;
            buttonPane.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PropertyPaneViewModel.ShowFilterBarCount))
                {
                    filterBarCountNotified = true;
                }
            };
            Assert.That(buttonPane.ShowFilterBarCount, Is.True);
            buttonExplorer.Mode = PropertiesExplorerMode.Columns;
            Assert.Multiple(() =>
            {
                Assert.That(buttonPane.ShowFilterBarCount, Is.False);
                Assert.That(filterBarCountNotified, Is.True);
            });

            var styles = new global::Avalonia.Styling.Styles();
            using var stylesExplorer = CreateExplorer(styles, "Styles");
            var stylesPane = stylesExplorer.NavigationFrames[0];
            Assert.That(stylesPane.IsShowingContainerElements, Is.True);
            stylesPane.FocusAvaloniaProperty(StyledElement.NameProperty);
            // Styles is AvaloniaObject; FocusAvaloniaProperty switches to Properties section even if property isn't registered.
            Assert.That(stylesPane.IsShowingObjectProperties, Is.True);

            var previousCulture = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                var decimalDict = new Dictionary<double, string> { [1.5] = "one-half", [15.0] = "fifteen" };
                var token = PropertyPathResolver.FormatDictionaryKeyToken(1.5);
                Assert.That(token, Is.EqualTo("[\"1.5\"]"));
                Assert.That(PropertyPathResolver.TryResolve(new { Map = decimalDict }, "Root", $"Map{token}", out var chain, out var err), Is.True, err);
                Assert.That(chain[^1].Target, Is.EqualTo("one-half"));

                var dottedDict = new Dictionary<string, string> { ["a.b"] = "dotted" };
                Assert.That(PropertyPathResolver.TryResolve(new { Map = dottedDict }, "Root", "Map[a.b]", out var dotChain, out var dotErr), Is.True, dotErr);
                Assert.That(dotChain[^1].Target, Is.EqualTo("dotted"));
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = previousCulture;
            }
        });
    }

    [Test]
    public void DraftValueEntry_ClearsOnTypeSwitch_AndDispose_AndCollectionChangeDoesNotDoubleRebuild()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var oc = new System.Collections.ObjectModel.ObservableCollection<object> { "first" };
            using var explorer = CreateExplorer(oc, "Items");
            var pane = explorer.NavigationFrames[0];

            pane.PrepareAddDraft();
            var firstDraft = pane.DraftValueEntry;
            Assert.That(firstDraft, Is.Not.Null);
            pane.NewItemText = "stale";
            if (pane.AddableTypes.Count > 1)
            {
                pane.SelectedAddType = pane.AddableTypes[1];
                Assert.That(pane.NewItemText, Is.Empty);
                Assert.That(pane.DraftValueEntry, Is.Not.SameAs(firstDraft));
            }

            pane.NewItemText = "added";
            Assert.That(pane.TryAddItem(), Is.True);
            var changedCount = 0;
            pane.VisibleEntries.CollectionChanged += (_, _) => changedCount++;
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.That(changedCount, Is.EqualTo(0));
        });
    }

    [Test]
    public void PropertyPaneView_ViewModelDirectProperty_NotifiesBindingsOnDataContextSwap()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            using var explorer1 = CreateExplorer(new List<string> { "Alpha" }, "List1");
            using var explorer2 = CreateExplorer(new List<string> { "Beta" }, "List2");
            var view = new PropertyPaneView();
            var window = new Window
            {
                Width = 480,
                Height = 280,
                Content = view,
            };

            var notifications = new List<PropertyPaneViewModel?>();
            view.PropertyChanged += (_, e) =>
            {
                if (e.Property == PropertyPaneView.ViewModelProperty)
                {
                    notifications.Add(view.ViewModel);
                }
            };

            try
            {
                view.DataContext = explorer1.NavigationFrames[0];
                window.Show();
                window.UpdateLayout();
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var host1 = view.GetVisualDescendants().OfType<PropertyRowEditorHost>().FirstOrDefault();
                Assert.Multiple(() =>
                {
                    Assert.That(view.ViewModel, Is.SameAs(explorer1.NavigationFrames[0]));
                    Assert.That(notifications, Has.Count.EqualTo(1));
                    Assert.That(notifications[0], Is.SameAs(explorer1.NavigationFrames[0]));
                    Assert.That(host1, Is.Not.Null);
                    Assert.That(host1?.Explorer, Is.SameAs(explorer1));
                });

                view.DataContext = explorer2.NavigationFrames[0];
                window.UpdateLayout();
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var host2 = view.GetVisualDescendants().OfType<PropertyRowEditorHost>().FirstOrDefault();
                Assert.Multiple(() =>
                {
                    Assert.That(view.ViewModel, Is.SameAs(explorer2.NavigationFrames[0]));
                    Assert.That(notifications, Has.Count.EqualTo(2));
                    Assert.That(notifications[1], Is.SameAs(explorer2.NavigationFrames[0]));
                    Assert.That(host2, Is.Not.Null);
                    Assert.That(host2?.Explorer, Is.SameAs(explorer2));
                });
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Flags]
    private enum SignedFlags
    {
        None = 0,
        Read = 1,
        Write = 2,
        All = -1,
    }

    private sealed class CollectionContainer
    {
        public HashSet<string> Tags { get; } = ["alpha", "beta"];

        public Dictionary<int, string> Lookup { get; } = new() { [42] = "answer" };

        public SignedFlags Permissions { get; set; } = SignedFlags.Read | SignedFlags.All;
    }

    private static PropertiesExplorerViewModel CreateExplorer(
        object target,
        string label,
        IPropertyMutationRecorder? recorder = null)
    {
        return new PropertiesExplorerViewModel(
            target,
            label,
            DefaultPropertyEditorRegistry.Create(),
            recorder ?? NullPropertyMutationRecorder.Instance,
            [],
            () => false);
    }
}
