using System.Collections;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Properties.Collections;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;
using OpenDevTools.Avalonia.Inspection.Resources;
using OpenDevTools.Avalonia.Inspection.Styles;
using OpenDevTools.Avalonia.Inspection.Trees;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.Changes;
using OpenDevTools.Avalonia.Services.SourceMapping;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

namespace OpenDevTools.Avalonia.Tests.Inspection;

[TestFixture]
public class InspectionHardeningTests
{
    private sealed class BrushVm : INotifyPropertyChanged
    {
        private IBrush _fill = Brushes.Red;

        public IBrush Fill
        {
            get => _fill;
            set
            {
                if (ReferenceEquals(_fill, value))
                {
                    return;
                }

                _fill = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Fill)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class OverloadedIndexerTarget
    {
        public string Label { get; set; } = "ok";

        public string this[int index] => $"int:{index}";

        public string this[string key] => $"str:{key}";
    }

    private sealed class ThrowingCollection : ICollection
    {
        public int Count => 1;

        public bool IsSynchronized => false;

        public object SyncRoot => this;

        public void CopyTo(Array array, int index)
        {
        }

        public IEnumerator GetEnumerator() => throw new InvalidOperationException("Boom from GetEnumerator");
    }

    private sealed class ThrowingReadOnlyList : IReadOnlyList<object>
    {
        public int Count => throw new InvalidOperationException("Boom from Count");

        public object this[int index] => throw new InvalidOperationException("Boom from indexer");

        public IEnumerator<object> GetEnumerator() => throw new InvalidOperationException("Boom from GetEnumerator");

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ThrowingDirectPropertyControl : TemplatedControl
    {
        public static readonly DirectProperty<ThrowingDirectPropertyControl, string> BrokenDirectProperty =
            AvaloniaProperty.RegisterDirect<ThrowingDirectPropertyControl, string>(
                nameof(BrokenDirect),
                static _ => throw new InvalidOperationException("Direct getter exploded"));

        public string BrokenDirect => throw new InvalidOperationException("Direct getter exploded");
    }

    private sealed class ReadOnlyResourceDictionary :
        ResourceDictionary,
        ICollection<KeyValuePair<object, object?>>,
        IDictionary<object, object?>
    {
        bool ICollection<KeyValuePair<object, object?>>.IsReadOnly => true;

        object? IDictionary<object, object?>.this[object key]
        {
            get => base[key];
            set => throw new NotSupportedException("Dictionary is read-only.");
        }
    }

    private sealed class ThrowingWriteResourceDictionary :
        ResourceDictionary,
        IDictionary<object, object?>
    {
        object? IDictionary<object, object?>.this[object key]
        {
            get => base[key];
            set => throw new InvalidOperationException("Write rejected by custom dictionary.");
        }
    }

    private sealed class ThrowingResourceProvider : ResourceProvider
    {
        public bool ShouldThrow { get; set; }

        public override bool HasResources => true;

        public override bool TryGetResource(object resourceKey, ThemeVariant? theme, out object? resourceValue)
        {
            if (ShouldThrow)
            {
                throw new InvalidOperationException("Deferred resource factory failed.");
            }

            resourceValue = null;
            return false;
        }
    }

    private sealed class DrillNode(string name)
    {
        public string Name { get; } = name;

        public DrillNode? Next { get; set; }
    }

    private sealed class NullSourceLocator : ISourceLocator
    {
        public SourceLocation? Locate(object target) => null;

        public SourceLocation? LocateResource(IResourceDictionary dictionary, object key) => null;
    }

    private static PropertiesExplorerViewModel CreateExplorer(
        object target,
        IPropertyMutationRecorder? recorder = null)
    {
        return new PropertiesExplorerViewModel(
            target,
            target.GetType().Name,
            DefaultPropertyEditorRegistry.Create(),
            recorder ?? new InMemoryPropertyMutationRecorder(),
            [],
            static () => false);
    }

    [Test]
    public void PropertyEditSession_RevertOverLocalBinding_RestoresBindingWithoutLeavingOverride()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new BrushVm { Fill = Brushes.Red };
            var border = new Border { DataContext = vm };
            border.Bind(Border.BackgroundProperty, new ReflectionBinding(nameof(BrushVm.Fill)));

            var ledger = new DevToolsChangeLedger(new NullSourceLocator());
            using var explorer = CreateExplorer(border, ledger);
            var pane = explorer.NavigationFrames[0];
            var bgEntry = pane.VisibleEntries.First(e => ReferenceEquals(e.AvaloniaProperty, Border.BackgroundProperty));

            Assert.That(bgEntry.IsLocalBinding, Is.True);
            Assert.That(bgEntry.Value, Is.SameAs(Brushes.Red));

            var context = new PropertyEditorContext(
                bgEntry,
                explorer,
                static () => { },
                value => (bgEntry.TrySetValue(value, out var err), err));
            var session = new PropertyEditSession(context);

            var (ok, error) = session.Commit(Brushes.Blue);
            Assert.That(ok, Is.True, error);
            Assert.That(border.Background, Is.SameAs(Brushes.Blue));
            Assert.That(bgEntry.IsTemporarilyOverriddenByLocal, Is.True);

            session.Revert();

            Assert.Multiple(() =>
            {
                Assert.That(session.HasEdited, Is.False);
                Assert.That(border.Background, Is.SameAs(Brushes.Red));
                Assert.That(bgEntry.IsLocalBinding, Is.True);
                Assert.That(bgEntry.IsTemporarilyOverriddenByLocal, Is.False);
                Assert.That(ledger.PendingCount, Is.EqualTo(0));
            });

            // Live binding still updates when the source changes.
            vm.Fill = Brushes.Green;
            Assert.That(border.Background, Is.SameAs(Brushes.Green));
        });
    }

