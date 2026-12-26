using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Data;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.AiExport;
using OpenDevTools.Avalonia.Services.Changes;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

namespace OpenDevTools.Avalonia.Tests.Services.AiExport;

[TestFixture]
public class AiExportRedactionHardeningTests
{
    private sealed class SecretViewModel
    {
        [PasswordPropertyText(true)]
        public string PinCode { get; set; } = "948271";
    }

    private sealed class ControlWithSensitiveClrMember : Border
    {
        public static readonly StyledProperty<string?> SecretCodeProperty =
            AvaloniaProperty.Register<ControlWithSensitiveClrMember, string?>(nameof(SecretCode));

        [PasswordPropertyText(true)]
        public string? SecretCode
        {
            get => GetValue(SecretCodeProperty);
            set => SetValue(SecretCodeProperty, value);
        }
    }

    [Test]
    public void Redactor_ScrubsJsonQuotedAndShortSecrets_WhileSkippingBooleanAndNullLiterals()
    {
        var redactor = new SensitiveDataRedactor(AiRedactionMode.Secrets);
        var json = """{"password": "mySec9", "apiKey": "tok123", "token": null, "secret": false, "passwd": true, "title": "hello"}""";

        var result = redactor.RedactFreeText(json);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.Not.Contain("mySec9"));
            Assert.That(result, Does.Not.Contain("tok123"));
            Assert.That(result, Does.Contain("<redacted:password#1 "));
            Assert.That(result, Does.Contain("<redacted:secret#1 "));
            Assert.That(result, Does.Contain("\"token\": null"));
            Assert.That(result, Does.Contain("\"secret\": false"));
            Assert.That(result, Does.Contain("\"passwd\": true"));
            Assert.That(result, Does.Contain("\"title\": \"hello\""));
        }
    }

    [Test]
    public void ExportPropertyProvenance_RedactsPasswordTextBoxEffectiveBindingAndPrecedenceValues()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            const string secretPin = "948271";
            var vm = new SecretViewModel { PinCode = secretPin };
            var passwordBox = new TextBox
            {
                Name = "PinBox",
                PasswordChar = '•',
                DataContext = vm,
            };
            passwordBox.Bind(TextBox.TextProperty, new ReflectionBinding(nameof(SecretViewModel.PinCode)));

            var window = new Window { Width = 300, Height = 120, Content = passwordBox };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });
                using var explorer = new PropertiesExplorerViewModel(
                    passwordBox,
                    "TextBox#PinBox",
                    DefaultPropertyEditorRegistry.Create(),
                    session.ChangeLedger,
                    [],
                    () => false);

                var pane = explorer.CurrentFrame;
                Assert.That(pane, Is.Not.Null);
                if (pane is null)
                {
                    return;
                }

                var textEntry = pane.VisibleEntries.First(e => ReferenceEquals(e.AvaloniaProperty, TextBox.TextProperty));
                var provenance = AvaloniaInternals.GetPropertyValueProvenance(
                    passwordBox,
                    TextBox.TextProperty,
                    session.SourceLocator,
                    session.SourceSnippetReader);

                var exported = session.AiExportService.ExportPropertyProvenance(textEntry, provenance);

                var presenter = passwordBox.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault();
                var presenterSnapshot = presenter is not null
                    ? session.AiExportService.ExportElementSnapshot(presenter, includeLayoutAndStyles: true, includeSubtree: false)
                    : null;

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(exported.Markdown, Does.Not.Contain(secretPin));
                    Assert.That(exported.Markdown, Does.Contain("<redacted:password#"));
                    Assert.That(exported.RedactedCount, Is.GreaterThan(0));
                    if (presenterSnapshot is not null)
                    {
                        Assert.That(presenterSnapshot.Markdown, Does.Not.Contain(secretPin));
                    }
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void ExportElementSnapshot_AndChangesPrompt_RedactSensitiveMemberAndPasswordTextChanges()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var app = Application.Current;
            Assert.That(app, Is.Not.Null);
            if (app is null)
            {
                return;
            }

            const string oldPass = "OldPass99";
            const string newPass = "NewPass88";
            const string memberSecret = "MemberPin42";

            var passwordBox = new TextBox
            {
                Name = "LoginPassword",
                PasswordChar = '•',
                Text = newPass,
            };
            var customControl = new ControlWithSensitiveClrMember
            {
                Name = "Vault",
                SecretCode = memberSecret,
            };
            var window = new Window
            {
                Width = 300,
                Height = 200,
                Content = new StackPanel { Children = { passwordBox, customControl } },
            };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                using var session = new DevToolsSession(app, new DevToolsOptions { PersistSettings = false });

                session.ChangeLedger.RecordMutation(new PropertyMutationRecord(
                    passwordBox,
                    "TextBox#LoginPassword.Text",
                    nameof(TextBox.Text),
                    TextBox.TextProperty,
                    oldPass,
                    newPass,
                    DateTimeOffset.Now,
                    RootTarget: passwordBox));

                var customSnapshot = session.AiExportService.ExportElementSnapshot(customControl, includeLayoutAndStyles: true, includeSubtree: false);
                var issueBundle = session.AiExportService.ExportIssueBundle(passwordBox);
                var changesPrompt = session.AiExportService.ExportChangesPrompt(session.ChangeLedger.Entries, new ChangePromptOptions());

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(customSnapshot.Markdown, Does.Not.Contain(memberSecret));
                    Assert.That(issueBundle.Markdown, Does.Not.Contain(oldPass));
                    Assert.That(issueBundle.Markdown, Does.Not.Contain(newPass));
                    Assert.That(changesPrompt.Markdown, Does.Not.Contain(oldPass));
                    Assert.That(changesPrompt.Markdown, Does.Not.Contain(newPass));
                    Assert.That(changesPrompt.Markdown, Does.Contain("<redacted:password#"));
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public void BudgetedMarkdownDocument_EnforcesTightBudget_AndBalancesTruncatedCodeFences()
    {
        var doc = new BudgetedMarkdownDocument();
        var section = new AiMarkdownSection("Dense", AiMarkdownPriority.P1HighSignal);
        for (var i = 0; i < 80; i++)
        {
            section.Items.Add(new AiMarkdownItem($"- item-{i:00} {new string('a', 60)}"));
        }

        var codeSection = new AiMarkdownSection("Snippet", AiMarkdownPriority.P0Required, isRequired: true);
        var longCodeBlock = MarkdownFence.CodeBlock(
            string.Join('\n', Enumerable.Range(1, 30).Select(i => $"<Border Name=\"Item{i}\" Padding=\"8\" />")),
            "xml");
        codeSection.Items.Add(new AiMarkdownItem(longCodeBlock, AiMarkdownPriority.P0Required, CanTruncate: true));

        doc.AddSection(codeSection);
        doc.AddSection(section);

        var budget = AiExportBudget.ForPreset(AiExportPreset.Compact, customMaxCharacters: 1_000);
        var redactor = new SensitiveDataRedactor(AiRedactionMode.Secrets);
        var result = doc.Render("Tight Test", "Scope", "Dark", budget, redactor);

        var fenceLineCount = result.Markdown
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n')
            .Count(static line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));

        var directTruncatedFence = BudgetedMarkdownDocument.TruncatePreservingCodeFences(longCodeBlock, 90);
        var directFenceCount = directTruncatedFence
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n')
            .Count(static line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Markdown.Length, Is.LessThanOrEqualTo(budget.MaxCharacters + 250));
            Assert.That(result.OmittedItemCount, Is.GreaterThan(0));
            Assert.That(fenceLineCount % 2, Is.EqualTo(0));
            Assert.That(directTruncatedFence.Length, Is.LessThanOrEqualTo(90));
            Assert.That(directFenceCount % 2, Is.EqualTo(0));
        }
    }
}
