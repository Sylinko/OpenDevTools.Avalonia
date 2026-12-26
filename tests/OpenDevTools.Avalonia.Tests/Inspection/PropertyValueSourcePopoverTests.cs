using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input.Platform;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;
using OpenDevTools.Avalonia.Services.SourceMapping;
using OpenDevTools.Avalonia.Views.Elements.Properties;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

namespace OpenDevTools.Avalonia.Tests.Inspection;

[TestFixture]
public class PropertyValueSourcePopoverTests
{
    private sealed class SampleVm : INotifyPropertyChanged
    {
        private string _title = "Initial";
        private int _count = 3;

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
        public string Label { get; set; } = "DeepValue";
    }

    private sealed class UpperCaseConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
            => value is string s ? s.ToUpperInvariant() : value;

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
            => value;
    }

    private sealed class FakeSourceLocator(SourceLocation? targetLocation, SourceLocation? resourceLocation = null) : ISourceLocator
    {
        public SourceLocation? Locate(object target) => targetLocation;

        public SourceLocation? LocateResource(IResourceDictionary dictionary, object key) => resourceLocation;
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

    private static PropertiesExplorerViewModel CreateExplorer(
        object target,
        IPropertyMutationRecorder? recorder = null,
        ISourceLocator? sourceLocator = null,
        SourceSnippetReader? snippetReader = null,
        Action<object, AvaloniaProperty?>? navigateToElement = null,
        Func<IClipboard?>? clipboardProvider = null,
        Action<object, object>? revealResource = null)
    {
        return new PropertiesExplorerViewModel(
            target,
            target.GetType().Name,
            DefaultPropertyEditorRegistry.Create(),
            recorder ?? new InMemoryPropertyMutationRecorder(),
            [],
            static () => false,
            clipboardProvider: clipboardProvider,
            sourceLocator: sourceLocator,
            snippetReader: snippetReader,
            navigateToElement: navigateToElement,
            revealResource: revealResource);
    }

    private static PropertyEntry FindEntry(PropertyPaneViewModel pane, AvaloniaProperty property)
    {
        var entry = pane.VisibleEntries.FirstOrDefault(e => ReferenceEquals(e.AvaloniaProperty, property));
        Assert.That(entry, Is.Not.Null, $"Expected PropertyEntry for {property.OwnerType.Name}.{property.Name}.");
        return entry ?? throw new InvalidOperationException("Entry missing.");
    }

    [Test]
    public void SourceInspection_CompiledAndBrokenBindings_ExposeNodesActionsAndUpdateTarget()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm();
            var tb = new TextBlock { DataContext = vm };
            tb.Bind(TextBlock.TextProperty, CompiledBinding.Create<SampleVm, string>(static x => x.Nested.Label));
            tb.Bind(Visual.OpacityProperty, new ReflectionBinding("Nested.NoSuchValue"));

            using var explorer = CreateExplorer(tb);
            var pane = explorer.CurrentFrame;
            Assert.That(pane, Is.Not.Null);
            if (pane is null)
            {
                return;
            }

            var textEntry = FindEntry(pane, TextBlock.TextProperty);
            using (var popover = new PropertyValueSourcePopoverViewModel(pane, textEntry))
            {
                Assert.That(popover.HasBindingDetails, Is.True);
                Assert.That(popover.BindingKindLabel, Is.EqualTo("CompiledBinding"));
                Assert.That(popover.CanCopyExpression, Is.True);
                Assert.That(popover.BindingNodes.Count, Is.GreaterThanOrEqualTo(3));

                var nestedNode = popover.BindingNodes.FirstOrDefault(n => n.SegmentText.Contains("Nested", StringComparison.Ordinal));
                Assert.That(nestedNode, Is.Not.Null);
                Assert.That(nestedNode?.CanInspectValue, Is.True);

                var closed = false;
                popover.CloseRequested += (_, _) => closed = true;
                nestedNode?.InspectValueCommand.Execute(null);
                Assert.That(closed, Is.True);
                Assert.That(explorer.CurrentFrame?.Target, Is.SameAs(vm.Nested));

                vm.Nested.Label = "UpdatedDirect";
                popover.UpdateBindingTargetCommand.Execute(null);
                Assert.That(tb.Text, Is.EqualTo("UpdatedDirect"));
            }

            var brokenEntry = FindEntry(pane, Visual.OpacityProperty);
            using (var brokenPopover = new PropertyValueSourcePopoverViewModel(pane, brokenEntry))
            {
                Assert.That(brokenPopover.Entry.HasBindingError, Is.True);
                Assert.That(brokenPopover.BindingErrorMessage, Does.Contain("NoSuchValue"));
                Assert.That(brokenPopover.BindingNodes.Any(n => n.IsFailedNode && n.IsUnsetValue), Is.True);
            }
        });
    }

    [Test]
    public void OneWayTemporaryLocalOverride_ShowsWarningAndClearLocalOverrideRestoresBoundValue()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "LiveFromVm" };
            var tb = new TextBlock { DataContext = vm };
            tb.Bind(TextBlock.TextProperty, new ReflectionBinding("Title"));
            tb.SetValue(TextBlock.TextProperty, "TempLocalValue");

            using var explorer = CreateExplorer(tb);
            var pane = explorer.CurrentFrame;
            Assert.That(pane, Is.Not.Null);
            if (pane is null)
            {
                return;
            }

            var entry = FindEntry(pane, TextBlock.TextProperty);
            using var popover = new PropertyValueSourcePopoverViewModel(pane, entry);
            Assert.That(popover.Entry.IsTemporarilyOverriddenByLocal, Is.True);
            Assert.That(popover.ClearLocalOverrideCommand.CanExecute(null), Is.True);

            popover.ClearLocalOverrideCommand.Execute(null);

            Assert.That(tb.Text, Is.EqualTo("LiveFromVm"));
            Assert.That(popover.Entry.IsTemporarilyOverriddenByLocal, Is.False);
            Assert.That(popover.Entry.SummaryText, Is.EqualTo("LiveFromVm"));
        });
    }

    [Test]
    public void DynamicResource_InspectsProviderAndEditsViaCompatibleScopedResources()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var host = new Border();
            host.Resources["ColorBrushToken"] = Colors.Orange;
            host.Resources["SolidBrushToken"] = Brushes.Teal;
            host.Resources["StringToken"] = "NotABrush";
            host.Bind(Border.BackgroundProperty, new DynamicResourceExtension("SolidBrushToken"));

            object? revealedTarget = null;
            object? revealedKey = null;
            using var explorer = CreateExplorer(host, revealResource: (target, key) =>
            {
                revealedTarget = target;
                revealedKey = key;
            });
            var pane = explorer.CurrentFrame;
            Assert.That(pane, Is.Not.Null);
            if (pane is null)
            {
                return;
            }

            var entry = FindEntry(pane, Border.BackgroundProperty);
            using var popover = new PropertyValueSourcePopoverViewModel(pane, entry);
            Assert.That(popover.HasDynamicResourceDetails, Is.True);
            Assert.That(popover.DynamicResourceIsResolved, Is.True);
            Assert.That(popover.DynamicResourceDetailRows.Any(r => r.Label == "Key" && r.ValueText == "SolidBrushToken"), Is.True);
            Assert.That(popover.CanRevealInResources, Is.True);

            popover.ActiveTab = ValueSourcePopoverTab.Edit;
            Assert.That(popover.ActiveEditor, Is.SameAs(popover.DynamicResourceEditor));
            Assert.That(popover.DynamicResourceEditor.FilteredScopedResources.Any(r => r.KeyText == "ColorBrushToken"), Is.True);
            Assert.That(popover.DynamicResourceEditor.FilteredScopedResources.Any(r => r.KeyText == "StringToken"), Is.False);

            popover.DynamicResourceEditor.ShowOnlyCompatibleResources = false;
            Assert.That(popover.DynamicResourceEditor.FilteredScopedResources.Any(r => r.KeyText == "StringToken"), Is.True);
            popover.DynamicResourceEditor.ShowOnlyCompatibleResources = true;

            var colorOption = popover.DynamicResourceEditor.FilteredScopedResources.First(r => r.KeyText == "ColorBrushToken");
            popover.DynamicResourceEditor.SelectAndApplyCommand.Execute(colorOption);
            Assert.That(host.Background, Is.InstanceOf<ISolidColorBrush>());
            Assert.That(((ISolidColorBrush?)host.Background)?.Color, Is.EqualTo(Colors.Orange));
            Assert.That(popover.DynamicResourceDetailRows.Any(r => r.Label == "Key" && r.ValueText == "ColorBrushToken"), Is.True);

            popover.DynamicResourceEditor.ResourceKeyInput = "   ";
            popover.ApplyExpressionCommand.Execute(null);
            Assert.That(popover.HasEditValidationError, Is.True);

            var closed = false;
            popover.CloseRequested += (_, _) => closed = true;
            popover.RevealInResourcesCommand.Execute(null);
            Assert.That(closed, Is.True);
            Assert.That(revealedTarget, Is.SameAs(host));
            Assert.That(revealedKey, Is.EqualTo("ColorBrushToken"));
            Assert.That(explorer.NavigationFrames, Has.Count.EqualTo(1));
            Assert.That(explorer.CurrentFrame?.Target, Is.SameAs(host));
        });
    }

    [Test]
    public void BindingEditor_ConvertsCompiledPreservingConverter_SupportsFindAncestorElementNameAndValidation()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "hello" };
            var converter = new UpperCaseConverter();
            var outer = new Border { Name = "OuterHost", Tag = "FromAncestor" };
            var named = new TextBox { Name = "NamedSource", Text = "FromElementName" };
            var child = new TextBlock { DataContext = vm };
            var stack = new StackPanel();
            stack.Children.Add(named);
            stack.Children.Add(child);
            outer.Child = stack;
            var nameScope = new NameScope();
            NameScope.SetNameScope(outer, nameScope);
            nameScope.Register("NamedSource", named);

            var window = new Window { Content = outer };
            window.Show();
            try
            {
                child.Bind(
                    TextBlock.TextProperty,
                    CompiledBinding.Create<SampleVm, string>(static x => x.Title, converter: converter));
                Assert.That(child.Text, Is.EqualTo("HELLO"));

                using var explorer = CreateExplorer(child);
                var pane = explorer.CurrentFrame;
                Assert.That(pane, Is.Not.Null);
                if (pane is null)
                {
                    return;
                }

                var entry = FindEntry(pane, TextBlock.TextProperty);
                using var popover = new PropertyValueSourcePopoverViewModel(pane, entry);
                popover.ActiveTab = ValueSourcePopoverTab.Edit;
                Assert.That(popover.ActiveEditor, Is.SameAs(popover.BindingEditor));
                Assert.That(popover.BindingEditor.ShowCompiledConversionNotice, Is.True);
                Assert.That(popover.BindingEditor.PreservedConverter.HasPreserved, Is.True);

                popover.BindingEditor.StringFormatInput = "[{0}]";
                popover.ApplyExpressionCommand.Execute(null);
                Assert.That(popover.HasEditValidationError, Is.False);
                Assert.That(child.Text, Is.EqualTo("[HELLO]"));
                Assert.That(popover.BindingKindLabel, Is.EqualTo("ReflectionBinding"));

                popover.BindingEditor.DelayInput = "-5";
                popover.ApplyExpressionCommand.Execute(null);
                Assert.That(popover.HasEditValidationError, Is.True);

                popover.BindingEditor.DelayInput = "0";
                popover.BindingEditor.SourceMode = BindingSourceEditorMode.FindAncestor;
                popover.BindingEditor.AncestorTypeInput = "DoesNotExistControlType";
                popover.BindingEditor.PathInput = "Tag";
                popover.BindingEditor.StringFormatInput = string.Empty;
                popover.BindingEditor.PreservedConverter.KeepPreserved = false;
                Assert.That(popover.BindingEditor.LivePreviewXaml, Does.Contain("AncestorType=DoesNotExistControlType"));
                popover.ApplyExpressionCommand.Execute(null);
                Assert.That(popover.HasEditValidationError, Is.True);

                popover.BindingEditor.AncestorTypeInput = "Border";
                popover.ApplyExpressionCommand.Execute(null);
                Assert.That(popover.HasEditValidationError, Is.False);
                Assert.That(child.Text, Is.EqualTo("FromAncestor"));

                popover.BindingEditor.SourceMode = BindingSourceEditorMode.ElementName;
                popover.BindingEditor.ElementNameInput = "NamedSource";
                popover.BindingEditor.PathInput = "Text";
                popover.ApplyExpressionCommand.Execute(null);
                Assert.That(popover.HasEditValidationError, Is.False);
                Assert.That(child.Text, Is.EqualTo("FromElementName"));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void TemplateBinding_FiltersPropertiesAppliesAndJumpsToTemplatedParent()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            TextBlock? innerText = null;
            var host = new ContentControl
            {
                Tag = "HostTagValue",
                Content = "HostContentValue",
                Template = new FuncControlTemplate<ContentControl>((_, _) =>
                {
                    innerText = new TextBlock();
                    innerText.Bind(TextBlock.TextProperty, new TemplateBinding(ContentControl.ContentProperty));
                    return innerText;
                }),
            };

            host.ApplyTemplate();
            Assert.That(innerText, Is.Not.Null);
            if (innerText is null)
            {
                return;
            }

            object? navigatedTarget = null;
            AvaloniaProperty? navigatedProperty = null;
            using var explorer = CreateExplorer(
                innerText,
                navigateToElement: (target, prop) =>
                {
                    navigatedTarget = target;
                    navigatedProperty = prop;
                });
            var pane = explorer.CurrentFrame;
            Assert.That(pane, Is.Not.Null);
            if (pane is null)
            {
                return;
            }

            var entry = FindEntry(pane, TextBlock.TextProperty);
            using var popover = new PropertyValueSourcePopoverViewModel(pane, entry);
            Assert.That(popover.HasTemplateBindingDetails, Is.True);
            Assert.That(popover.CanJumpToTemplatedParent, Is.True);
            Assert.That(popover.CanInspectTemplateParentProperty, Is.True);

            popover.ActiveTab = ValueSourcePopoverTab.Edit;
            Assert.That(popover.ActiveEditor, Is.SameAs(popover.TemplateBindingEditor));
            popover.TemplateBindingEditor.FilterText = "Tag";
            var tagOption = popover.TemplateBindingEditor.FilteredTemplateProperties.FirstOrDefault(o => ReferenceEquals(o.Property, Control.TagProperty));
            Assert.That(tagOption, Is.Not.Null);

            popover.TemplateBindingEditor.SelectedTemplateProperty = tagOption;
            popover.ApplyExpressionCommand.Execute(null);
            Assert.That(popover.HasEditValidationError, Is.False);
            Assert.That(popover.TemplateBindingDetailRows.Any(r => r.Label == "Source property" && r.ValueText == "Tag"), Is.True);

            var closed = false;
            popover.CloseRequested += (_, _) => closed = true;
            popover.InspectTemplateParentPropertyCommand.Execute(null);
            Assert.That(closed, Is.True);
            Assert.That(navigatedTarget, Is.SameAs(host));
            Assert.That(navigatedProperty, Is.EqualTo(Control.TagProperty));
        });
    }

    [Test]
    public void MultiBindingEditor_PreservesUntouchedCompiledChildAndSupportsAddRemove()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "Alpha", Count = 42 };
            var tb = new TextBlock { DataContext = vm };
            var compiledChild = CompiledBinding.Create<SampleVm, string>(static x => x.Title);
            var multi = new MultiBinding { StringFormat = "{0}-{1}" };
            multi.Bindings.Add(compiledChild);
            multi.Bindings.Add(new ReflectionBinding("Count"));
            tb.Bind(TextBlock.TextProperty, multi);
            Assert.That(tb.Text, Is.EqualTo("Alpha-42"));

            using var explorer = CreateExplorer(tb);
            var pane = explorer.CurrentFrame;
            Assert.That(pane, Is.Not.Null);
            if (pane is null)
            {
                return;
            }

            var entry = FindEntry(pane, TextBlock.TextProperty);
            using var popover = new PropertyValueSourcePopoverViewModel(pane, entry);
            Assert.That(popover.HasMultiBindingDetails, Is.True);
            Assert.That(popover.MultiBindingChildren, Has.Count.EqualTo(2));

            popover.ActiveTab = ValueSourcePopoverTab.Edit;
            Assert.That(popover.ActiveEditor, Is.SameAs(popover.MultiBindingEditor));
            Assert.That(popover.MultiBindingEditor.Children, Has.Count.EqualTo(2));

            popover.MultiBindingEditor.StringFormatInput = "{0}: {1}";
            popover.MultiBindingEditor.Children[1].Path = "Nested.Label";
            popover.ApplyExpressionCommand.Execute(null);

            Assert.That(popover.HasEditValidationError, Is.False);
            Assert.That(tb.Text, Is.EqualTo("Alpha: DeepValue"));
            Assert.That(popover.MultiBindingChildren[0].KindLabel, Is.EqualTo("Compiled"));
            Assert.That(popover.MultiBindingEditor.Children[1].IsModified, Is.False);

            popover.MultiBindingEditor.AddChildCommand.Execute(null);
            Assert.That(popover.MultiBindingEditor.Children, Has.Count.EqualTo(3));
            popover.MultiBindingEditor.Children[2].RemoveCommand.Execute(null);
            Assert.That(popover.MultiBindingEditor.Children, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public void InheritanceXamlHintPrecedenceAndDetachClear_WorkCorrectly()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var tempAxaml = Path.Combine(Path.GetTempPath(), $"odt_hint_{Guid.NewGuid():N}.axaml");
            File.WriteAllText(tempAxaml, "<TextBlock Background=\"{StaticResource LegacyBrush}\" Text=\"Hi\"/>");
            try
            {
                var root = new Border { Name = "OriginHost" };
                root.SetValue(TextElement.ForegroundProperty, Brushes.Crimson);
                var tb = new TextBlock();
                root.Child = tb;

                var style = new Style(x => x.OfType<TextBlock>());
                style.Setters.Add(new Setter(TextBlock.TextProperty, "FromStyle"));
                tb.Styles.Add(style);
                tb.ApplyStyling();
                tb.SetValue(TextBlock.TextProperty, "LocalText");

                var location = new SourceLocation(tempAxaml, null, LineNumber: 1, LinePosition: 1, SourceOriginKind.Xaml);
                var recorder = new InMemoryPropertyMutationRecorder();
                object? navigatedTarget = null;
                AvaloniaProperty? navigatedProperty = null;
                using var explorer = CreateExplorer(
                    tb,
                    recorder: recorder,
                    sourceLocator: new FakeSourceLocator(location),
                    snippetReader: new SourceSnippetReader(),
                    navigateToElement: (target, prop) =>
                    {
                        navigatedTarget = target;
                        navigatedProperty = prop;
                    });
                var pane = explorer.CurrentFrame;
                Assert.That(pane, Is.Not.Null);
                if (pane is null)
                {
                    return;
                }

                var fgEntry = FindEntry(pane, TextElement.ForegroundProperty);
                using (var fgPopover = new PropertyValueSourcePopoverViewModel(pane, fgEntry))
                {
                    Assert.That(fgPopover.HasInheritanceChain, Is.True);
                    var origin = fgPopover.InheritanceChain.FirstOrDefault(h => h.IsOrigin);
                    Assert.That(origin, Is.Not.Null);
                    Assert.That(origin?.ElementLabel, Is.EqualTo("Border#OriginHost"));
                    origin?.SelectElementCommand.Execute(null);
                    Assert.That(navigatedTarget, Is.SameAs(root));
                    Assert.That(navigatedProperty, Is.EqualTo(TextElement.ForegroundProperty));
                }

                var bgEntry = FindEntry(pane, TextBlock.BackgroundProperty);
                using (var bgPopover = new PropertyValueSourcePopoverViewModel(pane, bgEntry))
                {
                    Assert.That(bgPopover.HasXamlSourceHint, Is.True);
                    Assert.That(bgPopover.IsStaticResourceHint, Is.True);
                }

                var textEntry = FindEntry(pane, TextBlock.TextProperty);
                using (var textPopover = new PropertyValueSourcePopoverViewModel(pane, textEntry))
                {
                    Assert.That(textPopover.PrecedenceStack.Count(l => l.IsWinning), Is.EqualTo(1));
                    Assert.That(textPopover.PrecedenceStack.Any(l => l.IsShadowed && l.SourceLabel == "Style"), Is.True);
                    textPopover.ClearCommand.Execute(null);
                    Assert.That(tb.Text, Is.EqualTo("FromStyle"));
                }

                var vm = new SampleVm { Title = "BoundDetach" };
                tb.DataContext = vm;
                tb.Bind(TextBlock.TextProperty, new ReflectionBinding("Title"));
                textEntry.RefreshValue();
                using (var detachPopover = new PropertyValueSourcePopoverViewModel(pane, textEntry))
                {
                    Assert.That(detachPopover.Entry.CanDetachBinding, Is.True);
                    detachPopover.DetachCommand.Execute(null);
                    vm.Title = "IgnoredAfterDetach";
                    Assert.That(tb.Text, Is.EqualTo("BoundDetach"));
                    Assert.That(detachPopover.Entry.CanDetachBinding, Is.False);
                    Assert.That(recorder.Records, Has.Count.EqualTo(2));
                }
            }
            finally
            {
                if (File.Exists(tempAxaml))
                {
                    File.Delete(tempAxaml);
                }
            }
        });
    }

    [Test]
    public void PropertyPaneView_OpenAndCloseValueSourcePopover_HostsViewAndDisposesCleanly()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "PopupText" };
            var target = new TextBlock { DataContext = vm };
            target.Bind(TextBlock.TextProperty, new ReflectionBinding("Title"));

            using var explorer = CreateExplorer(target);
            var pane = explorer.CurrentFrame;
            Assert.That(pane, Is.Not.Null);
            if (pane is null)
            {
                return;
            }

            var view = new PropertyPaneView { DataContext = pane };
            var window = new Window { Width = 520, Height = 480, Content = view };
            window.Show();
            try
            {
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var entry = FindEntry(pane, TextBlock.TextProperty);
                pane.RequestInspectValueSource(entry);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                Assert.That(view.ActiveValueSourcePopoverViewModel, Is.Not.Null);
                Assert.That(view.ActiveValueSourcePopoverViewModel?.Entry, Is.SameAs(entry));

                view.CloseValueSourcePopover();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                Assert.That(view.ActiveValueSourcePopoverViewModel, Is.Null);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void SubEditors_FilterResetTypedKeyDetachClearAttachedTemplateAndMultiBindingPreservation()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            // 1. DynamicResourceEditor resets filter on selection and preserves Type keys when re-typed.
            var host = new Border();
            host.Resources[typeof(Border)] = Brushes.Purple;
            host.Resources["SiblingBrush"] = Brushes.Teal;
            host.Bind(Border.BackgroundProperty, new DynamicResourceExtension(typeof(Border)));

            using (var explorer = CreateExplorer(host))
            {
                var pane = explorer.CurrentFrame;
                Assert.That(pane, Is.Not.Null);
                if (pane is null)
                {
                    return;
                }

                var bgEntry = FindEntry(pane, Border.BackgroundProperty);
                using var popover = new PropertyValueSourcePopoverViewModel(pane, bgEntry);
                popover.ActiveTab = ValueSourcePopoverTab.Edit;

                popover.DynamicResourceEditor.ResourceKeyInput = "Sibling";
                Assert.That(popover.DynamicResourceEditor.FilteredScopedResources, Has.Count.EqualTo(1));

                popover.DynamicResourceEditor.SelectedScopedResource = popover.DynamicResourceEditor.FilteredScopedResources[0];
                popover.DynamicResourceEditor.ShowOnlyCompatibleResources = false;
                Assert.That(popover.DynamicResourceEditor.FilteredScopedResources.Count, Is.GreaterThan(1));

                var borderTypeKeyText = typeof(Border).ToString();
                popover.DynamicResourceEditor.ResourceKeyInput = borderTypeKeyText;
                var typedRecipe = popover.DynamicResourceEditor.TryBuildRecipe(out var typedErr) as DynamicResourceRecipe;
                Assert.That(typedErr, Is.Null);
                Assert.That(typedRecipe?.ResourceKey, Is.EqualTo(typeof(Border)));
            }

            // 2. Detach clears preserved converter in BindingEditor; Dispose clears references.
            var vm = new SampleVm { Title = "abc" };
            var tb = new TextBlock { DataContext = vm };
            tb.Bind(TextBlock.TextProperty, new ReflectionBinding("Title") { Converter = new UpperCaseConverter() });
            using (var explorer = CreateExplorer(tb))
            {
                var pane = explorer.CurrentFrame;
                Assert.That(pane, Is.Not.Null);
                if (pane is null)
                {
                    return;
                }

                var textEntry = FindEntry(pane, TextBlock.TextProperty);
                var popover = new PropertyValueSourcePopoverViewModel(pane, textEntry);
                popover.ActiveTab = ValueSourcePopoverTab.Edit;
                Assert.That(popover.BindingEditor.PreservedConverter.HasPreserved, Is.True);

                popover.DetachCommand.Execute(null);
                Assert.That(popover.BindingEditor.PreservedConverter.HasPreserved, Is.False);
                Assert.That(popover.BindingEditor.PreservedConverter.Converter, Is.Null);

                popover.Dispose();
                Assert.That(popover.BindingDetailRows, Is.Empty);
                Assert.That(popover.PrecedenceStack, Is.Empty);
                Assert.That(popover.DynamicResourceEditor.FilteredScopedResources, Is.Empty);
                Assert.That(popover.TemplateBindingEditor.FilteredTemplateProperties, Is.Empty);
                Assert.That(popover.MultiBindingEditor.Children, Is.Empty);
            }

            // 3. TemplateBindingEditor includes BindingMode.Default and attached properties.
            var templateTarget = new TextBlock();
            templateTarget.Bind(TextBlock.TextProperty, new TemplateBinding(DockPanel.DockProperty) { Mode = BindingMode.Default });
            using (var explorer = CreateExplorer(templateTarget))
            {
                var pane = explorer.CurrentFrame;
                Assert.That(pane, Is.Not.Null);
                if (pane is null)
                {
                    return;
                }

                var textEntry = FindEntry(pane, TextBlock.TextProperty);
                using var popover = new PropertyValueSourcePopoverViewModel(pane, textEntry);
                popover.ActiveTab = ValueSourcePopoverTab.Edit;
                popover.EditableKind = EditableExpressionKind.TemplateBinding;
                Assert.That(popover.TemplateBindingEditor.Modes, Does.Contain(BindingMode.Default));
                Assert.That(
                    popover.TemplateBindingEditor.FilteredTemplateProperties.Any(p => ReferenceEquals(p.Property, DockPanel.DockProperty)),
                    Is.True);
            }

            // 4. MultiBindingEditor preserves ReflectionBinding child converter & StringFormat when editing Path.
            var multiTarget = new TextBlock { DataContext = vm };
            var multi = new MultiBinding { StringFormat = "{0}!" };
            multi.Bindings.Add(new ReflectionBinding("Title") { Converter = new UpperCaseConverter() });
            multiTarget.Bind(TextBlock.TextProperty, multi);
            using (var explorer = CreateExplorer(multiTarget))
            {
                var pane = explorer.CurrentFrame;
                Assert.That(pane, Is.Not.Null);
                if (pane is null)
                {
                    return;
                }

                var textEntry = FindEntry(pane, TextBlock.TextProperty);
                using var popover = new PropertyValueSourcePopoverViewModel(pane, textEntry);
                popover.ActiveTab = ValueSourcePopoverTab.Edit;
                Assert.That(popover.MultiBindingEditor.Children, Has.Count.EqualTo(1));

                popover.MultiBindingEditor.Children[0].Path = "Nested.Label";
                popover.ApplyExpressionCommand.Execute(null);
                Assert.That(popover.HasEditValidationError, Is.False);
                Assert.That(multiTarget.Text, Is.EqualTo("DEEPVALUE!"));
                Assert.That(popover.MultiBindingEditor.Children[0].IsModified, Is.False);
            }
        });
    }
}
