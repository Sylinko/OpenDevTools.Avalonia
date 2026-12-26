using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services.Changes;

namespace OpenDevTools.Avalonia.Tests.Inspection;

[TestFixture]
public class PropertyValueSourceTests
{
    private sealed class SampleVm : INotifyPropertyChanged
    {
        private string _title = "Initial";
        private int _count = 7;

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

        public int Count
        {
            get => _count;
            set
            {
                if (_count == value)
                {
                    return;
                }

                _count = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Count)));
            }
        }

        public NestedVm Nested { get; } = new();

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class NestedVm
    {
        public string Label { get; set; } = "World";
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

    [Test]
    public void CompiledBinding_SummaryAndProvenance_ExposesNodesAndDistinguishesFromReflection()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm();
            var textBlock = new TextBlock { DataContext = vm };
            var compiled = CompiledBinding.Create<SampleVm, string>(static x => x.Nested.Label);
            textBlock.Bind(TextBlock.TextProperty, compiled);

            var summary = AvaloniaInternals.GetPropertyValueSourceSummary(textBlock, TextBlock.TextProperty);
            Assert.That(summary.Priority, Is.EqualTo(BindingPriority.LocalValue));
            Assert.That(summary.ExpressionKind, Is.EqualTo(PropertyExpressionKind.CompiledBinding));
            Assert.That(summary.HasActiveExpression, Is.True);
            Assert.That(summary.HasBindingError, Is.False);
            Assert.That(summary.IsLocalBinding, Is.True);
            Assert.That(summary.ExpressionSummary, Is.EqualTo("Nested.Label"));
            Assert.That(summary.ExpressionXamlText, Is.EqualTo("{Binding Nested.Label}"));

            var provenance = AvaloniaInternals.GetPropertyValueProvenance(textBlock, TextBlock.TextProperty);
            Assert.That(provenance.Binding, Is.Not.Null);
            Assert.That(provenance.Binding?.Kind, Is.EqualTo(PropertyExpressionKind.CompiledBinding));
            Assert.That(provenance.Binding?.Nodes.Count, Is.GreaterThanOrEqualTo(3));
            Assert.That(provenance.Binding?.Nodes[0].Kind, Is.EqualTo(PropertyBindingNodeKind.DataContext));
            Assert.That(provenance.Binding?.Nodes[0].Value, Is.SameAs(vm));
            Assert.That(provenance.Binding?.Nodes[^1].Value, Is.EqualTo("World"));
            Assert.That(provenance.Binding?.CanEditAsReflectionBinding, Is.True);

            var recipe = AvaloniaInternals.CaptureLocalExpressionRecipe(textBlock, TextBlock.TextProperty) as ReflectionBindingRecipe;
            Assert.That(recipe, Is.Not.Null);
            Assert.That(recipe?.Path, Is.EqualTo("Nested.Label"));
            Assert.That(recipe?.WasConvertedFromCompiled, Is.True);
        });
    }

    [Test]
    public void ReflectionBinding_TwoWayAndRelativeSource_ExposesModeNodesAndUpdateActions()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "Start" };
            var textBlock = new TextBlock { DataContext = vm };
            textBlock.Bind(
                TextBlock.TextProperty,
                new ReflectionBinding("Title")
                {
                    Mode = BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.Explicit,
                });

            var summary = AvaloniaInternals.GetPropertyValueSourceSummary(textBlock, TextBlock.TextProperty);
            Assert.That(summary.ExpressionKind, Is.EqualTo(PropertyExpressionKind.ReflectionBinding));
            Assert.That(summary.BindingMode, Is.EqualTo(BindingMode.TwoWay));

            textBlock.SetCurrentValue(TextBlock.TextProperty, "Edited");
            Assert.That(vm.Title, Is.EqualTo("Start"));

            var updatedSource = AvaloniaInternals.TryUpdateBindingSource(textBlock, TextBlock.TextProperty);
            Assert.That(updatedSource, Is.True);
            Assert.That(vm.Title, Is.EqualTo("Edited"));

            vm.Title = "FromVm";
            var updatedTarget = AvaloniaInternals.TryUpdateBindingTarget(textBlock, TextBlock.TextProperty);
            Assert.That(updatedTarget, Is.True);
            Assert.That(textBlock.Text, Is.EqualTo("FromVm"));

            var host = new Border { Tag = "HostTag" };
            var child = new TextBlock();
            host.Child = child;
            child.Bind(
                TextBlock.TextProperty,
                new ReflectionBinding("Tag")
                {
                    RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor) { AncestorType = typeof(Border) },
                });

            var relProvenance = AvaloniaInternals.GetPropertyValueProvenance(child, TextBlock.TextProperty);
            Assert.That(relProvenance.Binding, Is.Not.Null);
            Assert.That(relProvenance.Binding?.Nodes.Any(n => n.Kind == PropertyBindingNodeKind.VisualAncestor), Is.True);
            Assert.That(relProvenance.Binding?.Nodes.Any(n => n.IsElementNode), Is.True);
        });
    }

    [Test]
    public void BrokenBinding_AtUnsetPriority_ReportsErrorAndPinpointsFailedNode()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm();
            var textBlock = new TextBlock { DataContext = vm };
            textBlock.Bind(TextBlock.TextProperty, new ReflectionBinding("Nested.MissingProperty"));

            var summary = AvaloniaInternals.GetPropertyValueSourceSummary(textBlock, TextBlock.TextProperty);
            Assert.That(summary.Priority, Is.EqualTo(BindingPriority.Unset));
            Assert.That(summary.HasActiveExpression, Is.True);
            Assert.That(summary.HasBindingError, Is.True);
            Assert.That(summary.ErrorType, Is.EqualTo(BindingErrorType.Error));
            Assert.That(summary.ErrorMessage, Does.Contain("MissingProperty"));

            var provenance = AvaloniaInternals.GetPropertyValueProvenance(textBlock, TextBlock.TextProperty);
            Assert.That(provenance.Binding, Is.Not.Null);
            var failedNode = provenance.Binding?.Nodes.FirstOrDefault(n => n.IsFailedNode);
            Assert.That(failedNode, Is.Not.Null);
            Assert.That(failedNode?.IsUnsetValue, Is.True);
            Assert.That(failedNode?.SegmentText, Does.Contain("MissingProperty"));
        });
    }

    [Test]
    public void LocalLiteralShadowingStyleDynamicResource_SummaryReportsLocal_PrecedenceShowsShadowedStyle()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var border = new Border();
            border.Resources["AccentBrush"] = Brushes.Blue;
            var style = new Style(x => x.OfType<Border>());
            style.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AccentBrush")));
            border.Styles.Add(style);
            border.ApplyStyling();

            var beforeOverride = AvaloniaInternals.GetPropertyValueSourceSummary(border, Border.BackgroundProperty);
            Assert.That(beforeOverride.Priority, Is.EqualTo(BindingPriority.Style));
            Assert.That(beforeOverride.ExpressionKind, Is.EqualTo(PropertyExpressionKind.DynamicResource));
            Assert.That(beforeOverride.IsLocalBinding, Is.False);

            border.SetValue(Border.BackgroundProperty, Brushes.Green);

            var afterOverride = AvaloniaInternals.GetPropertyValueSourceSummary(border, Border.BackgroundProperty);
            Assert.That(afterOverride.Priority, Is.EqualTo(BindingPriority.LocalValue));
            Assert.That(afterOverride.ExpressionKind, Is.EqualTo(PropertyExpressionKind.None));
            Assert.That(afterOverride.HasActiveExpression, Is.False);

            var provenance = AvaloniaInternals.GetPropertyValueProvenance(border, Border.BackgroundProperty);
            Assert.That(provenance.PrecedenceStack.Count(l => l.IsWinning), Is.EqualTo(1));
            var winning = provenance.PrecedenceStack.Single(l => l.IsWinning);
            Assert.That(winning.Priority, Is.EqualTo(BindingPriority.LocalValue));
            Assert.That(winning.ExpressionKind, Is.EqualTo(PropertyExpressionKind.None));

            var shadowedStyle = provenance.PrecedenceStack.FirstOrDefault(l => l.Priority == BindingPriority.Style);
            Assert.That(shadowedStyle, Is.Not.Null);
            Assert.That(shadowedStyle?.IsWinning, Is.False);
            Assert.That(shadowedStyle?.ExpressionKind, Is.EqualTo(PropertyExpressionKind.DynamicResource));
        });
    }

    [Test]
    public void OneWayLocalBinding_SetValueMarksTemporaryOverride_DetachAndClearActuallyDisposeBinding()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "Bound" };
            var tb = new TextBlock { DataContext = vm };
            tb.Bind(TextBlock.TextProperty, new ReflectionBinding("Title"));

            tb.SetCurrentValue(TextBlock.TextProperty, "TempCurrent");
            var curSummary = AvaloniaInternals.GetPropertyValueSourceSummary(tb, TextBlock.TextProperty);
            Assert.That(curSummary.IsOverriddenCurrentValue, Is.True);
            Assert.That(curSummary.IsTemporarilyOverriddenByLocal, Is.True);

            tb.SetValue(TextBlock.TextProperty, "TempLocal");
            var localSummary = AvaloniaInternals.GetPropertyValueSourceSummary(tb, TextBlock.TextProperty);
            Assert.That(localSummary.HasActiveExpression, Is.True);
            Assert.That(localSummary.IsTemporarilyOverriddenByLocal, Is.True);

            AvaloniaInternals.DetachLocalExpression(tb, TextBlock.TextProperty, keepCurrentValue: true);
            Assert.That(tb.Text, Is.EqualTo("TempLocal"));
            var detachedSummary = AvaloniaInternals.GetPropertyValueSourceSummary(tb, TextBlock.TextProperty);
            Assert.That(detachedSummary.HasActiveExpression, Is.False);
            vm.Title = "AfterDetach";
            Assert.That(tb.Text, Is.EqualTo("TempLocal"));

            tb.Bind(TextBlock.TextProperty, new ReflectionBinding("Title"));
            var recorder = new InMemoryPropertyMutationRecorder();
            var entry = new PropertyEntry(
                tb,
                new PropertyEntryDescriptor(
                    new PropertyEntryKey(PropertyEntryKind.Avalonia, "TextBlock.Text"),
                    PropertyEntryKind.Avalonia,
                    nameof(TextBlock.Text),
                    "Avalonia Properties",
                    typeof(string),
                    IsReadOnly: false,
                    IsNonPublic: false,
                    IsAttached: false,
                    AvaloniaProperty: TextBlock.TextProperty),
                new PropertyEntryCallbacks(
                    static e => e.Name,
                    recorder,
                    static _ => { },
                    static _ => { }));

            entry.ClearValue();
            Assert.That(tb.Text, Is.Null);
            Assert.That(recorder.Records, Has.Count.EqualTo(1));
            vm.Title = "AfterClear";
            Assert.That(tb.Text, Is.Null);
            Assert.That(AvaloniaInternals.GetPropertyValueSourceSummary(tb, TextBlock.TextProperty).HasActiveExpression, Is.False);
        });
    }

    [Test]
    public void DynamicResource_LocalAndStyle_ResolvesOwningDictionaryThemeVariantAndScopedAutocomplete()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var earlierMerged = new ResourceDictionary { ["SharedBrush"] = Brushes.Gray, ["ColorToken"] = Colors.Orange };
            var laterMerged = new ResourceDictionary { ["SharedBrush"] = Brushes.Cyan };
            var darkTheme = new ResourceDictionary { ["ThemedBrush"] = Brushes.Navy };
            var defaultTheme = new ResourceDictionary { ["ThemedBrush"] = Brushes.WhiteSmoke };

            var root = new ThemeVariantScope { RequestedThemeVariant = ThemeVariant.Dark };
            root.Resources.MergedDictionaries.Add(earlierMerged);
            root.Resources.MergedDictionaries.Add(laterMerged);
            root.Resources.ThemeDictionaries[ThemeVariant.Dark] = darkTheme;
            root.Resources.ThemeDictionaries[ThemeVariant.Default] = defaultTheme;
            root.Resources["StringToken"] = "NotABrush";

            var child = new Border();
            root.Child = child;

            Assert.That(
                AvaloniaInternals.TryApplyExpression(child, Border.BackgroundProperty, new DynamicResourceRecipe("SharedBrush"), out var applyError),
                Is.True,
                applyError);
            Assert.That(child.Background, Is.SameAs(Brushes.Cyan));

            var sharedMatch = ResourceScopeResolver.FindResourceProvider(child, "SharedBrush", ThemeVariant.Dark);
            Assert.That(sharedMatch, Is.Not.Null);
            Assert.That(sharedMatch?.Dictionary, Is.SameAs(laterMerged));

            laterMerged["SharedBrush"] = Brushes.Lime;
            Assert.That(child.Background, Is.SameAs(Brushes.Lime));

            Assert.That(
                AvaloniaInternals.TryApplyExpression(child, Border.BackgroundProperty, new DynamicResourceRecipe("ThemedBrush"), out var themeError),
                Is.True,
                themeError);
            var themedProvenance = AvaloniaInternals.GetPropertyValueProvenance(child, Border.BackgroundProperty);
            Assert.That(themedProvenance.DynamicResource, Is.Not.Null);
            Assert.That(themedProvenance.DynamicResource?.ProviderMatch?.Dictionary, Is.SameAs(darkTheme));
            Assert.That(themedProvenance.DynamicResource?.ProviderMatch?.MatchedThemeVariant, Is.EqualTo(ThemeVariant.Dark));

            var scoped = ResourceScopeResolver.EnumerateScopedResources(child, typeof(IBrush), ThemeVariant.Dark);
            var colorEntry = scoped.FirstOrDefault(e => e.KeyText == "ColorToken");
            var stringEntry = scoped.FirstOrDefault(e => e.KeyText == "StringToken");
            Assert.That(colorEntry, Is.Not.Null);
            Assert.That(colorEntry?.IsTypeCompatible, Is.True);
            Assert.That(stringEntry, Is.Not.Null);
            Assert.That(stringEntry?.IsTypeCompatible, Is.False);
        });
    }

    [Test]
    public void TemplateBinding_SummaryProvenanceAndRecipeApply_WorkCorrectly()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var tb = new TextBlock();
            var applied = AvaloniaInternals.TryApplyExpression(
                tb,
                TextBlock.TextProperty,
                new TemplateBindingRecipe(ContentControl.ContentProperty, BindingMode.TwoWay),
                out var error);
            Assert.That(applied, Is.True, error);

            var summary = AvaloniaInternals.GetPropertyValueSourceSummary(tb, TextBlock.TextProperty);
            Assert.That(summary.ExpressionKind, Is.EqualTo(PropertyExpressionKind.TemplateBinding));
            Assert.That(summary.HasActiveExpression, Is.True);
            Assert.That(summary.BindingMode, Is.EqualTo(BindingMode.TwoWay));

            var provenance = AvaloniaInternals.GetPropertyValueProvenance(tb, TextBlock.TextProperty);
            Assert.That(provenance.TemplateBinding, Is.Not.Null);
            Assert.That(provenance.TemplateBinding?.SourceProperty, Is.EqualTo(ContentControl.ContentProperty));
            Assert.That(provenance.TemplateBinding?.Mode, Is.EqualTo(BindingMode.TwoWay));

            var recipe = AvaloniaInternals.CaptureLocalExpressionRecipe(tb, TextBlock.TextProperty) as TemplateBindingRecipe;
            Assert.That(recipe, Is.Not.Null);
            Assert.That(recipe?.Property, Is.EqualTo(ContentControl.ContentProperty));
            Assert.That(recipe?.Mode, Is.EqualTo(BindingMode.TwoWay));

            var replaced = AvaloniaInternals.TryApplyExpression(
                tb,
                TextBlock.TextProperty,
                new TemplateBindingRecipe(Control.TagProperty),
                out var replaceError);
            Assert.That(replaced, Is.True, replaceError);
            var replacedProvenance = AvaloniaInternals.GetPropertyValueProvenance(tb, TextBlock.TextProperty);
            Assert.That(replacedProvenance.TemplateBinding?.SourceProperty, Is.EqualTo(Control.TagProperty));
        });
    }

    [Test]
    public void MultiBinding_ExtractsStringFormatAndChildren_RecipePreservesUntouchedCompiledChild()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "Hello", Count = 9 };
            var tb = new TextBlock { DataContext = vm };

            var compiledChild = CompiledBinding.Create<SampleVm, string>(static x => x.Title);
            var reflectionChild = new ReflectionBinding("Count");
            var multi = new MultiBinding { StringFormat = "{0} ({1})" };
            multi.Bindings.Add(compiledChild);
            multi.Bindings.Add(reflectionChild);
            tb.Bind(TextBlock.TextProperty, multi);

            Assert.That(tb.Text, Is.EqualTo("Hello (9)"));

            var provenance = AvaloniaInternals.GetPropertyValueProvenance(tb, TextBlock.TextProperty);
            Assert.That(provenance.MultiBinding, Is.Not.Null);
            Assert.That(provenance.MultiBinding?.StringFormat, Is.EqualTo("{0} ({1})"));
            Assert.That(provenance.MultiBinding?.Children, Has.Count.EqualTo(2));
            Assert.That(provenance.MultiBinding?.Children[0].Kind, Is.EqualTo(PropertyExpressionKind.CompiledBinding));
            Assert.That(provenance.MultiBinding?.Children[1].Kind, Is.EqualTo(PropertyExpressionKind.ReflectionBinding));

            var captured = AvaloniaInternals.CaptureLocalExpressionRecipe(tb, TextBlock.TextProperty) as MultiBindingRecipe;
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured?.Bindings[0], Is.SameAs(compiledChild));
            Assert.That(captured?.StringFormat, Is.EqualTo("{0} ({1})"));

            var updated = captured with { StringFormat = "{0} => {1}" };
            Assert.That(
                AvaloniaInternals.TryApplyExpression(tb, TextBlock.TextProperty, updated, out var error),
                Is.True,
                error);
            Assert.That(tb.Text, Is.EqualTo("Hello => 9"));

            var afterProvenance = AvaloniaInternals.GetPropertyValueProvenance(tb, TextBlock.TextProperty);
            Assert.That(afterProvenance.MultiBinding?.Children[0].Kind, Is.EqualTo(PropertyExpressionKind.CompiledBinding));
        });
    }

    [Test]
    public void ObservableBinding_LocalAndStyle_DetectedAndDetachedCleanly()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var localObs = new PushObservable<string>();
            var localTb = new TextBlock();
            localTb.Bind(TextBlock.TextProperty, localObs);
            localObs.Push("FromLocalObs");

            var localSummary = AvaloniaInternals.GetPropertyValueSourceSummary(localTb, TextBlock.TextProperty);
            Assert.That(localSummary.ExpressionKind, Is.EqualTo(PropertyExpressionKind.Observable));
            Assert.That(localSummary.HasActiveExpression, Is.True);
            Assert.That(localSummary.IsLocalBinding, Is.True);

            AvaloniaInternals.DetachLocalExpression(localTb, TextBlock.TextProperty, keepCurrentValue: true);
            localObs.Push("IgnoredAfterDetach");
            Assert.That(localTb.Text, Is.EqualTo("FromLocalObs"));
            Assert.That(AvaloniaInternals.GetPropertyValueSourceSummary(localTb, TextBlock.TextProperty).HasActiveExpression, Is.False);

            var styleObs = new PushObservable<string>();
            var styleTb = new TextBlock();
            styleTb.Bind(TextBlock.TextProperty, styleObs, BindingPriority.Style);
            styleObs.Push("FromStyleObs");

            var styleSummary = AvaloniaInternals.GetPropertyValueSourceSummary(styleTb, TextBlock.TextProperty);
            Assert.That(styleSummary.Priority, Is.EqualTo(BindingPriority.Style));
            Assert.That(styleSummary.ExpressionKind, Is.EqualTo(PropertyExpressionKind.Observable));
            Assert.That(styleSummary.IsLocalBinding, Is.False);
        });
    }

    [Test]
    public void DirectPropertyBinding_DetectedCleanly()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "ItemsSourceValue" };
            var itemsControl = new ItemsControl { DataContext = vm };
            itemsControl.Bind(ItemsControl.ItemsSourceProperty, new ReflectionBinding("Title"));

            var summary = AvaloniaInternals.GetPropertyValueSourceSummary(itemsControl, ItemsControl.ItemsSourceProperty);
            Assert.That(summary.ExpressionKind, Is.EqualTo(PropertyExpressionKind.ReflectionBinding));
            Assert.That(summary.HasActiveExpression, Is.True);
            Assert.That(summary.IsLocalBinding, Is.True);
            Assert.That(summary.ExpressionSummary, Is.EqualTo("Title"));
        });
    }

    [Test]
    public void InheritedProperty_TracesInheritanceParentChainToOriginAncestorAndItsExpression()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var root = new Border { Name = "ThemeRoot" };
            root.Resources["AccentFg"] = Brushes.Orange;
            root.Bind(TextElement.ForegroundProperty, new DynamicResourceExtension("AccentFg"));

            var middle = new Panel { Name = "Middle" };
            var leaf = new TextBlock { Name = "Leaf" };
            middle.Children.Add(leaf);
            root.Child = middle;

            var summary = AvaloniaInternals.GetPropertyValueSourceSummary(leaf, TextElement.ForegroundProperty);
            Assert.That(summary.Priority, Is.EqualTo(BindingPriority.Inherited));
            Assert.That(summary.ExpressionKind, Is.EqualTo(PropertyExpressionKind.None));

            var provenance = AvaloniaInternals.GetPropertyValueProvenance(leaf, TextElement.ForegroundProperty);
            Assert.That(provenance.InheritanceChain, Has.Count.EqualTo(2));
            Assert.That(provenance.InheritanceChain[0].Element, Is.SameAs(middle));
            Assert.That(provenance.InheritanceChain[0].IsOrigin, Is.False);
            Assert.That(provenance.InheritanceChain[1].Element, Is.SameAs(root));
            Assert.That(provenance.InheritanceChain[1].ElementLabel, Is.EqualTo("Border#ThemeRoot"));
            Assert.That(provenance.InheritanceChain[1].IsOrigin, Is.True);
            Assert.That(provenance.InheritanceChain[1].ExpressionKind, Is.EqualTo(PropertyExpressionKind.DynamicResource));
            Assert.That(provenance.InheritanceChain[1].ExpressionSummary, Is.EqualTo("AccentFg"));
        });
    }

    [Test]
    public void ExpressionRecipes_SerializeExpectedXamlSyntax()
    {
        var dyn = new DynamicResourceRecipe("DevAccentBrush");
        Assert.That(
            dyn.SerializeProperty("Border", "Background", isAttached: false, attachedOwnerType: null).Text,
            Is.EqualTo("Background=\"{DynamicResource DevAccentBrush}\""));

        var tpl = new TemplateBindingRecipe(Decorator.PaddingProperty, BindingMode.TwoWay);
        Assert.That(
            tpl.SerializeProperty("ContentPresenter", "Padding", isAttached: false, attachedOwnerType: null).Text,
            Is.EqualTo("Padding=\"{TemplateBinding Padding, Mode=TwoWay}\""));

        var binding = new ReflectionBindingRecipe("Title", BindingMode.TwoWay, StringFormat: "Hi {0}");
        Assert.That(
            binding.SerializeProperty("TextBlock", "Text", isAttached: false, attachedOwnerType: null).Text,
            Is.EqualTo("Text=\"{Binding Title, Mode=TwoWay, StringFormat='Hi {0}'}\""));

        var multi = new MultiBindingRecipe(
            [new ReflectionBinding("First"), new ReflectionBinding("Last")],
            StringFormat: "{0} {1}");
        var multiSerialized = multi.SerializeProperty("TextBlock", "Text", isAttached: false, attachedOwnerType: null);
        Assert.That(multiSerialized.Kind, Is.EqualTo(XamlSerializedKind.PropertyElement));
        Assert.That(multiSerialized.Text, Does.Contain("<TextBlock.Text>"));
        Assert.That(multiSerialized.Text, Does.Contain("<MultiBinding StringFormat=\"{0} {1}\">"));
        Assert.That(multiSerialized.Text, Does.Contain("<Binding Path=\"First\"/>"));
        Assert.That(multiSerialized.Text, Does.Contain("<Binding Path=\"Last\"/>"));
    }

    [Test]
    public void DynamicResource_FromStyleOnDetachedControl_DoesNotThrowWhenExpressionIsUnstarted()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var border = new Border();
            border.Resources["UnstartedBrush"] = Brushes.SteelBlue;

            var style = new Style(x => x.OfType<Border>());
            style.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("UnstartedBrush")));
            border.Styles.Add(style);
            border.ApplyStyling();

            var summary = AvaloniaInternals.GetPropertyValueSourceSummary(border, Border.BackgroundProperty);
            Assert.That(summary.ExpressionKind, Is.EqualTo(PropertyExpressionKind.DynamicResource));

            Assert.DoesNotThrow(() =>
            {
                var provenance = AvaloniaInternals.GetPropertyValueProvenance(border, Border.BackgroundProperty);
                Assert.That(provenance.DynamicResource, Is.Not.Null);
                Assert.That(provenance.DynamicResource?.ResourceKeyText, Is.EqualTo("UnstartedBrush"));
                Assert.That(provenance.DynamicResource?.IsResolved, Is.True);
                Assert.That(provenance.DynamicResource?.ResolvedValue, Is.SameAs(Brushes.SteelBlue));
                Assert.That(provenance.DynamicResource?.ProviderMatch?.Dictionary, Is.SameAs(border.Resources));
            });

            // Also verify with a detached StyleSetter-created DynamicResourceExpression that has not started yet.
            var unstarted = new Border();
            unstarted.Resources["LazyBrush"] = Brushes.Coral;
            var theme = new ControlTheme(typeof(Border));
            theme.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("LazyBrush")));
            unstarted.Theme = theme;
            unstarted.ApplyStyling();

            Assert.DoesNotThrow(() =>
            {
                var provenance = AvaloniaInternals.GetPropertyValueProvenance(unstarted, Border.BackgroundProperty);
                Assert.That(provenance.PrecedenceStack, Is.Not.Empty);
                if (provenance.DynamicResource is { } dyn)
                {
                    Assert.That(dyn.ResourceKeyText, Is.EqualTo("LazyBrush"));
                    Assert.That(dyn.IsResolved, Is.True);
                    Assert.That(dyn.ResolvedValue, Is.SameAs(Brushes.Coral));
                }
            });

            var updateTargetResult = AvaloniaInternals.TryUpdateBindingTarget(border, Border.BackgroundProperty);
            Assert.That(updateTargetResult, Is.AnyOf(true, false));
        });
    }

    [Test]
    public void NonLocalBinding_OverriddenBySetCurrentValue_RestoresWithoutArgumentException()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "FromStyleBinding" };
            var tb = new TextBlock { DataContext = vm };
            var style = new Style(x => x.OfType<TextBlock>());
            style.Setters.Add(new Setter(TextBlock.TextProperty, new ReflectionBinding("Title")));
            tb.Styles.Add(style);
            tb.ApplyStyling();

            Assert.That(tb.Text, Is.EqualTo("FromStyleBinding"));
            tb.SetCurrentValue(TextBlock.TextProperty, "TempCurrent");
            Assert.That(tb.Text, Is.EqualTo("TempCurrent"));

            var summary = AvaloniaInternals.GetPropertyValueSourceSummary(tb, TextBlock.TextProperty);
            Assert.That(summary.IsOverriddenCurrentValue, Is.True);

            var restored = AvaloniaInternals.TryUpdateBindingTarget(tb, TextBlock.TextProperty);
            Assert.That(restored, Is.True);
            Assert.That(tb.Text, Is.EqualTo("FromStyleBinding"));
        });
    }

    [Test]
    public void ValueStoreFrames_ReverseOrder_WinningStyleBeatsControlThemeAndEarlierStyle()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var theme = new ControlTheme(typeof(Border));
            theme.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.Gray));

            var earlierStyle = new Style(x => x.OfType<Border>());
            earlierStyle.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.Orange));

            var laterStyle = new Style(x => x.OfType<Border>());
            laterStyle.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.Teal));

            var border = new Border { Theme = theme };
            border.Styles.Add(earlierStyle);
            border.Styles.Add(laterStyle);
            border.ApplyStyling();

            Assert.That(border.Background, Is.SameAs(Brushes.Teal));

            var provenance = AvaloniaInternals.GetPropertyValueProvenance(border, Border.BackgroundProperty);
            var winningLayers = provenance.PrecedenceStack.Where(l => l.IsWinning).ToList();
            Assert.That(winningLayers, Has.Count.EqualTo(1));
            Assert.That(winningLayers[0].Value, Is.SameAs(Brushes.Teal));
            Assert.That(winningLayers[0].SourceLabel, Is.EqualTo("Style"));
        });
    }

    [Test]
    public void TryApplyExpression_InvalidBindingSyntax_ReturnsFalseAndPreservesExistingBinding()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "KeepMeAlive" };
            var tb = new TextBlock { DataContext = vm };
            tb.Bind(TextBlock.TextProperty, new ReflectionBinding("Title"));
            Assert.That(tb.Text, Is.EqualTo("KeepMeAlive"));

            var ok = AvaloniaInternals.TryApplyExpression(
                tb,
                TextBlock.TextProperty,
                new ReflectionBindingRecipe("$$$bad["),
                out var error);

            Assert.That(ok, Is.False);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
            Assert.That(tb.Text, Is.EqualTo("KeepMeAlive"));
            vm.Title = "StillLive";
            Assert.That(tb.Text, Is.EqualTo("StillLive"));
        });
    }

    [Test]
    public void CaptureLocalExpressionRecipe_RoundTripsRelativeSourcesElementNameAndNullFallback()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var outer = new Border { Name = "Outer", Tag = "OuterTag" };
            var inner = new Border { Name = "Inner", Tag = "InnerTag" };
            var named = new TextBox { Name = "NamedBox", Text = "NamedText" };
            var target = new TextBlock();
            var stack = new StackPanel();
            stack.Children.Add(named);
            stack.Children.Add(target);
            inner.Child = stack;
            outer.Child = inner;

            var nameScope = new NameScope();
            NameScope.SetNameScope(outer, nameScope);
            nameScope.Register("NamedBox", named);

            var window = new Window { Content = outer };
            window.Show();
            try
            {
                // Visual FindAncestor with level 2
                var visualRecipe = new ReflectionBindingRecipe(
                    "Tag",
                    RelativeSource: new RelativeSource(RelativeSourceMode.FindAncestor)
                    {
                        AncestorType = typeof(Border),
                        AncestorLevel = 2,
                        Tree = TreeType.Visual,
                    });
                Assert.That(AvaloniaInternals.TryApplyExpression(target, TextBlock.TextProperty, visualRecipe, out var visErr), Is.True, visErr);
                Assert.That(target.Text, Is.EqualTo("OuterTag"));

                var capturedVisual = AvaloniaInternals.CaptureLocalExpressionRecipe(target, TextBlock.TextProperty) as ReflectionBindingRecipe;
                Assert.That(capturedVisual, Is.Not.Null);
                Assert.That(capturedVisual?.Path, Is.EqualTo("Tag"));
                Assert.That(capturedVisual?.RelativeSource?.Mode, Is.EqualTo(RelativeSourceMode.FindAncestor));
                Assert.That(capturedVisual?.RelativeSource?.AncestorType, Is.EqualTo(typeof(Border)));
                Assert.That(capturedVisual?.RelativeSource?.AncestorLevel, Is.EqualTo(2));
                Assert.That(capturedVisual?.RelativeSource?.Tree, Is.EqualTo(TreeType.Visual));

                // Logical FindAncestor with level 2
                var logicalRecipe = new ReflectionBindingRecipe(
                    "Tag",
                    RelativeSource: new RelativeSource(RelativeSourceMode.FindAncestor)
                    {
                        AncestorType = typeof(Border),
                        AncestorLevel = 2,
                        Tree = TreeType.Logical,
                    });
                Assert.That(AvaloniaInternals.TryApplyExpression(target, TextBlock.TextProperty, logicalRecipe, out var logErr), Is.True, logErr);
                Assert.That(target.Text, Is.EqualTo("OuterTag"));

                var capturedLogical = AvaloniaInternals.CaptureLocalExpressionRecipe(target, TextBlock.TextProperty) as ReflectionBindingRecipe;
                Assert.That(capturedLogical?.Path, Is.EqualTo("Tag"));
                Assert.That(capturedLogical?.RelativeSource?.Tree, Is.EqualTo(TreeType.Logical));
                Assert.That(capturedLogical?.RelativeSource?.AncestorLevel, Is.EqualTo(2));

                // ElementName
                var elementNameRecipe = new ReflectionBindingRecipe("Text", ElementName: "NamedBox");
                Assert.That(AvaloniaInternals.TryApplyExpression(target, TextBlock.TextProperty, elementNameRecipe, out var nameErr), Is.True, nameErr);
                Assert.That(target.Text, Is.EqualTo("NamedText"));

                var capturedName = AvaloniaInternals.CaptureLocalExpressionRecipe(target, TextBlock.TextProperty) as ReflectionBindingRecipe;
                Assert.That(capturedName?.Path, Is.EqualTo("Text"));
                Assert.That(capturedName?.ElementName, Is.EqualTo("NamedBox"));

                // Explicit {x:Null} FallbackValue & TargetNullValue formatting;
                // Avalonia 12 preserves FallbackValue = null on BindingExpression while normalizing TargetNullValue = null to UnsetValue.
                var nullFormatRecipe = new ReflectionBindingRecipe(
                    "Title",
                    FallbackValue: new Optional<object?>(null),
                    TargetNullValue: new Optional<object?>(null));
                Assert.That(nullFormatRecipe.FormatMarkupExtension(), Does.Contain("FallbackValue={x:Null}"));
                Assert.That(nullFormatRecipe.FormatMarkupExtension(), Does.Contain("TargetNullValue={x:Null}"));

                var nullRecipe = new ReflectionBindingRecipe(
                    "Title",
                    FallbackValue: new Optional<object?>(null),
                    TargetNullValue: new Optional<object?>("NullText"));
                target.DataContext = new SampleVm { Title = "Present" };
                Assert.That(AvaloniaInternals.TryApplyExpression(target, TextBlock.TextProperty, nullRecipe, out var nullErr), Is.True, nullErr);
                var capturedNull = AvaloniaInternals.CaptureLocalExpressionRecipe(target, TextBlock.TextProperty) as ReflectionBindingRecipe;
                Assert.That(capturedNull?.FallbackValue.HasValue, Is.True);
                Assert.That(capturedNull?.FallbackValue.Value, Is.Null);
                Assert.That(capturedNull?.TargetNullValue.HasValue, Is.True);
                Assert.That(capturedNull?.TargetNullValue.Value, Is.EqualTo("NullText"));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void ResourceScopeResolver_HandlesNullIncludeCustomProviderInheritVariantAndIsNonMutating()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var highContrastDark = new ThemeVariant("HighContrastDark", ThemeVariant.Dark);
            // Null-Source ResourceInclude on a detached ResourceDictionary must not throw during inspection.
            var detachedDict = new ResourceDictionary();
            detachedDict.MergedDictionaries.Add(new ResourceInclude((Uri?)null));
            Assert.That(ResourceScopeResolver.FindResourceProvider(detachedDict, "AnyKey", highContrastDark), Is.Null);
            Assert.DoesNotThrow(() => ResourceScopeResolver.InspectScopedResources(detachedDict, highContrastDark));

            var root = new Border();
            root.Resources.MergedDictionaries.Add(new CustomResourceProvider("CustomKey", Brushes.Magenta));

            var darkThemeDict = new ResourceDictionary { ["InheritedVariantBrush"] = Brushes.Indigo };
            root.Resources.ThemeDictionaries[ThemeVariant.Dark] = darkThemeDict;

            var child = new Border();
            root.Child = child;

            var customMatch = ResourceScopeResolver.FindResourceProvider(child, "CustomKey", highContrastDark);
            Assert.That(customMatch, Is.Not.Null);
            Assert.That(customMatch?.Value, Is.SameAs(Brushes.Magenta));

            var inheritedMatch = ResourceScopeResolver.FindResourceProvider(child, "InheritedVariantBrush", highContrastDark);
            Assert.That(inheritedMatch, Is.Not.Null);
            Assert.That(inheritedMatch?.Value, Is.SameAs(Brushes.Indigo));
            Assert.That(inheritedMatch?.MatchedThemeVariant, Is.EqualTo(ThemeVariant.Dark));

            // Non-mutating check: uninitialized StyledElement stays uninitialized after inspection.
            var untouchedParent = new Border();
            var untouchedChild = new Border();
            untouchedParent.Child = untouchedChild;
            _ = ResourceScopeResolver.InspectScopedResources(untouchedChild, ThemeVariant.Dark);

            Assert.That(((IResourceNode)untouchedParent).HasResources, Is.False);
            Assert.That(((IStyleHost)untouchedParent).IsStylesInitialized, Is.False);
            Assert.That(((IResourceNode)untouchedChild).HasResources, Is.False);
            Assert.That(((IStyleHost)untouchedChild).IsStylesInitialized, Is.False);
        });
    }

    [Test]
    public void PropertyEntry_CanClearValue_IsFalseForStyleAndInheritedValues()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var root = new Border();
            root.SetValue(TextElement.ForegroundProperty, Brushes.CornflowerBlue);
            var child = new TextBlock();
            root.Child = child;

            var style = new Style(x => x.OfType<TextBlock>());
            style.Setters.Add(new Setter(Layoutable.MarginProperty, new Thickness(4)));
            child.Styles.Add(style);
            child.ApplyStyling();

            var recorder = new InMemoryPropertyMutationRecorder();
            var sharedCallbacks = new PropertyEntryCallbacks(
                static e => e.Name,
                recorder,
                static _ => { },
                static _ => { });
            var styledEntry = new PropertyEntry(
                child,
                new PropertyEntryDescriptor(
                    new PropertyEntryKey(PropertyEntryKind.Avalonia, "Layoutable.Margin"),
                    PropertyEntryKind.Avalonia,
                    nameof(Layoutable.Margin),
                    "Avalonia Properties",
                    typeof(Thickness),
                    IsReadOnly: false,
                    IsNonPublic: false,
                    IsAttached: false,
                    AvaloniaProperty: Layoutable.MarginProperty),
                sharedCallbacks);

            var inheritedEntry = new PropertyEntry(
                child,
                new PropertyEntryDescriptor(
                    new PropertyEntryKey(PropertyEntryKind.Avalonia, "TextElement.Foreground"),
                    PropertyEntryKind.Avalonia,
                    "Foreground",
                    "Avalonia Properties",
                    typeof(IBrush),
                    IsReadOnly: false,
                    IsNonPublic: false,
                    IsAttached: false,
                    AvaloniaProperty: TextElement.ForegroundProperty),
                sharedCallbacks);

            Assert.That(styledEntry.Priority, Is.EqualTo(BindingPriority.Style));
            Assert.That(styledEntry.CanClearValue, Is.False);
            Assert.That(inheritedEntry.Priority, Is.EqualTo(BindingPriority.Inherited));
            Assert.That(inheritedEntry.CanClearValue, Is.False);

            styledEntry.ClearValue();
            inheritedEntry.ClearValue();
            Assert.That(recorder.Records, Is.Empty);
        });
    }

    [Test]
    public void PropertyEntry_LazilyAllocatesCommands_AndRaisesCanExecuteChanged()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var border = new Border { Background = Brushes.SlateBlue };
            var recorder = new InMemoryPropertyMutationRecorder();
            var entry = new PropertyEntry(
                border,
                new PropertyEntryDescriptor(
                    new PropertyEntryKey(PropertyEntryKind.Avalonia, "Border.Background"),
                    PropertyEntryKind.Avalonia,
                    nameof(Border.Background),
                    "Avalonia Properties",
                    typeof(IBrush),
                    IsReadOnly: false,
                    IsNonPublic: false,
                    IsAttached: false,
                    AvaloniaProperty: Border.BackgroundProperty),
                new PropertyEntryCallbacks(
                    static e => e.Name,
                    recorder,
                    static _ => { },
                    static _ => { }));

            Assert.That(entry.AllocatedCommandCount, Is.Zero);

            var clearCmd = entry.ClearValueCommand;
            var canExecuteRaised = 0;
            clearCmd.CanExecuteChanged += (_, _) => canExecuteRaised++;

            Assert.Multiple(() =>
            {
                Assert.That(entry.AllocatedCommandCount, Is.EqualTo(1));
                Assert.That(entry.ClearValueCommand, Is.SameAs(clearCmd));
                Assert.That(clearCmd.CanExecute(null), Is.True);
            });

            clearCmd.Execute(null);
            Assert.Multiple(() =>
            {
                Assert.That(clearCmd.CanExecute(null), Is.False);
                Assert.That(canExecuteRaised, Is.GreaterThanOrEqualTo(1));
            });
        });
    }

    private sealed class CustomResourceProvider(object key, object value) : ResourceProvider
    {
        public override bool HasResources => true;

        public override bool TryGetResource(object resourceKey, ThemeVariant? theme, out object? resourceValue)
        {
            if (Equals(resourceKey, key))
            {
                resourceValue = value;
                return true;
            }

            resourceValue = null;
            return false;
        }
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
