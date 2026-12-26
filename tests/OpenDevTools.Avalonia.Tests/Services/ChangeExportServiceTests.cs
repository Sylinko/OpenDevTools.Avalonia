using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Services.Changes;
using OpenDevTools.Avalonia.Services.SourceMapping;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

namespace OpenDevTools.Avalonia.Tests.Services;

[TestFixture]
public class ChangeExportServiceTests
{
    [Test]
    public void MutationContext_CapturesTreePathAncestorSourceClassesAndDataContext_AndSurvivesDetach()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var tempFile = Path.Combine(Path.GetTempPath(), $"cd_ctx_{Guid.NewGuid():N}.axaml");
            File.WriteAllText(tempFile, "<Window>\n  <StackPanel>\n  </StackPanel>\n</Window>");
            try
            {
                var panelSource = new SourceLocation(tempFile, new Uri(tempFile), 2, 3, SourceOriginKind.Xaml);
                var border = new Border
                {
                    Name = "Card",
                    DataContext = new SampleItemViewModel(),
                };
                border.Classes.Add("card");
                var panel = new StackPanel { Children = { border } };
                var window = new Window { Content = panel };
                window.Show();

                try
                {
                    Dispatcher.UIThread.RunJobs();
                    var ledger = new DevToolsChangeLedger(new FakeSourceLocator(target =>
                        ReferenceEquals(target, panel) ? panelSource : null));

                    ledger.RecordMutation(new PropertyMutationRecord(
                        border,
                        "Border#Card.Padding",
                        nameof(Border.Padding),
                        Border.PaddingProperty,
                        new Thickness(4),
                        new Thickness(12, 8),
                        DateTimeOffset.Now,
                        RootTarget: border,
                        EntryKind: PropertyEntryKind.Avalonia,
                        MutationKind: PropertyMutationKind.SetValue,
                        OldPriority: BindingPriority.LocalValue,
                        HadLocalValue: true));

                    // Detach from visual tree to prove context was captured at mutation time.
                    panel.Children.Remove(border);

                    Assert.That(ledger.Entries.Count, Is.EqualTo(1));
                    var entry = ledger.Entries[0];
                    Assert.Multiple(() =>
                    {
                        Assert.That(entry.SourceLocation, Is.Null);
                        Assert.That(entry.IsUsingAncestorSource, Is.True);
                        Assert.That(entry.EffectiveSourceLocation, Is.EqualTo(panelSource));
                        Assert.That(entry.Context.NearestAncestorDescription, Is.EqualTo("StackPanel"));
                        Assert.That(entry.Context.ElementTreePath, Does.Contain("Window > "));
                        Assert.That(entry.Context.ElementTreePath, Does.EndWith("StackPanel > Border#Card"));
                        Assert.That(entry.Context.ElementClasses, Is.EqualTo(new[] { "card" }));
                        Assert.That(entry.Context.DataContextTypeName, Is.EqualTo(nameof(SampleItemViewModel)));
                    });
                }
                finally
                {
                    window.Close();
                }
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
    public void MutationContext_CapturesStyleProvenanceForStyledProperty()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var styleSource = new SourceLocation("C:\\fake\\Theme.axaml", new Uri("file:///C:/fake/Theme.axaml"), 42, 5, SourceOriginKind.Xaml);
            var style = new Style(static x => x.OfType<Border>().Class("card"));
            style.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("CardBgBrush")));

            var border = new Border { Width = 80, Height = 40 };
            border.Classes.Add("card");
            var window = new Window
            {
                Width = 200,
                Height = 120,
                Content = border,
            };
            window.Resources["CardBgBrush"] = new SolidColorBrush(Colors.DarkSlateGray);
            window.Styles.Add(style);
            window.Show();

            try
            {
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var ledger = new DevToolsChangeLedger(new FakeSourceLocator(target =>
                    ReferenceEquals(target, style) ? styleSource : null));
                var explorer = new PropertiesExplorerViewModel(
                    border,
                    "Border",
                    DefaultPropertyEditorRegistry.Create(),
                    ledger,
                    [],
                    () => false);
                try
                {
                    var pane = explorer.CurrentFrame;
                    Assert.That(pane, Is.Not.Null);
                    var bgEntry = pane.VisibleEntries.First(e => e.Name == nameof(Border.Background));
                    Assert.That(bgEntry.Priority, Is.EqualTo(BindingPriority.StyleTrigger));
                    Assert.That(bgEntry.TrySetValue(new SolidColorBrush(Colors.CornflowerBlue), out _), Is.True);

                    var change = ledger.Entries.Single();
                    Assert.That(change.Context.StyleProvenance, Is.Not.Null);
                    Assert.Multiple(() =>
                    {
                        Assert.That(change.Context.StyleProvenance?.SelectorDescription, Does.Contain("Border.card"));
                        Assert.That(change.Context.StyleProvenance?.SourceLocation, Is.EqualTo(styleSource));
                        Assert.That(change.Context.StyleProvenance?.OriginalExpression, Is.EqualTo("{DynamicResource CardBgBrush}"));
                    });
                }
                finally
                {
                    explorer.Dispose();
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void DetectConflicts_FlagsDifferentValuesOnSameSourceLineAndIgnoresIdenticalValues()
    {
        var exportService = new ChangeExportService(new DefaultXamlValueSerializer(), new SourceSnippetReader());
        var sharedSource = new SourceLocation("C:\\fake\\Item.axaml", new Uri("file:///C:/fake/Item.axaml"), 18, 6, SourceOriginKind.Xaml);
        var ledger = new DevToolsChangeLedger(new FakeSourceLocator(_ => sharedSource));

        var itemA = new Border { DataContext = new SampleItemViewModel() };
        var itemB = new Border { DataContext = new SampleItemViewModel() };

        ledger.RecordMutation(new PropertyMutationRecord(
            itemA, "Border.Padding", nameof(Border.Padding), Border.PaddingProperty,
            new Thickness(4), new Thickness(8), DateTimeOffset.Now, RootTarget: itemA));
        ledger.RecordMutation(new PropertyMutationRecord(
            itemB, "Border.Padding", nameof(Border.Padding), Border.PaddingProperty,
            new Thickness(4), new Thickness(12), DateTimeOffset.Now, RootTarget: itemB));

        // Identical values on Margin must NOT produce a conflict.
        ledger.RecordMutation(new PropertyMutationRecord(
            itemA, "Border.Margin", nameof(Border.Margin), Border.MarginProperty,
            new Thickness(0), new Thickness(6), DateTimeOffset.Now, RootTarget: itemA));
        ledger.RecordMutation(new PropertyMutationRecord(
            itemB, "Border.Margin", nameof(Border.Margin), Border.MarginProperty,
            new Thickness(0), new Thickness(6), DateTimeOffset.Now, RootTarget: itemB));

        var conflicts = exportService.DetectConflicts(ledger.Entries);
        Assert.Multiple(() =>
        {
            Assert.That(conflicts.Count, Is.EqualTo(2));
            Assert.That(conflicts.ContainsKey(ledger.Entries[0].Id), Is.True);
            Assert.That(conflicts.ContainsKey(ledger.Entries[1].Id), Is.True);
            Assert.That(conflicts.ContainsKey(ledger.Entries[2].Id), Is.False);
            Assert.That(conflicts.ContainsKey(ledger.Entries[3].Id), Is.False);
            Assert.That(conflicts[ledger.Entries[0].Id].PropertyDisplayName, Is.EqualTo("Border.Padding"));
            Assert.That(conflicts[ledger.Entries[0].Id].ConflictingEntries.Count, Is.EqualTo(2));
        });
    }

    [Test]
    public void ExportXamlSnippetsAndNeutralAiPrompt_IncludeContextDeduplicationMarkupAndConflicts()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"cd_export_{Guid.NewGuid():N}.axaml");
        File.WriteAllText(
            tempFile,
            """
            <StackPanel>
              <Border x:Name="Card"
                      Background="{DynamicResource CardBg}"
                      Classes="base">
                <TextBlock Text="Hello" />
              </Border>
              <Border Padding="4" />
            </StackPanel>
            """);
        try
        {
            var cardSource = new SourceLocation(tempFile, new Uri(tempFile), 2, 3, SourceOriginKind.Xaml);
            var itemSource = new SourceLocation(tempFile, new Uri(tempFile), 7, 3, SourceOriginKind.Xaml);
            var exportService = new ChangeExportService(new DefaultXamlValueSerializer(), new SourceSnippetReader());

            var transform = new RotateTransform(30);
            var card = new Border { Name = "Card", RenderTransform = transform };
            card.Classes.Add("base");
            var itemA = new Border { DataContext = new SampleItemViewModel() };
            var itemB = new Border { DataContext = new SampleItemViewModel() };

            var ledger = new DevToolsChangeLedger(new FakeSourceLocator(target =>
            {
                if (ReferenceEquals(target, card))
                {
                    return cardSource;
                }

                if (ReferenceEquals(target, itemA) || ReferenceEquals(target, itemB))
                {
                    return itemSource;
                }

                return null;
            }));

            // Card edits: Background (overrides DynamicResource), sub-object RenderTransform edits (deduped), Class add, ClearValue.
            ledger.RecordMutation(new PropertyMutationRecord(
                card, "Border#Card.Background", nameof(Border.Background), Border.BackgroundProperty,
                new SolidColorBrush(Colors.White), new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B)),
                DateTimeOffset.Now, RootTarget: card, OldPriority: BindingPriority.Style, HadLocalValue: false));
            ledger.RecordMutation(new PropertyMutationRecord(
                transform, "Border#Card.RenderTransform.Angle", nameof(RotateTransform.Angle), RotateTransform.AngleProperty,
                0.0, 30.0, DateTimeOffset.Now, RootTarget: card));
            transform.CenterX = 12.0;
            ledger.RecordMutation(new PropertyMutationRecord(
                transform, "Border#Card.RenderTransform.CenterX", nameof(RotateTransform.CenterX), RotateTransform.CenterXProperty,
                0.0, 12.0, DateTimeOffset.Now, RootTarget: card));
            ledger.RecordMutation(new PropertyMutationRecord(
                card, "Border#Card.Margin", nameof(Border.Margin), Border.MarginProperty,
                new Thickness(4), new Thickness(0), DateTimeOffset.Now, RootTarget: card,
                MutationKind: PropertyMutationKind.ClearValue, HadLocalValue: true));
            card.Classes.Add("elevated");
            ledger.RecordMutation(new PropertyMutationRecord(
                card, "Border#Card.Classes.elevated", "elevated", null,
                false, true, DateTimeOffset.Now, RootTarget: card,
                EntryKind: PropertyEntryKind.ClrProperty, MutationKind: PropertyMutationKind.StyleClassAdd));

            // Conflicting template item edits on line 7.
            ledger.RecordMutation(new PropertyMutationRecord(
                itemA, "Border.Padding", nameof(Border.Padding), Border.PaddingProperty,
                new Thickness(4), new Thickness(8), DateTimeOffset.Now, RootTarget: itemA));
            ledger.RecordMutation(new PropertyMutationRecord(
                itemB, "Border.Padding", nameof(Border.Padding), Border.PaddingProperty,
                new Thickness(4), new Thickness(16), DateTimeOffset.Now, RootTarget: itemB));

            var snippets = exportService.ExportXamlSnippets(ledger.Entries);
            var prompt = exportService.ExportAiPrompt(ledger.Entries, new ChangePromptOptions(UserNote: "Dark theme only."));

            Assert.Multiple(() =>
            {
                // XAML Snippet assertions.
                Assert.That(snippets, Does.Contain("Background=\"#1E293B\""));
                Assert.That(snippets, Does.Contain("Classes: +elevated"));
                Assert.That(snippets, Does.Contain("Classes=\"base elevated\""));
                Assert.That(snippets, Does.Contain("<!-- Clear/remove Margin -->"));
                Assert.That(snippets, Does.Contain("<Border.RenderTransform>"));
                Assert.That(snippets, Does.Contain("<RotateTransform Angle=\"30\" CenterX=\"12\"/>"));
                Assert.That(CountOccurrences(snippets, "<Border.RenderTransform>"), Is.EqualTo(1));

                // Neutral AI prompt assertions.
                Assert.That(prompt, Does.StartWith("The following temporary runtime UI changes were recorded in Avalonia DevTools during inspection:"));
                Assert.That(prompt, Does.Not.Contain("Apply the following"));
                Assert.That(prompt, Does.Contain("> Note: Dark theme only."));
                Assert.That(prompt, Does.Contain("Background=\"{DynamicResource CardBg}\""));
                Assert.That(prompt, Does.Contain("source currently uses `{DynamicResource CardBg}`"));
                Assert.That(prompt, Does.Contain("added `.elevated`"));
                Assert.That(prompt, Does.Contain("## Potential Conflicts"));
                Assert.That(prompt, Does.Contain("SampleItemViewModel"));
            });
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }

    private sealed class FakeSourceLocator(Func<object, SourceLocation?> locate) : ISourceLocator
    {
        public SourceLocation? Locate(object target) => locate(target);

        public SourceLocation? LocateResource(IResourceDictionary dictionary, object key) => null;
    }

    private sealed class SampleItemViewModel;
}
