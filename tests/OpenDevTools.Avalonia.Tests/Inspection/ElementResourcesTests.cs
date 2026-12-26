using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;
using OpenDevTools.Avalonia.Inspection.Resources;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.Changes;
using OpenDevTools.Avalonia.Services.SourceMapping;
using OpenDevTools.Avalonia.Views.Elements;
using OpenDevTools.Avalonia.Views.Elements.Properties;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

namespace OpenDevTools.Avalonia.Tests.Inspection;

[TestFixture]
public class ElementResourcesTests
{
    [Test]
    public void ElementsViewModel_DefaultTabIsProperties_AndResourcesActivationTracksSelectedTab()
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
            var hostBorder = new Border { Name = "HostBorder" };
            hostBorder.Resources["LocalOnlyToken"] = Colors.CornflowerBlue;
            var hostWindow = new Window { Width = 240, Height = 160, Content = hostBorder };
            hostWindow.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                session.RootRegistry.RefreshHostTopLevels();

                using var elementsVm = new ElementsViewModel(session);
                Assert.That(elementsVm.SelectedDetailsTab, Is.EqualTo(ElementsDetailsTab.Properties));
                Assert.That(elementsVm.IsPropertiesTab, Is.True);

                elementsVm.SelectTarget(hostBorder);

                // Lazy: inactive details sub-tab VMs are not constructed until activated.
                Assert.Multiple(() =>
                {
                    Assert.That(elementsVm.CurrentProperties, Is.Not.Null);
                    Assert.That(elementsVm.CurrentLayout, Is.Null);
                    Assert.That(elementsVm.CurrentStyles, Is.Null);
                    Assert.That(elementsVm.CurrentResources, Is.Null);
                    Assert.That(elementsVm.CurrentEvents, Is.Null);
                });

                elementsVm.SelectedDetailsTab = ElementsDetailsTab.Resources;
                var resourcesVm = elementsVm.CurrentResources;
                Assert.That(resourcesVm, Is.Not.Null);
                if (resourcesVm is null)
                {
                    return;
                }

                Assert.That(elementsVm.IsResourcesTab, Is.True);
                Assert.That(resourcesVm.IsViewActive, Is.True);
                Assert.That(resourcesVm.Resources.Any(r => r.KeyText == "LocalOnlyToken"), Is.True);

                // Repeat visits reuse the already constructed VM instance.
                elementsVm.SelectedDetailsTab = ElementsDetailsTab.Properties;
                elementsVm.SelectedDetailsTab = ElementsDetailsTab.Resources;
                Assert.That(elementsVm.CurrentResources, Is.SameAs(resourcesVm));

                elementsVm.SelectedDetailsTab = ElementsDetailsTab.Styles;
                Assert.That(elementsVm.IsResourcesTab, Is.False);
                Assert.That(resourcesVm.IsViewActive, Is.False);
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    [Test]
    public void ResourceScopeResolver_InspectScopedResources_ReportsTiersThemeVariantsAndShadowing()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            const string SharedKey = "Test.ElementResources.Shared";
            const string AncestorKey = "Test.ElementResources.AncestorOnly";
            const string AppOnlyKey = "Test.ElementResources.AppOnly";
            const string ThemeKey = "Test.ElementResources.ThemeColor";

            app.Resources[SharedKey] = Brushes.Red;
            app.Resources[AppOnlyKey] = 42.0;

