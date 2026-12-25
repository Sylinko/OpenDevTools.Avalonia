using OpenDevTools.Avalonia.Services.AiExport;

namespace OpenDevTools.Avalonia.Tests.Services.AiExport;

[TestFixture]
public class BudgetedMarkdownDocumentTests
{
    [Test]
    public void AllocateShares_DistributesFairlyAndRespectsDemand()
    {
        Assert.Multiple(() =>
        {
            Assert.That(BudgetedMarkdownDocument.AllocateShares([], 100), Is.Empty);
            Assert.That(BudgetedMarkdownDocument.AllocateShares([10, 20], 0), Is.EqualTo(new[] { 0, 0 }));

            var shares = BudgetedMarkdownDocument.AllocateShares([50, 500, 500], 350);
            Assert.That(shares[0], Is.EqualTo(50));
            Assert.That(shares[1], Is.EqualTo(150));
            Assert.That(shares[2], Is.EqualTo(150));
            Assert.That(shares.Sum(), Is.EqualTo(350));
        });
    }

    [Test]
    public void PresetBudgets_ScaleMonotonicallyAcrossAllFourTiers()
    {
        var compact = AiExportBudget.ForPreset(AiExportPreset.Compact);
        var standard = AiExportBudget.ForPreset(AiExportPreset.Standard);
        var deep = AiExportBudget.ForPreset(AiExportPreset.Deep);
        var full = AiExportBudget.ForPreset(AiExportPreset.Full);

        Assert.Multiple(() =>
        {
            Assert.That(compact.MaxCharacters, Is.EqualTo(6_000));
            Assert.That(standard.MaxCharacters, Is.EqualTo(16_000));
            Assert.That(deep.MaxCharacters, Is.EqualTo(48_000));
            Assert.That(full.MaxCharacters, Is.EqualTo(120_000));
            Assert.That(compact.MaxTokens, Is.LessThan(standard.MaxTokens));
            Assert.That(standard.MaxTokens, Is.LessThan(deep.MaxTokens));
            Assert.That(deep.MaxTokens, Is.LessThan(full.MaxTokens));
        });
    }

    [Test]
    public void Render_LocksP0BeforeP1AndP2AndUsesHeadTailOmission()
    {
        var doc = new BudgetedMarkdownDocument();
        var p0 = new AiMarkdownSection("Critical", AiMarkdownPriority.P0Required, isRequired: true);
        p0.Items.Add(new AiMarkdownItem("- Target: Button#Save", AiMarkdownPriority.P0Required, CanTruncate: false));

        var p1 = new AiMarkdownSection("Events", AiMarkdownPriority.P1HighSignal, maxItems: 4)
        {
            KeepHeadAndTailWhenTrimming = true,
        };
        for (var i = 0; i < 10; i++)
        {
            p1.Items.Add(new AiMarkdownItem($"- event-{i} {new string('x', 20)}"));
        }

        var p2 = new AiMarkdownSection("Background", AiMarkdownPriority.P2Context);
        for (var i = 0; i < 20; i++)
        {
            p2.Items.Add(new AiMarkdownItem($"- context-{i} {new string('z', 200)}", AiMarkdownPriority.P2Context));
        }

        doc.AddSection(p0);
        doc.AddSection(p1);
        doc.AddSection(p2);

        var budget = AiExportBudget.ForPreset(AiExportPreset.Compact, customMaxCharacters: 1_200);
        var redactor = new SensitiveDataRedactor(AiRedactionMode.Secrets);
        var result = doc.Render("Test Export", "UnitScope", "Dark", budget, redactor);

        Assert.Multiple(() =>
        {
            Assert.That(result.Markdown, Does.StartWith("# Test Export"));
            Assert.That(result.Markdown, Does.Contain("Target: Button#Save"));
            Assert.That(result.Markdown, Does.Contain("event-0"));
            Assert.That(result.Markdown, Does.Contain("event-9"));
            Assert.That(result.Markdown, Does.Contain("items omitted to fit"));
            Assert.That(result.WasTruncated, Is.True);
            Assert.That(result.OmittedItemCount, Is.GreaterThan(0));
            Assert.That(result.FormatFeedbackLabel(), Does.Contain("omitted"));
        });
    }
}
