using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Views.Elements;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

namespace OpenDevTools.Avalonia.Tests.Inspection;

[TestFixture]
public class PropertyPaneValueSourceTests
{
    private sealed class SampleVm : INotifyPropertyChanged
    {
        private string _title = "Initial";

        public string Title
        {
            get => _title;
            set
            {
                if (_title == value)
                {
                    return;
                }

                _title = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class PushObservable<T> : IObservable<T>
    {
        private IObserver<T>? _observer;

        public IDisposable Subscribe(IObserver<T> observer)
        {
            _observer = observer;
            return new CallbackDisposable(() => _observer = null);
        }

        public void Push(T value) => _observer?.OnNext(value);

        private sealed class CallbackDisposable(Action onDispose) : IDisposable
        {
            public void Dispose() => onDispose();
        }
    }

    private static PropertiesExplorerViewModel CreateExplorer(
        object target,
        IPropertyMutationRecorder? recorder = null,
        Action<object, AvaloniaProperty?>? navigateToElement = null)
    {
        return new PropertiesExplorerViewModel(
            target,
            target.GetType().Name,
            DefaultPropertyEditorRegistry.Create(),
            recorder ?? new InMemoryPropertyMutationRecorder(),
            [],
            static () => false,
            navigateToElement: navigateToElement);
    }

    [Test]
    public void SourceChips_ReflectExpressionKindsErrorsAndInheritedState()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "Hello" };
            var root = new Border { Name = "RootHost" };
            root.Resources["ChipBrush"] = Brushes.CornflowerBlue;
            root.Bind(TextElement.ForegroundProperty, new DynamicResourceExtension("ChipBrush"));
            root.Bind(Border.BackgroundProperty, new DynamicResourceExtension("ChipBrush"));

            var tb = new TextBlock { DataContext = vm };
            root.Child = tb;

            tb.Bind(TextBlock.TextProperty, CompiledBinding.Create<SampleVm, string>(static x => x.Title));
            tb.Bind(Control.TagProperty, new ReflectionBinding("Title"));
            tb.Bind(Visual.OpacityProperty, new ReflectionBinding("MissingOpacityPath"));
            tb.Bind(TextBlock.FontFamilyProperty, new TemplateBinding(Control.TagProperty));
            var multi = new MultiBinding { StringFormat = "{0}" };
            multi.Bindings.Add(new ReflectionBinding("Title"));
            tb.Bind(ToolTip.TipProperty, multi);
            var obs = new PushObservable<double>();
            tb.Bind(Layoutable.WidthProperty, obs);
            obs.Push(120);
            tb.SetValue(Layoutable.HeightProperty, 42.0);

            using var explorer = CreateExplorer(tb);
            var pane = explorer.CurrentFrame;
            Assert.That(pane, Is.Not.Null);
            if (pane is null)
            {
                return;
            }

            var textEntry = FindEntry(pane, TextBlock.TextProperty);
            Assert.That(textEntry.SourceBadgeText, Is.EqualTo("Bind"));
            Assert.That(textEntry.IsBindingChip, Is.True);
            Assert.That(textEntry.IsCompiledBindingChip, Is.True);
            Assert.That(textEntry.SourceChipIconKind, Is.EqualTo(DevIconKind.Link));
            Assert.That(textEntry.HasSourceChipIcon, Is.True);

            var tagEntry = FindEntry(pane, Control.TagProperty);
            Assert.That(tagEntry.SourceBadgeText, Is.EqualTo("Bind"));
            Assert.That(tagEntry.IsBindingChip, Is.True);
            Assert.That(tagEntry.IsCompiledBindingChip, Is.False);

            var brokenEntry = FindEntry(pane, Visual.OpacityProperty);
            Assert.That(brokenEntry.Priority, Is.EqualTo(BindingPriority.Unset));
            Assert.That(brokenEntry.HasActiveExpression, Is.True);
            Assert.That(brokenEntry.HasBindingError, Is.True);
            Assert.That(brokenEntry.IsUnset, Is.False);
            Assert.That(brokenEntry.SourceBadgeText, Is.EqualTo("Bind !"));
            Assert.That(brokenEntry.IsErrorChip, Is.True);
            Assert.That(brokenEntry.SourceChipIconKind, Is.EqualTo(DevIconKind.AlertTriangle));

            var templateEntry = FindEntry(pane, TextBlock.FontFamilyProperty);
            Assert.That(templateEntry.SourceBadgeText, Is.EqualTo("Tpl"));
            Assert.That(templateEntry.IsTemplateBindingChip, Is.True);
            Assert.That(templateEntry.SourceChipIconKind, Is.EqualTo(DevIconKind.Layers));

            var multiEntry = FindEntry(pane, ToolTip.TipProperty);
            Assert.That(multiEntry.SourceBadgeText, Is.EqualTo("Multi"));
            Assert.That(multiEntry.IsBindingChip, Is.True);
            Assert.That(multiEntry.SourceChipIconKind, Is.EqualTo(DevIconKind.Braces));

            var obsEntry = FindEntry(pane, Layoutable.WidthProperty);
            Assert.That(obsEntry.SourceBadgeText, Is.EqualTo("Obs"));
            Assert.That(obsEntry.IsObservableChip, Is.True);

            var localEntry = FindEntry(pane, Layoutable.HeightProperty);
            Assert.That(localEntry.SourceBadgeText, Is.EqualTo("Local"));
            Assert.That(localEntry.HasActiveExpression, Is.False);
            Assert.That(localEntry.HasSourceChipIcon, Is.False);

            var fgEntry = FindEntry(pane, TextElement.ForegroundProperty);
            Assert.That(fgEntry.Priority, Is.EqualTo(BindingPriority.Inherited));
            Assert.That(fgEntry.SourceBadgeText, Is.EqualTo("Inherit"));
            Assert.That(fgEntry.IsInheritedChip, Is.True);
            Assert.That(fgEntry.SourceChipIconKind, Is.EqualTo(DevIconKind.CornerLeftUp));

            var rootExplorer = CreateExplorer(root);
            using (rootExplorer)
            {
                var rootPane = rootExplorer.CurrentFrame;
                Assert.That(rootPane, Is.Not.Null);
                if (rootPane is null)
                {
                    return;
                }

                var resEntry = FindEntry(rootPane, Border.BackgroundProperty);
                Assert.That(resEntry.SourceBadgeText, Is.EqualTo("Res"));
                Assert.That(resEntry.IsResourceChip, Is.True);
                Assert.That(resEntry.SourceChipIconKind, Is.EqualTo(DevIconKind.Diamond));
            }
        });
    }

    [Test]
    public void Filters_KeepBrokenBindingWhenUnsetHidden_AndFilterExpressionsAndErrors()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "Value" };
            var tb = new TextBlock { DataContext = vm };
            tb.Bind(TextBlock.TextProperty, new ReflectionBinding("Title"));
            tb.Bind(Visual.OpacityProperty, new ReflectionBinding("NoSuchOpacity"));
            tb.SetValue(Layoutable.WidthProperty, 100.0);

            using var explorer = CreateExplorer(tb);
            var pane = explorer.CurrentFrame;
            Assert.That(pane, Is.Not.Null);
            if (pane is null)
            {
                return;
            }

            pane.ShowUnsetProperties = false;
            Assert.That(pane.VisibleEntries.Any(e => ReferenceEquals(e.AvaloniaProperty, Visual.OpacityProperty)), Is.True);

            pane.ShowOnlyExpressions = true;
            Assert.That(pane.HasCustomFilterOptions, Is.True);
            Assert.That(pane.VisibleEntries.Any(e => ReferenceEquals(e.AvaloniaProperty, TextBlock.TextProperty)), Is.True);
            Assert.That(pane.VisibleEntries.Any(e => ReferenceEquals(e.AvaloniaProperty, Visual.OpacityProperty)), Is.True);
            Assert.That(pane.VisibleEntries.Any(e => ReferenceEquals(e.AvaloniaProperty, Layoutable.WidthProperty)), Is.False);

            pane.ShowOnlyBindingErrors = true;
            Assert.That(pane.VisibleEntries.Count, Is.EqualTo(1));
            Assert.That(pane.VisibleEntries[0].AvaloniaProperty, Is.EqualTo(Visual.OpacityProperty));

            var captured = pane.CaptureFilterState();
            Assert.That(captured.ShowOnlyExpressions, Is.True);
            Assert.That(captured.ShowOnlyBindingErrors, Is.True);

            Assert.That(pane.FocusAvaloniaProperty(Layoutable.WidthProperty), Is.True);
            Assert.That(pane.ShowOnlyExpressions, Is.False);
            Assert.That(pane.ShowOnlyBindingErrors, Is.False);

            pane.ShowOnlyExpressions = true;
            Assert.That(pane.ResetFilterOptionsCommand.CanExecute(null), Is.True);
            pane.ResetFilterOptionsCommand.Execute(null);
            Assert.That(pane.ShowOnlyExpressions, Is.False);
            Assert.That(pane.ShowOnlyBindingErrors, Is.False);
            Assert.That(pane.HasCustomFilterOptions, Is.False);
        });
    }

    [Test]
    public void SearchText_MatchesResourceKeyBindingPathAndErrorMessage()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm();
            var border = new Border { DataContext = vm };
            border.Resources["SpecialBrandBrush"] = Brushes.Teal;
            border.Bind(Border.BackgroundProperty, new DynamicResourceExtension("SpecialBrandBrush"));
            border.Bind(Control.TagProperty, new ReflectionBinding("CustomUniqueBindingPath"));
            border.Bind(Visual.OpacityProperty, new ReflectionBinding("MissingUniqueTargetProp"));

            using var explorer = CreateExplorer(border);
            var pane = explorer.CurrentFrame;
            Assert.That(pane, Is.Not.Null);
            if (pane is null)
            {
                return;
            }

            Assert.That(FindEntry(pane, Border.BackgroundProperty).SearchText, Does.Contain("SpecialBrandBrush"));
            Assert.That(FindEntry(pane, Control.TagProperty).SearchText, Does.Contain("CustomUniqueBindingPath"));
            var brokenSearch = FindEntry(pane, Visual.OpacityProperty).SearchText;
            Assert.That(brokenSearch, Does.Contain("MissingUniqueTargetProp"));
            Assert.That(brokenSearch, Does.Contain("Bind !"));

            pane.Filter.FilterText = "SpecialBrandBrush";
            Assert.That(pane.VisibleEntries.Any(e => ReferenceEquals(e.AvaloniaProperty, Border.BackgroundProperty)), Is.True);
            Assert.That(pane.VisibleEntries.Any(e => ReferenceEquals(e.AvaloniaProperty, Control.TagProperty)), Is.False);
        });
    }

    [Test]
    public void BuildSourceChipToolTip_IncludesLazyInheritanceOriginExpressionOverrideAndError()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "Bound" };
            var root = new Border { Name = "ThemeHost" };
            root.Resources["AccentFg"] = Brushes.Orange;
            root.Bind(TextElement.ForegroundProperty, new DynamicResourceExtension("AccentFg"));
            root.Bind(Border.BackgroundProperty, new DynamicResourceExtension("AccentFg"));

            var middle = new Panel();
            var tb = new TextBlock { DataContext = vm };
            middle.Children.Add(tb);
            root.Child = middle;

            tb.Bind(TextBlock.TextProperty, new ReflectionBinding("Title"));
            tb.SetValue(TextBlock.TextProperty, "LocalOverride");
            tb.Bind(Visual.OpacityProperty, new ReflectionBinding("DoesNotExist"));

            using var explorer = CreateExplorer(tb);
            var pane = explorer.CurrentFrame;
            Assert.That(pane, Is.Not.Null);
            if (pane is null)
            {
                return;
            }

            var fgTip = FindEntry(pane, TextElement.ForegroundProperty).BuildSourceChipToolTip();
            Assert.That(fgTip, Does.Contain("Inherited"));
            Assert.That(fgTip, Does.Contain("Border#ThemeHost"));
            Assert.That(fgTip, Does.Contain("AccentFg"));
            Assert.That(fgTip, Does.Contain("Click to inspect value source"));

            var textTip = FindEntry(pane, TextBlock.TextProperty).BuildSourceChipToolTip();
            Assert.That(textTip, Does.Contain("ReflectionBinding"));
            Assert.That(textTip, Does.Contain("{Binding Title}"));
            Assert.That(textTip, Does.Contain("Warning: Temporarily overridden by a local value"));

            var errorTip = FindEntry(pane, Visual.OpacityProperty).BuildSourceChipToolTip();
            Assert.That(errorTip, Does.Contain("Error:"));
            Assert.That(errorTip, Does.Contain("DoesNotExist"));

            var rootExplorer = CreateExplorer(root);
            using (rootExplorer)
            {
                var rootPane = rootExplorer.CurrentFrame;
                Assert.That(rootPane, Is.Not.Null);
                if (rootPane is null)
                {
                    return;
                }

                var resTip = FindEntry(rootPane, Border.BackgroundProperty).BuildSourceChipToolTip();
                Assert.That(resTip, Does.Contain("DynamicResource"));
                Assert.That(resTip, Does.Contain("{DynamicResource AccentFg}"));
            }
        });
    }

    [Test]
    public void Commands_DetachUpdateTargetUpdateSourceAndInspectValueSource_WorkEndToEnd()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "Initial" };
            var tb = new TextBlock { DataContext = vm };
            tb.Bind(
                TextBlock.TextProperty,
                new ReflectionBinding("Title")
                {
                    Mode = BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.Explicit,
                });

            var recorder = new InMemoryPropertyMutationRecorder();
            using var explorer = CreateExplorer(tb, recorder);
            var pane = explorer.CurrentFrame;
            Assert.That(pane, Is.Not.Null);
            if (pane is null)
            {
                return;
            }

            ValueSourceInspectRequestEventArgs? inspected = null;
            pane.ValueSourceInspectRequested += (_, args) => inspected = args;

            var textEntry = FindEntry(pane, TextBlock.TextProperty);
            Assert.That(textEntry.CanInspectValueSource, Is.True);
            Assert.That(textEntry.CanUpdateBindingTarget, Is.True);
            Assert.That(textEntry.CanUpdateBindingSource, Is.True);
            Assert.That(textEntry.CanDetachBinding, Is.True);
            Assert.That(textEntry.CopyExpressionCommand.CanExecute(null), Is.True);

            textEntry.InspectValueSourceCommand.Execute(null);
            Assert.That(inspected, Is.Not.Null);
            Assert.That(inspected?.Entry, Is.SameAs(textEntry));
            Assert.That(inspected?.Anchor, Is.Null);

            var dummyAnchor = new Button();
            pane.RequestInspectValueSource(textEntry, dummyAnchor);
            Assert.That(inspected?.Anchor, Is.SameAs(dummyAnchor));

            tb.SetCurrentValue(TextBlock.TextProperty, "EditedText");
            Assert.That(vm.Title, Is.EqualTo("Initial"));
            textEntry.UpdateBindingSourceCommand.Execute(null);
            Assert.That(vm.Title, Is.EqualTo("EditedText"));

            vm.Title = "FromViewModel";
            textEntry.UpdateBindingTargetCommand.Execute(null);
            Assert.That(tb.Text, Is.EqualTo("FromViewModel"));

            textEntry.DetachBindingCommand.Execute(null);
            Assert.That(textEntry.HasActiveExpression, Is.False);
            Assert.That(textEntry.CanDetachBinding, Is.False);
            Assert.That(tb.Text, Is.EqualTo("FromViewModel"));
            Assert.That(recorder.Records, Has.Count.EqualTo(1));
            vm.Title = "AfterDetach";
            Assert.That(tb.Text, Is.EqualTo("FromViewModel"));
        });
    }

    [Test]
    public void ElementsViewModel_NavigateToElementAndProperty_SelectsTargetSwitchesTabAndFocusesProperty()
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
            var child = new TextBlock { Name = "TargetText", Text = "Hello" };
            var window = new Window { Content = new Border { Child = child } };
            window.Show();
            try
            {
                using var elementsVm = new ElementsViewModel(session);
                elementsVm.SelectedDetailsTab = ElementsDetailsTab.Styles;

                elementsVm.NavigateToElementAndProperty(child, TextBlock.TextProperty);

                Assert.That(elementsVm.SelectedNode?.Target, Is.SameAs(child));
                Assert.That(elementsVm.SelectedDetailsTab, Is.EqualTo(ElementsDetailsTab.Properties));
                Assert.That(elementsVm.CurrentProperties?.CanNavigateToElement, Is.True);
                Assert.That(elementsVm.CurrentProperties?.SourceLocator, Is.SameAs(session.SourceLocator));
                Assert.That(elementsVm.CurrentProperties?.SourceNavigator, Is.SameAs(session.SourceNavigationService));
                Assert.That(elementsVm.CurrentProperties?.SnippetReader, Is.SameAs(session.SourceSnippetReader));
                Assert.That(elementsVm.CurrentProperties?.CurrentFrame?.SelectedEntry?.AvaloniaProperty, Is.EqualTo(TextBlock.TextProperty));
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static PropertyEntry FindEntry(PropertyPaneViewModel pane, AvaloniaProperty property)
    {
        var entry = pane.VisibleEntries.FirstOrDefault(e => ReferenceEquals(e.AvaloniaProperty, property));
        Assert.That(entry, Is.Not.Null, $"Expected PropertyEntry for {property.OwnerType.Name}.{property.Name}.");
        return entry ?? throw new InvalidOperationException("Entry missing.");
    }

    private sealed class InMemoryPropertyMutationRecorder : IPropertyMutationRecorder
    {
        public List<PropertyMutationRecord> Records { get; } = [];

        public event EventHandler<PropertyMutationRecord>? MutationRecorded;

        public event EventHandler? EntriesChanged;

        public void RecordMutation(PropertyMutationRecord record)
        {
            Records.Add(record);
            MutationRecorded?.Invoke(this, record);
            EntriesChanged?.Invoke(this, EventArgs.Empty);
        }

        public bool IsModified(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name) => false;

        public bool RevertProperty(object target, AvaloniaProperty? avaloniaProperty, PropertyEntryKind kind, string name) => false;
    }
}