            try
            {
                var ancestor = new Border { Name = "AncestorBox" };
                ancestor.Resources[SharedKey] = Brushes.Green;
                ancestor.Resources[AncestorKey] = "FromAncestor";

                var darkDict = new ResourceDictionary { [ThemeKey] = Colors.Black };
                var lightDict = new ResourceDictionary { [ThemeKey] = Colors.White };
                var defaultDict = new ResourceDictionary { [ThemeKey] = Colors.Gray };
                ancestor.Resources.ThemeDictionaries[ThemeVariant.Dark] = darkDict;
                ancestor.Resources.ThemeDictionaries[ThemeVariant.Light] = lightDict;
                ancestor.Resources.ThemeDictionaries[ThemeVariant.Default] = defaultDict;

                var child = new Border { Name = "ChildBox" };
                child.Resources[SharedKey] = Brushes.Blue;
                ancestor.Child = child;

                var darkSnapshot = ResourceScopeResolver.InspectScopedResources(child, ThemeVariant.Dark);
                Assert.That(darkSnapshot.EffectiveThemeVariant, Is.EqualTo(ThemeVariant.Dark));

                var sharedDefs = darkSnapshot.Definitions.Where(d => d.KeyText == SharedKey).ToList();
                Assert.That(sharedDefs, Has.Count.EqualTo(3));
                Assert.Multiple(() =>
                {
                    Assert.That(sharedDefs[0].ScopeTier, Is.EqualTo(ResourceScopeTier.Local));
                    Assert.That(sharedDefs[0].IsOwnedByTarget, Is.True);
                    Assert.That(sharedDefs[0].IsShadowed, Is.False);
                    Assert.That(sharedDefs[0].OwnerHost, Is.SameAs(child));

                    Assert.That(sharedDefs[1].ScopeTier, Is.EqualTo(ResourceScopeTier.Ancestor));
                    Assert.That(sharedDefs[1].IsShadowed, Is.True);
                    Assert.That(sharedDefs[1].ShadowedByOwnerLabel, Is.EqualTo("Border#ChildBox"));
                    Assert.That(sharedDefs[1].OwnerHost, Is.SameAs(ancestor));

                    Assert.That(sharedDefs[2].ScopeTier, Is.EqualTo(ResourceScopeTier.Application));
                    Assert.That(sharedDefs[2].IsShadowed, Is.True);
                    Assert.That(sharedDefs[2].ShadowedByOwnerLabel, Is.EqualTo("Border#ChildBox"));
                    Assert.That(sharedDefs[2].OwnerHost, Is.SameAs(app));
                });

                var winningDarkTheme = darkSnapshot.Definitions.FirstOrDefault(d => d.KeyText == ThemeKey && !d.IsShadowed);
                Assert.That(winningDarkTheme, Is.Not.Null);
                Assert.Multiple(() =>
                {
                    Assert.That(winningDarkTheme?.Value, Is.EqualTo(Colors.Black));
                    Assert.That(winningDarkTheme?.MatchedThemeVariant, Is.EqualTo(ThemeVariant.Dark));
                });

                var shadowedDefaultTheme = darkSnapshot.Definitions.FirstOrDefault(d => d.KeyText == ThemeKey && d.IsShadowed);
                Assert.That(shadowedDefaultTheme, Is.Not.Null);
                Assert.That(shadowedDefaultTheme?.MatchedThemeVariant, Is.EqualTo(ThemeVariant.Default));

                var lightSnapshot = ResourceScopeResolver.InspectScopedResources(child, ThemeVariant.Light);
                var winningLightTheme = lightSnapshot.Definitions.FirstOrDefault(d => d.KeyText == ThemeKey && !d.IsShadowed);
                Assert.That(winningLightTheme?.Value, Is.EqualTo(Colors.White));
                Assert.That(lightSnapshot.Definitions.Any(d => d.KeyText == AncestorKey && !d.IsShadowed), Is.True);
                Assert.That(lightSnapshot.Definitions.Any(d => d.KeyText == AppOnlyKey && !d.IsShadowed), Is.True);
            }
            finally
            {
                app.Resources.Remove(SharedKey);
                app.Resources.Remove(AppOnlyKey);
            }
        });
    }

    [Test]
    public void ElementResourcesViewModel_FiltersByScopeShadowedTextAndFocusResourceKey()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            const string SharedKey = "Test.Filter.Shared";
            const string LocalKey = "Test.Filter.LocalUnique";
            const string AncestorKey = "Test.Filter.AncestorUnique";
            const string AppKey = "Test.Filter.AppUnique";

            app.Resources[SharedKey] = Brushes.Red;
            app.Resources[AppKey] = Brushes.Yellow;

            using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
            try
            {
                var ancestor = new Border { Name = "Ancestor" };
                ancestor.Resources[SharedKey] = Brushes.Green;
                ancestor.Resources[AncestorKey] = Brushes.Teal;

                var child = new Border { Name = "Target" };
                child.Resources[SharedKey] = Brushes.Blue;
                child.Resources[LocalKey] = Colors.Orange;
                ancestor.Child = child;

                using var vm = new ElementResourcesViewModel(
                    child,
                    session,
                    static () => null,
                    isInitiallyActive: false);

                Assert.That(vm.Resources, Is.Empty);

                vm.IsViewActive = true;
                Assert.That(vm.Resources.Any(r => r.KeyText == LocalKey), Is.True);
                Assert.That(vm.Resources.Any(r => r.KeyText == SharedKey && r.IsShadowed), Is.False);

                vm.Scope = ElementResourceScopeFilter.Local;
                Assert.That(vm.Resources.Any(r => r.KeyText == LocalKey), Is.True);
                Assert.That(vm.Resources.Any(r => r.KeyText == AncestorKey), Is.False);
                Assert.That(vm.Resources.Any(r => r.KeyText == AppKey), Is.False);

                vm.Scope = ElementResourceScopeFilter.Ancestors;
                Assert.That(vm.Resources.Any(r => r.KeyText == AncestorKey), Is.True);
                Assert.That(vm.Resources.Any(r => r.KeyText == LocalKey), Is.False);

                vm.Scope = ElementResourceScopeFilter.Application;
                Assert.That(vm.Resources.Any(r => r.KeyText == AppKey), Is.True);
                Assert.That(vm.Resources.Any(r => r.KeyText == LocalKey), Is.False);

                vm.Scope = ElementResourceScopeFilter.All;
                vm.ShowShadowed = true;
                Assert.That(vm.Resources.Count(r => r.KeyText == SharedKey), Is.EqualTo(3));
                vm.ShowShadowed = false;

                vm.Scope = ElementResourceScopeFilter.Application;
                vm.Filter.FilterText = "NoMatchAnything";
                Assert.That(vm.HasNoResources, Is.True);

                ElementResourceEntryViewModel? focused = null;
                vm.FocusEntryRequested += (_, entry) => focused = entry;
                vm.FocusResourceKey(LocalKey);

                Assert.That(vm.Scope, Is.EqualTo(ElementResourceScopeFilter.All));
                Assert.That(vm.Filter.FilterText, Is.Empty);
                Assert.That(vm.SelectedResource?.KeyText, Is.EqualTo(LocalKey));
                Assert.That(focused?.KeyText, Is.EqualTo(LocalKey));
            }
            finally
            {
                app.Resources.Remove(SharedKey);
                app.Resources.Remove(AppKey);
            }
        });
    }

    [Test]
    public void Popover_RevealInResources_SwitchesTabSelectsKeyAndKeepsPropertiesAddressBarClean()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            const string TokenKey = "Test.Reveal.SurfaceBrush";
            app.Resources[TokenKey] = Brushes.SlateBlue;

            using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
            var target = new Border { Name = "SurfaceBox" };
            target.Bind(Border.BackgroundProperty, new DynamicResourceExtension(TokenKey));

            var hostWindow = new Window { Width = 240, Height = 160, Content = target };
            hostWindow.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                session.RootRegistry.RefreshHostTopLevels();

                using var elementsVm = new ElementsViewModel(session);
                elementsVm.SelectTarget(target);
                var explorer = elementsVm.CurrentProperties;
                var pane = explorer?.CurrentFrame;
                Assert.That(pane, Is.Not.Null);
                if (explorer is null || pane is null)
                {
                    return;
                }

                var entry = pane.VisibleEntries.FirstOrDefault(e => ReferenceEquals(e.AvaloniaProperty, Border.BackgroundProperty));
                Assert.That(entry, Is.Not.Null);
                if (entry is null)
                {
                    return;
                }

                using var popover = new PropertyValueSourcePopoverViewModel(pane, entry);
                Assert.That(popover.CanRevealInResources, Is.True);

                var closed = false;
                popover.CloseRequested += (_, _) => closed = true;
                popover.RevealInResourcesCommand.Execute(null);

                Assert.That(closed, Is.True);
                Assert.That(elementsVm.SelectedDetailsTab, Is.EqualTo(ElementsDetailsTab.Resources));
                Assert.That(elementsVm.CurrentResources?.SelectedResource?.KeyText, Is.EqualTo(TokenKey));
                Assert.That(explorer.NavigationFrames, Has.Count.EqualTo(1));
                Assert.That(explorer.CurrentFrame?.Target, Is.SameAs(target));
            }
            finally
            {
                hostWindow.Close();
                app.Resources.Remove(TokenKey);
            }
        });
    }

    [Test]
    public void PropertiesExplorer_AuxiliaryNavigation_UsesArrowSeparatorAndRestoresHistoryCleanly()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var border = new Border { Tag = "RootTag" };
            var auxObject = new Border { Name = "AuxTarget" };

            using var explorer = new PropertiesExplorerViewModel(
                border,
                "Border",
                DefaultPropertyEditorRegistry.Create(),
                new NoOpMutationRecorder(),
                [],
                static () => false);

            var rootPane = explorer.CurrentFrame;
            Assert.That(rootPane, Is.Not.Null);
            if (rootPane is null)
            {
                return;
            }

            explorer.OpenAuxiliaryTarget(rootPane, auxObject, "Tag");
            Assert.That(explorer.AddressText, Is.EqualTo("Border \u2192 Tag"));
            Assert.That(explorer.Breadcrumbs, Has.Count.EqualTo(2));
            Assert.That(explorer.Breadcrumbs[1].IsAuxiliary, Is.True);
            Assert.That(explorer.Breadcrumbs[1].SeparatorText, Is.EqualTo("\u2192"));
            Assert.That(rootPane.VisibleEntries.Any(e => e.IsActiveDrillIn), Is.False);

            explorer.NavigateBack();
            Assert.That(explorer.HasAddressError, Is.False);
            Assert.That(explorer.CurrentFrame?.Target, Is.SameAs(border));
            Assert.That(explorer.CanGoForward, Is.True);

            explorer.NavigateForward();
            Assert.That(explorer.HasAddressError, Is.False);
            Assert.That(explorer.CurrentFrame?.Target, Is.SameAs(auxObject));
            Assert.That(explorer.AddressText, Is.EqualTo("Border \u2192 Tag"));

            explorer.BeginEditAddress();
            Assert.That(explorer.EditableAddressText, Is.EqualTo("Border"));
            explorer.CommitAddressEdit();
            Assert.That(explorer.HasAddressError, Is.False);
            Assert.That(explorer.CurrentFrame?.Target, Is.SameAs(border));
        });
    }

    [Test]
    public void ElementResourcesViewModel_ReactivationRefreshesAndSummaryIsClean()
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
            var ancestor = new Border();
            ancestor.Resources["Test.Reactivate.Shadowed"] = Brushes.Gray;
            var child = new Border();
            child.Resources["Test.Reactivate.Shadowed"] = Brushes.Teal;
            ancestor.Child = child;

            using var vm = new ElementResourcesViewModel(child, session, static () => null, isInitiallyActive: false);
            vm.IsViewActive = true;
            Assert.That(vm.SummaryText, Does.Contain("resources"));
            Assert.That(vm.SummaryText, Does.Not.Contain(" / "));
            Assert.That(vm.SummaryText, Does.Contain("shadowed"));

            vm.IsViewActive = false;
            child.Resources["Test.Reactivate.AddedWhileInactive"] = Brushes.Gold;
            vm.IsViewActive = true;
            Assert.That(vm.Resources.Any(r => r.KeyText == "Test.Reactivate.AddedWhileInactive"), Is.True);
        });
    }

    [Test]
    public void PropertyPaneView_HiddenInstance_DoesNotOpenDuplicatePopover()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var target = new TextBlock { Text = "Hello" };
            target.Bind(TextBlock.TextProperty, new ReflectionBinding("Text"));

            using var explorer = new PropertiesExplorerViewModel(
                target,
                "TextBlock",
                DefaultPropertyEditorRegistry.Create(),
                new NoOpMutationRecorder(),
                [],
                static () => false);
            var pane = explorer.CurrentFrame;
            Assert.That(pane, Is.Not.Null);
            if (pane is null)
            {
                return;
            }

            var visibleView = new PropertyPaneView { DataContext = pane, IsVisible = true };
            var hiddenView = new PropertyPaneView { DataContext = pane, IsVisible = false };
            var window = new Window
            {
                Width = 600,
                Height = 480,
                Content = new Grid { Children = { visibleView, hiddenView } },
            };
            window.Show();
            try
            {
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var entry = pane.VisibleEntries.FirstOrDefault(e => ReferenceEquals(e.AvaloniaProperty, TextBlock.TextProperty));
                Assert.That(entry, Is.Not.Null);
                if (entry is null)
                {
                    return;
                }

                pane.RequestInspectValueSource(entry);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                Assert.That(visibleView.ActiveValueSourcePopoverViewModel, Is.Not.Null);
                Assert.That(hiddenView.ActiveValueSourcePopoverViewModel, Is.Null);

                visibleView.CloseValueSourcePopover();
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void ElementResourcesViewModel_EditResource_UpdatesDynamicResourceExportsAndReverts()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            const string BrushKey = "Test.Edit.ThemeBrush";
            const string DoubleKey = "Test.Edit.CornerDouble";
            var originalBrush = new SolidColorBrush(Colors.CornflowerBlue);
            var darkDict = new ResourceDictionary
            {
                [BrushKey] = originalBrush,
            };

            using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
            var border = new Border { Name = "EditTarget" };
            border.Resources.ThemeDictionaries[ThemeVariant.Dark] = darkDict;
            border.Resources[DoubleKey] = 4.0;
            border.Bind(Border.BackgroundProperty, new DynamicResourceExtension(BrushKey));

            var window = new Window { Width = 240, Height = 160, RequestedThemeVariant = ThemeVariant.Dark, Content = border };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                session.RootRegistry.RefreshHostTopLevels();

                using var vm = new ElementResourcesViewModel(border, session, static () => null, isInitiallyActive: true);
                vm.FocusResourceKey(BrushKey);
                var editorEntry = vm.SelectedResourceEditorEntry;
                Assert.That(vm.CanEditSelectedResource, Is.True);
                Assert.That(editorEntry, Is.Not.Null);
                if (editorEntry is null)
                {
                    return;
                }

                var updatedBrush = new SolidColorBrush(Colors.Coral);
                Assert.That(editorEntry.TrySetValue(updatedBrush, out var err), Is.True, err);
                vm.RefreshSnapshot();

                // Editor entry instance stays stable across RefreshSnapshot().
                Assert.That(vm.SelectedResourceEditorEntry, Is.SameAs(editorEntry));
                Assert.That(((ISolidColorBrush?)border.Background)?.Color, Is.EqualTo(Colors.Coral));

                var ledger = session.ChangeLedger;
                Assert.That(ledger.TotalCount, Is.EqualTo(1));
                var change = ledger.Entries[0];
                Assert.That(change.IsResourceDictionaryTarget, Is.True);
                Assert.That(change.ResourceThemeVariant, Is.EqualTo(ThemeVariant.Dark));
                Assert.That(change.CanRevert, Is.True);

                var export = new ChangeExportService(new DefaultXamlValueSerializer(), new SourceSnippetReader());
                Assert.That(export.FormatEntryXaml(change), Is.EqualTo($"<SolidColorBrush x:Key=\"{BrushKey}\" Color=\"#FF7F50\"/>"));
                Assert.That(export.ExportAiPrompt([change]), Does.Contain("ThemeVariant: `Dark`"));

                Assert.That(vm.CanRevertSelectedResource, Is.True);
                vm.RevertSelectedResourceCommand.Execute(null);
                Assert.That(ledger.TotalCount, Is.Zero);
                Assert.That(((ISolidColorBrush?)border.Background)?.Color, Is.EqualTo(Colors.CornflowerBlue));

                // Verify primitive double export too.
                vm.FocusResourceKey(DoubleKey);
                Assert.That(vm.SelectedResourceEditorEntry?.TrySetValue(12.5, out err), Is.True, err);
                Assert.That(export.FormatEntryXaml(ledger.Entries[0]), Is.EqualTo($"<x:Double x:Key=\"{DoubleKey}\">12.5</x:Double>"));
                vm.RevertSelectedResourceCommand.Execute(null);
                Assert.That(border.Resources[DoubleKey], Is.EqualTo(4.0));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void ElementResourcesViewModel_OverrideLocally_CoalescesAndRevertsByRemovingKey()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            const string SharedKey = "Test.Override.SharedBrush";
            var appBrush = new SolidColorBrush(Colors.SlateGray);
            app.Resources[SharedKey] = appBrush;
            try
            {
                using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
                var child = new Border { Name = "OverrideChild" };
                child.Bind(Border.BackgroundProperty, new DynamicResourceExtension(SharedKey));

                var window = new Window { Width = 240, Height = 160, Content = child };
                window.Show();
                try
                {
                    Dispatcher.UIThread.RunJobs();
                    session.RootRegistry.RefreshHostTopLevels();

                    using var vm = new ElementResourcesViewModel(child, session, static () => null, isInitiallyActive: true);
                    vm.FocusResourceKey(SharedKey);
                    Assert.That(vm.CanOverrideLocally, Is.True);
                    Assert.That(vm.SelectedResourceEditScopeNote, Does.Contain("DynamicResource consumers"));

                    vm.OverrideLocallyCommand.Execute(null);
                    Assert.That(child.Resources.ContainsKey(SharedKey), Is.True);
                    Assert.That(vm.SelectedResource?.IsLocalTier, Is.True);
                    Assert.That(vm.CanOverrideLocally, Is.False);
                    Assert.That(session.ChangeLedger.TotalCount, Is.EqualTo(1));
                    Assert.That(session.ChangeLedger.Entries[0].OriginallyHadDictionaryKey, Is.False);
                    Assert.That(session.ChangeLedger.Entries[0].OldValueSummary, Is.EqualTo("(not defined)"));

                    // Tweaking the newly created local override coalesces into the same ledger entry.
                    var localOverrideBrush = new SolidColorBrush(Colors.MediumSeaGreen);
                    var localEditor = vm.SelectedResourceEditorEntry;
                    Assert.That(localEditor, Is.Not.Null);
                    if (localEditor is null)
                    {
                        return;
                    }

                    Assert.That(localEditor.TrySetValue(localOverrideBrush, out var err), Is.True, err);
                    Assert.That(session.ChangeLedger.TotalCount, Is.EqualTo(1));
                    Assert.That(((ISolidColorBrush?)app.Resources[SharedKey])?.Color, Is.EqualTo(Colors.SlateGray));
                    Assert.That(((ISolidColorBrush?)child.Background)?.Color, Is.EqualTo(Colors.MediumSeaGreen));

                    // Reverting removes the local key and restores App resource inheritance.
                    Assert.That(session.ChangeLedger.Revert(session.ChangeLedger.Entries[0]), Is.True);
                    Assert.That(child.Resources.ContainsKey(SharedKey), Is.False);
                    Assert.That(((ISolidColorBrush?)child.Background)?.Color, Is.EqualTo(Colors.SlateGray));
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                app.Resources.Remove(SharedKey);
            }
        });
    }

    [Test]
    public void PropertiesExplorer_ResourceDictionaryEntry_CanRevert()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            const string Key = "Test.PropsDict.Thickness";
            var dict = new ResourceDictionary { [Key] = new Thickness(4) };
            var ledger = new DevToolsChangeLedger(new NullSourceLocator());
            using var explorer = new PropertiesExplorerViewModel(
                dict,
                "ResourceDictionary",
                DefaultPropertyEditorRegistry.Create(),
                ledger,
                [],
                static () => false);
            var pane = explorer.CurrentFrame;
            Assert.That(pane, Is.Not.Null);
            var entry = pane?.VisibleEntries.FirstOrDefault(e => Equals(e.DictionaryKey, Key));
            Assert.That(entry, Is.Not.Null);
            if (entry is null)
            {
                return;
            }

            Assert.That(entry.TrySetValue(new Thickness(16), out var err), Is.True, err);
            Assert.That(dict[Key], Is.EqualTo(new Thickness(16)));
            Assert.That(ledger.TotalCount, Is.EqualTo(1));
            Assert.That(ledger.Entries[0].CanRevert, Is.True);
            Assert.That(entry.CanRevertSessionChange, Is.True);

            entry.RevertSessionChange();
            Assert.That(dict[Key], Is.EqualTo(new Thickness(4)));
            Assert.That(ledger.TotalCount, Is.Zero);
        });
    }

    [Test]
    public void ElementResourcesViewModel_ComplexThemeResource_IsReadOnlyButOverrideable()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            const string ThemeKey = "Test.ReadOnly.ControlTheme";
            app.Resources[ThemeKey] = new ControlTheme(typeof(Border));
            try
            {
                using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
                var child = new Border { Name = "ThemeChild" };
                var window = new Window { Width = 240, Height = 160, Content = child };
                window.Show();
                try
                {
                    Dispatcher.UIThread.RunJobs();
                    session.RootRegistry.RefreshHostTopLevels();

                    using var vm = new ElementResourcesViewModel(child, session, static () => null, isInitiallyActive: true);
                    vm.FocusResourceKey(ThemeKey);
                    Assert.That(vm.CanEditSelectedResource, Is.False);
                    Assert.That(vm.CanOverrideLocally, Is.True);
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                app.Resources.Remove(ThemeKey);
            }
        });
    }

    [Test]
    public void ElementResourcesViewModel_GroupsEntriesContiguouslyByOwner_AndExposesVisibleGroups()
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
            var ancestor = new Border { Name = "OuterHost" };
            ancestor.Resources["Test.Group.A"] = Brushes.Gray;
            ancestor.Resources["Test.Group.B"] = Brushes.Silver;
            var child = new Border { Name = "InnerHost" };
            child.Resources["Test.Group.Local"] = Brushes.Teal;
            ancestor.Child = child;

            using var vm = new ElementResourcesViewModel(child, session, static () => null, isInitiallyActive: true);
            var groups = vm.GetVisibleGroups();
            Assert.That(groups.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(groups[0].FirstEntry.IsFirstInGroup, Is.True);
            Assert.That(groups[0].FirstEntry.IsFirstVisibleGroup, Is.True);
            Assert.That(groups[0].FirstEntry.GroupCountText, Is.EqualTo(groups[0].Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(groups[0].FirstEntry.GroupHeaderText, Does.StartWith("Local ("));

            var outerGroup = groups.FirstOrDefault(g => g.Title.Contains("OuterHost", StringComparison.Ordinal));
            Assert.That(outerGroup.Count, Is.EqualTo(2));
            Assert.That(outerGroup.FirstEntry.IsAlternateRow, Is.False);
            var outerIndex = vm.Resources.IndexOf(outerGroup.FirstEntry);
            Assert.That(vm.Resources[outerIndex + 1].IsFirstInGroup, Is.False);
            Assert.That(vm.Resources[outerIndex + 1].IsAlternateRow, Is.True);
        });
    }

    private sealed class NullSourceLocator : ISourceLocator
    {
        public SourceLocation? Locate(object target) => null;

        public SourceLocation? LocateResource(IResourceDictionary dictionary, object key) => null;
    }

    private sealed class NoOpMutationRecorder : IPropertyMutationRecorder
    {
        public event EventHandler<PropertyMutationRecord>? MutationRecorded
        {
            add { }
            remove { }
        }

        public event EventHandler? EntriesChanged
        {
            add { }
            remove { }
        }

        public void RecordMutation(PropertyMutationRecord record)
        {
        }

        public bool IsModified(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name) => false;

        public bool RevertProperty(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name) => false;
    }
}
