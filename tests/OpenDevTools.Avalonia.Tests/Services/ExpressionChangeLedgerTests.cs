using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;
using OpenDevTools.Avalonia.Inspection.Styles;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.Changes;
using OpenDevTools.Avalonia.Services.SourceMapping;
using OpenDevTools.Avalonia.Views.Elements;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

namespace OpenDevTools.Avalonia.Tests.Services;

[TestFixture]
public class ExpressionChangeLedgerTests
{
    private sealed class SampleVm : INotifyPropertyChanged
    {
        private string _title = "Initial";
        private string _subtitle = "Sub";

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

        public string Subtitle
        {
            get => _subtitle;
            set
            {
                if (_subtitle == value)
                {
                    return;
                }

                _subtitle = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Subtitle)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class FakeSourceLocator(Func<object, SourceLocation?> locate) : ISourceLocator
    {
        public SourceLocation? Locate(object target) => locate(target);

        public SourceLocation? LocateResource(IResourceDictionary dictionary, object key) => null;
    }

    private sealed class FakeSourceNavigationService(Func<SourceLocation?, bool> canOpen) : ISourceNavigationService
    {
        public SourceLocation? LastOpened { get; private set; }

        public ExternalEditorKind DetectedEditor => ExternalEditorKind.Custom;

        public string DetectedEditorDisplayName => "FakeEditor";

        public bool CanOpen(SourceLocation? location) => canOpen(location);

        public string GetOpenActionLabel(SourceLocation location) => $"Open {location.DisplayText}";

        public SourceNavigationResult Open(SourceLocation location)
        {
            LastOpened = location;
            return new SourceNavigationResult(true);
        }
    }

    private static (PropertiesExplorerViewModel Explorer, PropertyEntry Entry) CreatePropertyEntry(
        AvaloniaObject target,
        AvaloniaProperty property,
        DevToolsChangeLedger ledger)
    {
        var explorer = new PropertiesExplorerViewModel(
            target,
            target.GetType().Name,
            DefaultPropertyEditorRegistry.Create(),
            ledger,
            [],
            static () => false);
        var pane = explorer.CurrentFrame;
        Assert.That(pane, Is.Not.Null);
        var entry = pane.VisibleEntries.First(e => ReferenceEquals(e.AvaloniaProperty, property));
        return (explorer, entry);
    }

    [Test]
    public void DynamicResource_SameResolvedColorSwitch_RecordsExportsReturnsToBaselineAndRevertsLive()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var blueA = new SolidColorBrush(Colors.CornflowerBlue);
            var blueB = new SolidColorBrush(Colors.CornflowerBlue);
            var green = new SolidColorBrush(Colors.LimeGreen);

            var border = new Border();
            border.Resources["BrushA"] = blueA;
            border.Resources["BrushB"] = blueB;
            border.Bind(Border.BackgroundProperty, new DynamicResourceExtension("BrushA"));

            var ledger = new DevToolsChangeLedger(new FakeSourceLocator(_ => null));
            var export = new ChangeExportService(new DefaultXamlValueSerializer(), new SourceSnippetReader());
            var (explorer, bgEntry) = CreatePropertyEntry(border, Border.BackgroundProperty, ledger);
            using var _ = explorer;

            Assert.That(bgEntry.TryApplyExpression(new DynamicResourceRecipe("BrushB"), out var err), Is.True, err);
            Assert.That(ledger.TotalCount, Is.EqualTo(1));

            var change = ledger.Entries[0];
            Assert.That(change.OldValueSummary, Is.EqualTo("{DynamicResource BrushA}"));
            Assert.That(change.NewValueSummary, Is.EqualTo("{DynamicResource BrushB}"));
            Assert.That(export.FormatEntryXaml(change), Is.EqualTo("Background=\"{DynamicResource BrushB}\""));

            // Switching back to the original expression clears the ledger entry.
            Assert.That(bgEntry.TryApplyExpression(new DynamicResourceRecipe("BrushA"), out err), Is.True, err);
            Assert.That(ledger.TotalCount, Is.Zero);

            // Switch to BrushB again, then Revert must truly re-attach {DynamicResource BrushA}.
            Assert.That(bgEntry.TryApplyExpression(new DynamicResourceRecipe("BrushB"), out err), Is.True, err);
            Assert.That(ledger.TotalCount, Is.EqualTo(1));
            Assert.That(ledger.Revert(ledger.Entries[0]), Is.True);
            Assert.That(ledger.TotalCount, Is.Zero);

            border.Resources["BrushA"] = green;
            Assert.That(border.Background, Is.SameAs(green));
        });
    }

    [Test]
    public void Revert_StyleToLocalDynamicResource_RestoresStyleWithoutLingeringLocalExpression()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var red = new SolidColorBrush(Colors.Red);
            var yellow = new SolidColorBrush(Colors.Yellow);
            var border = new Border();
            border.Resources["Accent"] = yellow;
            border.Styles.Add(new Style(x => x.OfType<Border>())
            {
                Setters = { new Setter(Border.BackgroundProperty, red) },
            });

            var window = new Window { Content = border };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                Assert.That(border.Background, Is.SameAs(red));

                var ledger = new DevToolsChangeLedger(new FakeSourceLocator(_ => null));
                var (explorer, bgEntry) = CreatePropertyEntry(border, Border.BackgroundProperty, ledger);
                using var _ = explorer;

                Assert.That(bgEntry.TryApplyExpression(new DynamicResourceRecipe("Accent"), out var err), Is.True, err);
                Assert.That(border.Background, Is.SameAs(yellow));
                Assert.That(ledger.TotalCount, Is.EqualTo(1));

                Assert.That(ledger.Revert(ledger.Entries[0]), Is.True);
                Assert.That(ledger.TotalCount, Is.Zero);
                Assert.That(AvaloniaInternals.GetPropertyValueSourceSummary(border, Border.BackgroundProperty).Priority, Is.EqualTo(BindingPriority.Style));
                Assert.That(border.Background, Is.SameAs(red));

                border.Resources["Accent"] = new SolidColorBrush(Colors.Purple);
                Assert.That(border.Background, Is.SameAs(red));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void Revert_LocalLiteralToDynamicResource_DetachesLocalExpressionAndRestoresLiteral()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var originalBrush = new SolidColorBrush(Colors.Orange);
            var resourceBrush = new SolidColorBrush(Colors.Teal);
            var border = new Border { Background = originalBrush };
            border.Resources["Alt"] = resourceBrush;

            var ledger = new DevToolsChangeLedger(new FakeSourceLocator(_ => null));
            var (explorer, bgEntry) = CreatePropertyEntry(border, Border.BackgroundProperty, ledger);
            using var _ = explorer;

            Assert.That(bgEntry.TryApplyExpression(new DynamicResourceRecipe("Alt"), out var err), Is.True, err);
            Assert.That(border.Background, Is.SameAs(resourceBrush));
            Assert.That(ledger.TotalCount, Is.EqualTo(1));

            Assert.That(ledger.Revert(ledger.Entries[0]), Is.True);
            Assert.That(border.Background, Is.SameAs(originalBrush));
            bgEntry.RefreshValue();
            Assert.That(bgEntry.HasActiveExpression, Is.False);

            border.Resources["Alt"] = new SolidColorBrush(Colors.Cyan);
            Assert.That(border.Background, Is.SameAs(originalBrush));
        });
    }

    [Test]
    public void DetachBinding_KeepCurrentValue_RecordsDetachExportsPromptAndRevertsLiveBinding()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "Hello" };
            var tb = new TextBlock { DataContext = vm };
            tb.Bind(TextBlock.TextProperty, new ReflectionBinding(nameof(SampleVm.Title)));
            Assert.That(tb.Text, Is.EqualTo("Hello"));

            var ledger = new DevToolsChangeLedger(new FakeSourceLocator(_ => null));
            var export = new ChangeExportService(new DefaultXamlValueSerializer(), new SourceSnippetReader());
            var (explorer, textEntry) = CreatePropertyEntry(tb, TextBlock.TextProperty, ledger);
            using var _ = explorer;

            textEntry.DetachBinding(keepCurrentValue: true);
            Assert.That(ledger.TotalCount, Is.EqualTo(1));

            var change = ledger.Entries[0];
            Assert.That(change.LastMutationKind, Is.EqualTo(PropertyMutationKind.DetachExpression));
            Assert.That(change.OldValueSummary, Is.EqualTo("{Binding Title}"));
            Assert.That(change.NewValueSummary, Is.EqualTo("Hello"));
            Assert.That(export.FormatEntryXaml(change), Is.EqualTo("Text=\"Hello\""));
            Assert.That(export.ExportAiPrompt([change]), Does.Contain("*(detached ReflectionBinding)*"));

            vm.Title = "DetachedIgnored";
            Assert.That(tb.Text, Is.EqualTo("Hello"));

            Assert.That(ledger.Revert(change), Is.True);
            Assert.That(tb.Text, Is.EqualTo("DetachedIgnored"));
            vm.Title = "LiveAgain";
            Assert.That(tb.Text, Is.EqualTo("LiveAgain"));
        });
    }

    [Test]
    public void NonReplayableBinding_OverriddenByLiteralRevertsViaUpdateTarget_DetachedRefusesRevert()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var vm = new SampleVm { Title = "FromVm" };
            var tb = new TextBlock { DataContext = vm };
            tb.Bind(TextBlock.TextProperty, CompiledBinding.Create<SampleVm, string>(static x => x.Title, mode: BindingMode.OneWay));
            Assert.That(tb.Text, Is.EqualTo("FromVm"));

            var ledger = new DevToolsChangeLedger(new FakeSourceLocator(_ => null));
            var (explorer, textEntry) = CreatePropertyEntry(tb, TextBlock.TextProperty, ledger);
            using var _ = explorer;

            Assert.That(textEntry.TrySetValue("TempOverride", out var err), Is.True, err);
            Assert.That(tb.Text, Is.EqualTo("TempOverride"));
            Assert.That(ledger.TotalCount, Is.EqualTo(1));
            Assert.That(ledger.Entries[0].CanRevert, Is.True);
            Assert.That(textEntry.CanRevertSessionChange, Is.True);

            // TryRestoreBindingTarget clears the ledger entry automatically.
            Assert.That(textEntry.TryRestoreBindingTarget(), Is.True);
            Assert.That(tb.Text, Is.EqualTo("FromVm"));
            Assert.That(ledger.TotalCount, Is.Zero);

            // Override again and verify ledger.Revert restores live binding.
            Assert.That(textEntry.TrySetValue("OverrideAgain", out err), Is.True, err);
            Assert.That(ledger.Revert(ledger.Entries[0]), Is.True);
            vm.Title = "VmUpdated";
            Assert.That(tb.Text, Is.EqualTo("VmUpdated"));

            // Verify a non-replayable local expression (IObservable) refuses revert honestly once detached.
            var obsTb = new TextBlock();
            using var sub = obsTb.Bind(TextBlock.TextProperty, new ConstantObservable<string>("ObsValue"));
            Assert.That(obsTb.Text, Is.EqualTo("ObsValue"));

            var obsLedger = new DevToolsChangeLedger(new FakeSourceLocator(_ => null));
            var (obsExplorer, obsEntry) = CreatePropertyEntry(obsTb, TextBlock.TextProperty, obsLedger);
            using var obsExp = obsExplorer;

            obsEntry.DetachBinding(keepCurrentValue: true);
            Assert.That(obsLedger.TotalCount, Is.EqualTo(1));
            var obsChange = obsLedger.Entries[0];
            Assert.That(obsChange.OriginalExpression, Is.Not.Null);
            Assert.That(obsChange.OriginalExpression?.CanReplay, Is.False);
            Assert.That(obsChange.CanRevert, Is.False);
            Assert.That(obsChange.RevertDisabledReason, Is.Not.Null.And.Not.Empty);
            Assert.That(obsEntry.CanRevertSessionChange, Is.False);
            Assert.That(obsLedger.Revert(obsChange), Is.False);
        });
    }

    [Test]
    public void MultiBinding_ExportsPropertyElementAndConflictDetectionSeparatesExpressions()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var tempFile = Path.Combine(Path.GetTempPath(), $"odt_expr_conflict_{Guid.NewGuid():N}.axaml");
            File.WriteAllText(tempFile, "<TextBlock Text=\"{Binding Title}\"/>");
            try
            {
                var loc = new SourceLocation(tempFile, new Uri(tempFile), 1, 1, SourceOriginKind.Xaml);
                var vm = new SampleVm();
                var tb1 = new TextBlock { DataContext = vm };
                var tb2 = new TextBlock { DataContext = vm };

                var ledger = new DevToolsChangeLedger(new FakeSourceLocator(_ => loc));
                var export = new ChangeExportService(new DefaultXamlValueSerializer(), new SourceSnippetReader());

                var (exp1, entry1) = CreatePropertyEntry(tb1, TextBlock.TextProperty, ledger);
                var (exp2, entry2) = CreatePropertyEntry(tb2, TextBlock.TextProperty, ledger);
                using var _1 = exp1;
                using var _2 = exp2;

                var multiRecipe = new MultiBindingRecipe(
                    [new ReflectionBinding(nameof(SampleVm.Title)), new ReflectionBinding(nameof(SampleVm.Subtitle))],
                    StringFormat: "{0} - {1}");
                Assert.That(entry1.TryApplyExpression(multiRecipe, out var err), Is.True, err);
                Assert.That(entry2.TryApplyExpression(new ReflectionBindingRecipe(nameof(SampleVm.Title)), out err), Is.True, err);

                var change1 = ledger.Entries[0];
                var change2 = ledger.Entries[1];
                var xaml = export.FormatEntryXaml(change1);
                Assert.That(xaml, Does.Contain("<TextBlock.Text>"));
                Assert.That(xaml, Does.Contain("<MultiBinding StringFormat=\"{0} - {1}\">"));
                Assert.That(xaml, Does.Contain("</MultiBinding>"));
                Assert.That(xaml, Does.Contain("</TextBlock.Text>"));

                var conflicts = export.DetectConflicts([change1, change2]);
                Assert.That(conflicts.ContainsKey(change1.Id), Is.True);
                Assert.That(conflicts.ContainsKey(change2.Id), Is.True);

                var prompt = export.ExportAiPrompt([change1]);
                Assert.That(prompt, Does.Contain("```xml"));
                Assert.That(prompt, Does.Not.Contain("source currently uses"));
            }
            finally
            {
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
        });
    }

    [Test]
    public void StylesView_ResourceSetterRevealAndValueFrameSourceLink_WorkEndToEnd()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            var styleLoc = new SourceLocation("C:\\fake\\Styles.axaml", new Uri("file:///C:/fake/Styles.axaml"), 15, 2, SourceOriginKind.Xaml);
            var style = new Style(x => x.OfType<Border>())
            {
                Setters = { new Setter(Border.BackgroundProperty, new DynamicResourceExtension("CardBg")) },
            };

            var border = new Border { Name = "Card" };
            border.Resources["CardBg"] = new SolidColorBrush(Colors.MediumSlateBlue);
            border.Styles.Add(style);

            using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
            var window = new Window { Width = 240, Height = 160, Content = border };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                session.RootRegistry.RefreshHostTopLevels();
                using var elementsVm = new ElementsViewModel(session);
                elementsVm.SelectTarget(border);
                elementsVm.SelectedDetailsTab = ElementsDetailsTab.Styles;

                var stylesVm = elementsVm.CurrentStyles;
                Assert.That(stylesVm, Is.Not.Null);
                var resourceSetter = stylesVm?.AppliedFrames
                    .SelectMany(static f => f.Setters)
                    .OfType<ResourceSetterItem>()
                    .FirstOrDefault(static s => s.ResourceKeyText == "CardBg");
                Assert.That(resourceSetter, Is.Not.Null);
                Assert.That(resourceSetter?.CanRevealResource, Is.True);

                resourceSetter?.RevealResourceCommand.Execute(null);
                Assert.That(elementsVm.SelectedDetailsTab, Is.EqualTo(ElementsDetailsTab.Resources));
                Assert.That(elementsVm.CurrentResources?.SelectedResource?.KeyText, Is.EqualTo("CardBg"));

                var fakeLocator = new FakeSourceLocator(obj => ReferenceEquals(obj, style) ? styleLoc : null);
                var fakeNav = new FakeSourceNavigationService(static _ => true);
                var diagFrame = AvaloniaInternals.GetPropertyValueSourceSummary(border, Border.BackgroundProperty);
                Assert.That(diagFrame.Priority, Is.EqualTo(BindingPriority.Style));

                var rawFrame = AvaloniaInternals
                    .GetStyleValueFrames(border)
                    .First(f => f.Values.Any(static v => ReferenceEquals(v.Property, Border.BackgroundProperty)));
                var frameItem = new ValueFrameItem(border, rawFrame, null, static _ => { }, fakeLocator, fakeNav);
                Assert.That(frameItem.HasSource, Is.True);
                Assert.That(frameItem.CanOpenSource, Is.True);
                Assert.That(frameItem.SourceLocation, Is.EqualTo(styleLoc));
                frameItem.OpenSourceCommand.Execute(null);
                Assert.That(fakeNav.LastOpened, Is.EqualTo(styleLoc));
            }
            finally
            {
                window.Close();
            }
        });
    }

    private sealed class ConstantObservable<T>(T value) : IObservable<T>
    {
        public IDisposable Subscribe(IObserver<T> observer)
        {
            observer.OnNext(value);
            return new EmptyDisposable();
        }

        private sealed class EmptyDisposable : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }
}
