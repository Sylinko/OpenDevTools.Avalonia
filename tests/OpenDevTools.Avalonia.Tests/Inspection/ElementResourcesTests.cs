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
using OpenDevTools.Avalonia.Views.Elements;
using OpenDevTools.Avalonia.Views.Elements.Properties;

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
                var resourcesVm = elementsVm.CurrentResources;
                Assert.That(resourcesVm, Is.Not.Null);
                if (resourcesVm is null)
                {
                    return;
                }

                // Lazy: resources are not enumerated before the Resources tab is activated.
                Assert.That(resourcesVm.IsViewActive, Is.False);
                Assert.That(resourcesVm.Resources, Is.Empty);

                elementsVm.SelectedDetailsTab = ElementsDetailsTab.Resources;
                Assert.That(elementsVm.IsResourcesTab, Is.True);
                Assert.That(resourcesVm.IsViewActive, Is.True);
                Assert.That(resourcesVm.Resources.Any(r => r.KeyText == "LocalOnlyToken"), Is.True);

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
                PropertyEditorRegistry.CreateDefault(),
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
                PropertyEditorRegistry.CreateDefault(),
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
