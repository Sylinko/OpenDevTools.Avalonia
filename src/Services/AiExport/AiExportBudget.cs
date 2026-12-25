using OpenDevTools.Avalonia.Controls;

namespace OpenDevTools.Avalonia.Services.AiExport;

internal sealed record AiExportBudget(
    AiExportPreset Preset,
    int MaxCharacters,
    int MaxTokens,
    int MaxValueCharacters,
    int MaxBatchItems,
    int MaxSubtreeDepth,
    int MaxChildrenPerNode,
    int SourceContextLines,
    int MaxStackFrames,
    int MaxEventHops)
{
    public static AiExportBudget ForPreset(AiExportPreset preset, int? customMaxCharacters = null)
    {
        var baseBudget = preset switch
        {
            AiExportPreset.Compact => new AiExportBudget(
                AiExportPreset.Compact,
                MaxCharacters: 6_000,
                MaxTokens: 1_500,
                MaxValueCharacters: 120,
                MaxBatchItems: 30,
                MaxSubtreeDepth: 1,
                MaxChildrenPerNode: 6,
                SourceContextLines: 0,
                MaxStackFrames: 4,
                MaxEventHops: 12),
            AiExportPreset.Deep => new AiExportBudget(
                AiExportPreset.Deep,
                MaxCharacters: 48_000,
                MaxTokens: 12_000,
                MaxValueCharacters: 1_000,
                MaxBatchItems: 250,
                MaxSubtreeDepth: 4,
                MaxChildrenPerNode: 24,
                SourceContextLines: 12,
                MaxStackFrames: 25,
                MaxEventHops: 48),
            AiExportPreset.Full => new AiExportBudget(
                AiExportPreset.Full,
                MaxCharacters: 120_000,
                MaxTokens: 30_000,
                MaxValueCharacters: 2_000,
                MaxBatchItems: 1_000,
                MaxSubtreeDepth: 8,
                MaxChildrenPerNode: 50,
                SourceContextLines: 20,
                MaxStackFrames: 100,
                MaxEventHops: 120),
            _ => new AiExportBudget(
                AiExportPreset.Standard,
                MaxCharacters: 16_000,
                MaxTokens: 4_000,
                MaxValueCharacters: 300,
                MaxBatchItems: 80,
                MaxSubtreeDepth: 2,
                MaxChildrenPerNode: 12,
                SourceContextLines: 5,
                MaxStackFrames: 10,
                MaxEventHops: 24),
        };

        if (customMaxCharacters is not > 0)
        {
            return baseBudget;
        }

        var clampedChars = Math.Clamp(customMaxCharacters.Value, 1_000, 200_000);
        return baseBudget with
        {
            MaxCharacters = clampedChars,
            MaxTokens = Math.Max(250, clampedChars / 4),
        };
    }

    public static string GetPresetLabel(AiExportPreset preset) => preset switch
    {
        AiExportPreset.Compact => "Compact (~1.5K tok)",
        AiExportPreset.Standard => "Standard (~4K tok)",
        AiExportPreset.Deep => "Deep (~12K tok)",
        AiExportPreset.Full => "Full (~30K tok)",
        _ => "Standard (~4K tok)",
    };

    public static string GetRedactionLabel(AiRedactionMode mode) => mode switch
    {
        AiRedactionMode.Secrets => "Secrets (Default)",
        AiRedactionMode.Strict => "Strict (No User Text)",
        AiRedactionMode.Off => "Off",
        _ => "Secrets (Default)",
    };
}

internal sealed record AiExportCallOptions(
    AiExportPreset? Preset = null,
    AiRedactionMode? RedactionMode = null,
    bool? IncludeSourceContext = null);

internal sealed record AiExportSectionStat(
    string Title,
    int Characters,
    int EstimatedTokens,
    int OmittedItems);

internal sealed record AiExportResult(
    string Markdown,
    AiExportPreset Preset,
    AiRedactionMode RedactionMode,
    int CharCount,
    int EstimatedTokens,
    int BudgetCharacters,
    int BudgetTokens,
    bool WasTruncated,
    int OmittedItemCount,
    int RedactedCount,
    IReadOnlyList<AiExportSectionStat> Sections)
{
    public string FormatFeedbackLabel()
    {
        var tokenText = Humanizer.HumanizeNumber(EstimatedTokens);
        if (WasTruncated && OmittedItemCount > 0)
        {
            return $"Copied (~{tokenText} tok · {Humanizer.HumanizeNumber(OmittedItemCount)} omitted)";
        }

        return WasTruncated
            ? $"Copied (~{tokenText} tok · trimmed)"
            : $"Copied (~{tokenText} tok)";
    }

    public DevToolTipContent BuildFeedbackToolTip()
    {
        var detailLines = new List<string>(Sections.Count + 1);
        foreach (var section in Sections)
        {
            var omittedSuffix = section.OmittedItems > 0
                ? $" (+{Humanizer.HumanizeNumber(section.OmittedItems)} omitted)"
                : string.Empty;
            detailLines.Add($"{section.Title}: ~{Humanizer.HumanizeNumber(section.EstimatedTokens)} tok{omittedSuffix}");
        }

        if (WasTruncated)
        {
            detailLines.Add("Switch preset in dropdown for more detail.");
        }

        return new DevToolTipContent(
            Title: $"Copied for AI ({Preset})",
            Description: $"~{Humanizer.HumanizeNumber(EstimatedTokens)} / {Humanizer.HumanizeNumber(BudgetTokens)} tokens ({CharCount.ToString("N0", CultureInfo.InvariantCulture)} chars)",
            Tone: WasTruncated ? DevToolTipTone.Warn : DevToolTipTone.Accent,
            BadgeText: RedactionMode.ToString(),
            RoleText: RedactedCount > 0 ? $"{RedactedCount.ToString(CultureInfo.InvariantCulture)} redacted" : null,
            Detail: detailLines.Count > 0 ? string.Join('\n', detailLines) : null);
    }
}