    [Test]
    public void PropertyEditSession_RevertOverTemplateBinding_PreservesTemplateBindingExpression()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var host = new TemplatedControl
            {
                Background = Brushes.Coral,
                Template = new FuncControlTemplate<TemplatedControl>((_, _) => new Border
                {
                    [!Border.BackgroundProperty] = new TemplateBinding(TemplatedControl.BackgroundProperty),
                }),
            };

            var window = new Window { Width = 200, Height = 120, Content = host };
            window.Show();
            try
            {
                host.ApplyTemplate();
                Dispatcher.UIThread.RunJobs();

                var part = host.GetVisualChildren().OfType<Border>().First();
                Assert.That(part.Background, Is.SameAs(Brushes.Coral));

                var ledger = new DevToolsChangeLedger(new NullSourceLocator());
                using var explorer = CreateExplorer(part, ledger);
                var pane = explorer.NavigationFrames[0];
                var bgEntry = pane.VisibleEntries.First(e => ReferenceEquals(e.AvaloniaProperty, Border.BackgroundProperty));

                Assert.That(bgEntry.Priority, Is.EqualTo(BindingPriority.Template));
                Assert.That(bgEntry.ExpressionKind, Is.EqualTo(PropertyExpressionKind.TemplateBinding));

                var context = new PropertyEditorContext(
                    bgEntry,
                    explorer,
                    static () => { },
                    value => (bgEntry.TrySetValue(value, out var err), err));
                var session = new PropertyEditSession(context);

                var (ok, error) = session.Commit(Brushes.Purple);
                Assert.That(ok, Is.True, error);
                Assert.That(part.Background, Is.SameAs(Brushes.Purple));

                session.Revert();

                Assert.Multiple(() =>
                {
                    Assert.That(part.Background, Is.SameAs(Brushes.Coral));
                    Assert.That(bgEntry.Priority, Is.EqualTo(BindingPriority.Template));
                    Assert.That(bgEntry.ExpressionKind, Is.EqualTo(PropertyExpressionKind.TemplateBinding));
                    Assert.That(ledger.PendingCount, Is.EqualTo(0));
                });

                // TemplateBinding stays alive after revert.
                host.Background = Brushes.Teal;
                Assert.That(part.Background, Is.SameAs(Brushes.Teal));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void SortContainerEntries_MixedTypeKeysAndValues_DoesNotThrowAndMaintainsStrictWeakOrder()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            // Previously threw ArgumentException in IntroSort due to 10 > 2 > "15" > 10 cycle.
            var mixedDict = new ResourceDictionary();
            for (var i = 0; i < 20; i++)
            {
                mixedDict[i] = i % 2 == 0 ? (object)(i * 10) : $"val-{i}";
                mixedDict[$"str-{i}"] = i % 3 == 0 ? (object)i : i % 3 == 1 ? $"15-{i}" : Colors.CornflowerBlue;
            }

            mixedDict[2] = 2;
            mixedDict[10] = 10;
            mixedDict["15"] = "15";

            using var explorer = CreateExplorer(mixedDict);
            var pane = explorer.NavigationFrames[0];

            Assert.DoesNotThrow(() =>
            {
                pane.SortByKeyCommand.Execute(null); // Asc
                pane.SortByKeyCommand.Execute(null); // Desc
                pane.SortByKeyCommand.Execute(null); // None
                pane.SortByValueCommand.Execute(null); // Asc
                pane.SortByValueCommand.Execute(null); // Desc
                pane.SortByValueCommand.Execute(null); // None
            });
            Assert.That(pane.VisibleEntries.Count, Is.EqualTo(mixedDict.Count));
        });
    }

    [Test]
    public void ContainerPane_ThrowingDeferredAndEagerCollections_SurfaceErrorWithoutCrashing()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            static IEnumerable<int> ThrowingSequence()
            {
                yield return 1;
                throw new InvalidOperationException("Deferred boom");
            }

            using var deferredExplorer = CreateExplorer(ThrowingSequence());
            var deferredPane = deferredExplorer.NavigationFrames[0];
            Assert.That(deferredPane.ShowDeferredEvaluatePrompt, Is.True);

            Assert.DoesNotThrow(() => deferredPane.EvaluateDeferredCommand.Execute(null));
            Assert.That(deferredPane.HasMutationError, Is.True);
            Assert.That(deferredPane.MutationError, Does.Contain("Deferred boom"));

            Assert.DoesNotThrow(() => deferredPane.ReEvaluateDeferredCommand.Execute(null));
            Assert.That(deferredPane.HasMutationError, Is.True);

            using var eagerExplorer = CreateExplorer(new ThrowingReadOnlyList());
            var eagerPane = eagerExplorer.NavigationFrames[0];
            Assert.That(eagerPane.HasMutationError, Is.True);
            Assert.That(eagerPane.MutationError, Does.Contain("Boom"));
            Assert.That(eagerPane.VisibleEntries, Is.Empty);
        });
    }

    [Test]
    public void ElementResources_EditingImmutableSolidColorBrush_ReusesEditorEntryAcrossSubtypeChange()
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
            var border = new Border();
            border.Resources["AccentBrush"] = new ImmutableSolidColorBrush(Colors.Crimson);

            using var vm = new ElementResourcesViewModel(border, session, static () => null, isInitiallyActive: true);
            vm.FocusResourceKey("AccentBrush");

            var initialEntry = vm.SelectedResourceEditorEntry;
            Assert.That(initialEntry, Is.Not.Null);
            if (initialEntry is null)
            {
                return;
            }

            Assert.That(initialEntry.DeclaredType, Is.EqualTo(typeof(IBrush)));

            var entryChangedCount = 0;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ElementResourcesViewModel.SelectedResourceEditorEntry))
                {
                    entryChangedCount++;
                }
            };

            var editorControl = vm.CreateSelectedResourceEditorControl();
            Assert.That(editorControl, Is.Not.Null);

            // Simulate committing a SolidColorBrush (changing runtime subtype from ImmutableSolidColorBrush).
            Assert.That(initialEntry.TrySetValue(new SolidColorBrush(Colors.DodgerBlue), out var error), Is.True, error);
            vm.RefreshSnapshot();

            Assert.Multiple(() =>
            {
                Assert.That(vm.SelectedResourceEditorEntry, Is.SameAs(initialEntry));
                Assert.That(entryChangedCount, Is.EqualTo(0));
            });

            // Switching to LinearGradientBrush also reuses the same PropertyEntry.
            var gradient = new LinearGradientBrush
            {
                GradientStops = [new GradientStop(Colors.White, 0), new GradientStop(Colors.Black, 1)],
            };
            Assert.That(initialEntry.TrySetValue(gradient, out var gradError), Is.True, gradError);
            vm.RefreshSnapshot();

            Assert.Multiple(() =>
            {
                Assert.That(vm.SelectedResourceEditorEntry, Is.SameAs(initialEntry));
                Assert.That(entryChangedCount, Is.EqualTo(0));
            });
        });
    }

    [Test]
    public void ElementResources_ReadOnlyAndThrowingLocalResources_DoNotCrashOverrideLocally()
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

            var parent = new Border();
            parent.Resources["SharedToken"] = Colors.SteelBlue;

            var readOnlyChild = new Border { Resources = new ReadOnlyResourceDictionary() };
            parent.Child = readOnlyChild;

            using var readOnlyVm = new ElementResourcesViewModel(readOnlyChild, session, static () => null, isInitiallyActive: true);
            readOnlyVm.FocusResourceKey("SharedToken");

            Assert.That(readOnlyVm.CanOverrideLocally, Is.False);
            Assert.That(readOnlyVm.OverrideLocallyCommand.CanExecute(null), Is.False);

            var throwingChild = new Border { Resources = new ThrowingWriteResourceDictionary() };
            parent.Child = throwingChild;

            using var throwingVm = new ElementResourcesViewModel(throwingChild, session, static () => null, isInitiallyActive: true);
            throwingVm.FocusResourceKey("SharedToken");

            Assert.That(throwingVm.CanOverrideLocally, Is.True);
            Assert.DoesNotThrow(() => throwingVm.OverrideLocallyCommand.Execute(null));
            Assert.That(throwingVm.HasActionError, Is.True);
            Assert.That(throwingVm.ActionErrorMessage, Does.Contain("Write rejected"));
        });
    }

    [Test]
    public void PropertyPathResolver_OverloadedIndexerAndThrowingEnumerable_ReturnErrorInsteadOfThrowing()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var indexerTarget = new OverloadedIndexerTarget();
            var resolvedItem = PropertyPathResolver.TryResolve(indexerTarget, "Target", "Target.Item", out _, out var itemError);
            Assert.That(resolvedItem, Is.False);
            Assert.That(itemError, Does.Contain("Item"));

            var resolvedLabel = PropertyPathResolver.TryResolve(indexerTarget, "Target", "Target.Label", out var labelChain, out var labelError);
            Assert.That(resolvedLabel, Is.True, labelError);
            Assert.That(labelChain[^1].Target, Is.EqualTo("ok"));

            var resolvedEnum = PropertyPathResolver.TryResolve(new ThrowingCollection(), "Seq", "Seq[0]", out _, out var enumError);
            Assert.That(resolvedEnum, Is.False);
            Assert.That(enumError, Does.Contain("Failed to enumerate"));
        });
    }

    [Test]
    public void TemplateBindingEditor_ThrowingDirectPropertyOnTemplatedParent_LoadsCatalogWithoutCrashing()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var host = new ThrowingDirectPropertyControl
            {
                Background = Brushes.Orange,
                Template = new FuncControlTemplate<ThrowingDirectPropertyControl>((_, _) => new Border()),
            };

            var window = new Window { Width = 200, Height = 120, Content = host };
            window.Show();
            try
            {
                host.ApplyTemplate();
                Dispatcher.UIThread.RunJobs();

                var part = host.GetVisualChildren().OfType<Border>().First();
                var editor = new TemplateBindingEditorViewModel(part, Border.BackgroundProperty, static () => { });

                Assert.DoesNotThrow(() => editor.EnsureCatalogLoaded());
                Assert.That(editor.HasTemplateProperties, Is.True);
                Assert.That(
                    editor.FilteredTemplateProperties.Any(p => ReferenceEquals(p.Property, TemplatedControl.BackgroundProperty)),
                    Is.True);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void PropertyValueSourcePopover_RefreshesLiveOnExternalEntryAndLedgerChanges_AndUnsubscribesOnDispose()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new BrushVm { Fill = Brushes.Red };
            var border = new Border { DataContext = vm };
            border.Bind(Border.BackgroundProperty, new ReflectionBinding(nameof(BrushVm.Fill)));

            var ledger = new DevToolsChangeLedger(new NullSourceLocator());
            using var explorer = CreateExplorer(border, ledger);
            var pane = explorer.NavigationFrames[0];
            var bgEntry = pane.VisibleEntries.First(e => ReferenceEquals(e.AvaloniaProperty, Border.BackgroundProperty));

            var popover = new PropertyValueSourcePopoverViewModel(pane, bgEntry) { IsPinnedWindow = true };
            Assert.That(popover.ClearLocalOverrideCommand.CanExecute(null), Is.False);

            // External inline edit overrides the binding -> popover updates automatically.
            Assert.That(bgEntry.TrySetValue(Brushes.Blue, out var err), Is.True, err);
            Assert.That(popover.ClearLocalOverrideCommand.CanExecute(null), Is.True);

            // External revert via Changes ledger -> popover updates automatically.
            Assert.That(ledger.RevertAll(), Is.GreaterThan(0));
            Assert.Multiple(() =>
            {
                Assert.That(border.Background, Is.SameAs(Brushes.Red));
                Assert.That(popover.ClearLocalOverrideCommand.CanExecute(null), Is.False);
            });

            // Disposing unsubscribes cleanly without throwing on subsequent edits.
            popover.Dispose();
            Assert.DoesNotThrow(() =>
            {
                bgEntry.TrySetValue(Brushes.Green, out _);
                ledger.RevertAll();
            });
        });
    }

    [Test]
    public void PropertyEntry_TrySetValueNotifiesPaneFilterAndReadOnlyCannotDetach()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var border = new Border();
            using var explorer = CreateExplorer(border);
            var pane = explorer.NavigationFrames[0];
            pane.ShowUnsetProperties = false;

            var opacityEntry = pane.VisibleEntries.FirstOrDefault(e => ReferenceEquals(e.AvaloniaProperty, Visual.OpacityProperty));
            Assert.That(opacityEntry, Is.Null);

            // Locate and mutate the hidden unset entry via FocusAvaloniaProperty -> then hide unset and mutate another entry.
            pane.ShowUnsetProperties = true;
            var widthEntry = pane.VisibleEntries.First(e => ReferenceEquals(e.AvaloniaProperty, Layoutable.WidthProperty));
            Assert.That(widthEntry.IsUnset, Is.True);

            pane.ShowUnsetProperties = false;
            Assert.That(pane.VisibleEntries.Contains(widthEntry), Is.False);

            Assert.That(widthEntry.TrySetValue(123.0, out var err), Is.True, err);
            Assert.That(pane.VisibleEntries.Contains(widthEntry), Is.True);

            pane.ShowUnsetProperties = true;
            var boundsEntry = pane.VisibleEntries.First(e => ReferenceEquals(e.AvaloniaProperty, Visual.BoundsProperty));
            Assert.That(boundsEntry.IsReadOnly, Is.True);
            Assert.That(boundsEntry.CanDetachBinding, Is.False);
        });
    }

    [Test]
    public void ElementTreeDirtyQueue_HandlesReentrantRequestsAndMidFlushDispose()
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
            var border = new Border();
            using var node = new ElementTreeNode(border, null, ElementsTreeMode.Visual, registry, refreshHold: hold);

            var reentrantCalls = 0;
            node.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ElementTreeNode.ClassesText) && reentrantCalls < 30)
                {
                    reentrantCalls++;
                    border.Classes.Set("toggle", reentrantCalls % 2 == 1);
                }
            };

            hold.SetHeld(true);
            border.Classes.Add("pulse");
            hold.SetHeld(false);

            Assert.That(reentrantCalls, Is.EqualTo(16));

            // Mid-flush disposal must not throw.
            var border2 = new Border();
            var node2 = new ElementTreeNode(border2, null, ElementsTreeMode.Visual, registry, refreshHold: hold);
            node2.EnsureChildrenInitialized();
            node2.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ElementTreeNode.ClassesText))
                {
                    node2.Dispose();
                }
            };

            Assert.DoesNotThrow(() =>
            {
                hold.SetHeld(true);
                border2.Classes.Add("gone");
                node2.DirtyQueue.RequestReconcile(node2);
                hold.SetHeld(false);
            });
            Assert.That(node2.IsDisposed, Is.True);
        });
    }

    [Test]
    public void MultiBindingEditor_PreservesModeAndRelativeSourceAcrossRecipeRoundTrip()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var rel = new RelativeSource(RelativeSourceMode.FindAncestor) { AncestorType = typeof(Window), AncestorLevel = 2 };
            var originalRecipe = new MultiBindingRecipe(
                [new ReflectionBinding("A"), new ReflectionBinding("B")],
                StringFormat: "{0}-{1}",
                Mode: BindingMode.OneTime,
                RelativeSource: rel);

            var editor = new MultiBindingEditorViewModel(TextBlock.TextProperty, static () => { });
            editor.SyncFromProvenance(provenance: null, originalRecipe, resetInputs: true);

            var rebuilt = editor.TryBuildRecipe(out var error) as MultiBindingRecipe;
            Assert.That(rebuilt, Is.Not.Null, error);
            if (rebuilt is null)
            {
                return;
            }

            Assert.Multiple(() =>
            {
                Assert.That(rebuilt.Mode, Is.EqualTo(BindingMode.OneTime));
                Assert.That(rebuilt.RelativeSource, Is.SameAs(rel));
                Assert.That(rebuilt.StringFormat, Is.EqualTo("{0}-{1}"));
                Assert.That(rebuilt.Bindings, Has.Count.EqualTo(2));
            });
        });
    }

    [Test]
    public void ValueFrameItem_UnresolvedAndThrowingResources_NormalizeGracefully()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var border = new Border();
            border.Styles.Add(new Style(x => x.OfType<Border>())
            {
                Setters =
                {
                    new Setter(Border.BackgroundProperty, new DynamicResourceExtension("MissingResourceKey")),
                },
            });

            var window = new Window { Width = 120, Height = 80, Content = border };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                using var stylesVm = new ElementStylesViewModel(
                    border,
                    new NullSourceLocator(),
                    clipboardProvider: null,
                    static _ => { });

                var missingSetter = stylesVm.AppliedFrames
                    .SelectMany(f => f.Setters)
                    .OfType<ResourceSetterItem>()
                    .FirstOrDefault(s => Equals(s.ResourceKey, "MissingResourceKey"));

                Assert.That(missingSetter, Is.Not.Null);
                if (missingSetter is null)
                {
                    return;
                }

                Assert.That(missingSetter.ValueText, Is.EqualTo("(unresolved)"));

                // Also verify a throwing resource provider does not crash ValueFrameItem construction.
                var throwingProvider = new ThrowingResourceProvider();
                border.Resources.MergedDictionaries.Add(throwingProvider);
                throwingProvider.ShouldThrow = true;
                try
                {
                    Assert.DoesNotThrow(() =>
                    {
                        using var throwingStylesVm = new ElementStylesViewModel(
                            border,
                            new NullSourceLocator(),
                            clipboardProvider: null,
                            static _ => { });
                        Assert.That(throwingStylesVm.AppliedFrames, Is.Not.Empty);
                    });
                }
                finally
                {
                    throwingProvider.ShouldThrow = false;
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void PropertyPane_DictionaryExternalRevert_RebuildsContainerEntries()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var dict = new Dictionary<string, string> { ["existing"] = "a" };
            var ledger = new DevToolsChangeLedger(new NullSourceLocator());
            using var explorer = CreateExplorer(dict, ledger);
            var pane = explorer.NavigationFrames[0];

            pane.NewDictionaryKeyText = "added";
            pane.NewItemText = "b";
            Assert.That(pane.TryAddItem(), Is.True);
            Assert.That(pane.VisibleEntries.Any(e => e.Name == "added"), Is.True);

            // External revert through the ledger removes the key from a non-INCC Dictionary<string, string>.
            Assert.That(ledger.RevertAll(), Is.EqualTo(1));
            Assert.That(dict.ContainsKey("added"), Is.False);
            Assert.That(pane.VisibleEntries.Any(e => e.Name == "added"), Is.False);
            Assert.That(pane.VisibleEntries, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void PropertiesExplorer_NavigationHistoryIsCappedAtMaxHistoryDepth()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var root = new DrillNode("root");
            var child = new DrillNode("child");
            root.Next = child;
            child.Next = root;

            using var explorer = CreateExplorer(root);
            for (var i = 0; i < PropertiesExplorerViewModel.MaxHistoryDepth + 15; i++)
            {
                var pane = explorer.CurrentFrame;
                Assert.That(pane, Is.Not.Null);
                if (pane is null)
                {
                    return;
                }

                var nextEntry = pane.VisibleEntries.First(e => e.Name == nameof(DrillNode.Next));
                pane.RequestOpenEntry(nextEntry);
            }

            Assert.That(explorer.BackHistoryCount, Is.EqualTo(PropertiesExplorerViewModel.MaxHistoryDepth));

            // Back navigation still works cleanly all the way to the oldest retained snapshot.
            for (var i = 0; i < PropertiesExplorerViewModel.MaxHistoryDepth; i++)
            {
                explorer.NavigateBack();
            }

            Assert.That(explorer.CanGoBack, Is.False);
            Assert.That(explorer.ForwardHistoryCount, Is.EqualTo(PropertiesExplorerViewModel.MaxHistoryDepth));
        });
    }
}
