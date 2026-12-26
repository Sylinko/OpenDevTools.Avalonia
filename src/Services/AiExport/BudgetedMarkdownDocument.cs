using System.Text;

namespace OpenDevTools.Avalonia.Services.AiExport;

internal enum AiMarkdownPriority
{
    P0Required = 0,
    P1HighSignal = 1,
    P2Context = 2,
}

internal sealed record AiMarkdownItem(
    string Text,
    AiMarkdownPriority Priority = AiMarkdownPriority.P1HighSignal,
    bool CanTruncate = true);

internal sealed class AiMarkdownSection(
    string title,
    AiMarkdownPriority priority,
    bool isRequired = false,
    int maxItems = int.MaxValue)
{
    public string Title { get; } = title;

    public AiMarkdownPriority Priority { get; } = priority;

    public bool IsRequired { get; } = isRequired;

    public int MaxItems { get; } = Math.Max(1, maxItems);

    public List<AiMarkdownItem> Items { get; } = [];

    public string? EmptyPlaceholder { get; set; }

    public int PreOmittedCount { get; set; }

    public bool KeepHeadAndTailWhenTrimming { get; set; }

    public bool IsEmpty => Items.Count == 0 && PreOmittedCount == 0;
}

/// <summary>
/// Two-stage skeleton-first, max-min fair water-filling Markdown builder for bounded AI exports.
/// </summary>
internal sealed class BudgetedMarkdownDocument
{
    private readonly List<AiMarkdownSection> _sections = [];

    public void AddSection(AiMarkdownSection section)
    {
        _sections.Add(section);
    }

    public AiExportResult Render(
        string documentTitle,
        string? scopeDescription,
        string? themeName,
        AiExportBudget budget,
        SensitiveDataRedactor redactor)
    {
        var activeSections = new List<AiMarkdownSection>(_sections.Count);
        foreach (var section in _sections)
        {
            if (!section.IsEmpty || !string.IsNullOrEmpty(section.EmptyPlaceholder))
            {
                activeSections.Add(section);
            }
        }

        // Reserve header envelope (~190 chars max) before allocating section shares.
        const int reservedHeaderChars = 220;
        var sectionBudget = Math.Max(200, budget.MaxCharacters - reservedHeaderChars);

        // Compute upper-bound demand per section (heading + items capped by MaxItems).
        var sectionHeadings = new string[activeSections.Count];
        var sectionDemands = new int[activeSections.Count];
        for (var i = 0; i < activeSections.Count; i++)
        {
            var sec = activeSections[i];
            sectionHeadings[i] = $"## {sec.Title}";
            sectionDemands[i] = EstimateSectionDemand(sec, sectionHeadings[i].Length);
        }

        var allocations = AllocateByPriorityAndFairness(activeSections, sectionDemands, sectionBudget);
        var sectionBodies = new List<string>(activeSections.Count);
        var sectionStats = new List<AiExportSectionStat>(activeSections.Count);
        var totalOmitted = 0;
        var wasTruncated = false;

        for (var i = 0; i < activeSections.Count; i++)
        {
            var sec = activeSections[i];
            var allocated = allocations[i];
            if (allocated <= 0 && !sec.IsRequired)
            {
                var skipped = sec.Items.Count + sec.PreOmittedCount;
                if (skipped > 0)
                {
                    totalOmitted += skipped;
                    wasTruncated = true;
                }

                continue;
            }

            var effectiveBudget = sec.IsRequired ? Math.Max(allocated, sectionHeadings[i].Length + 24) : allocated;
            var rendered = RenderSection(sec, sectionHeadings[i], effectiveBudget, budget, out var omittedInSection, out var sectionTrimmed);
            sectionBodies.Add(rendered);
            totalOmitted += omittedInSection;
            wasTruncated |= sectionTrimmed || omittedInSection > 0;
            sectionStats.Add(new AiExportSectionStat(
                sec.Title,
                rendered.Length,
                AiTokenEstimator.EstimateTokens(rendered),
                omittedInSection));
        }

        var bodyText = string.Join("\n\n", sectionBodies);
        var preliminaryHeader = BuildHeader(
            documentTitle,
            budget,
            redactor.Mode,
            redactor.RedactedCount,
            scopeDescription,
            themeName,
            AiTokenEstimator.EstimateTokens(bodyText) + 40);
        var markdown = string.IsNullOrEmpty(bodyText) ? preliminaryHeader : $"{preliminaryHeader}\n\n{bodyText}";
        var finalTokens = AiTokenEstimator.EstimateTokens(markdown);
        var finalHeader = BuildHeader(
            documentTitle,
            budget,
            redactor.Mode,
            redactor.RedactedCount,
            scopeDescription,
            themeName,
            finalTokens);
        markdown = string.IsNullOrEmpty(bodyText) ? finalHeader : $"{finalHeader}\n\n{bodyText}";
        finalTokens = AiTokenEstimator.EstimateTokens(markdown);

        return new AiExportResult(
            markdown,
            budget.Preset,
            redactor.Mode,
            markdown.Length,
            finalTokens,
            budget.MaxCharacters,
            budget.MaxTokens,
            wasTruncated || markdown.Length > budget.MaxCharacters,
            totalOmitted,
            redactor.RedactedCount,
            sectionStats);
    }

    internal static int[] AllocateShares(int[] demands, int budget)
    {
        var shares = new int[demands.Length];
        if (budget <= 0 || demands.Length == 0)
        {
            return shares;
        }

        var pending = new List<int>(demands.Length);
        for (var i = 0; i < demands.Length; i++)
        {
            if (demands[i] > 0)
            {
                pending.Add(i);
            }
        }

        while (budget > 0 && pending.Count > 0)
        {
            var quantum = Math.Max(1, budget / pending.Count);
            foreach (var index in pending)
            {
                var remainingDemand = demands[index] - shares[index];
                var granted = Math.Min(budget, Math.Min(quantum, remainingDemand));
                shares[index] += granted;
                budget -= granted;
                if (budget == 0)
                {
                    break;
                }
            }

            pending.RemoveAll(index => shares[index] >= demands[index]);
        }

        return shares;
    }

    private static int[] AllocateByPriorityAndFairness(
        IReadOnlyList<AiMarkdownSection> sections,
        int[] demands,
        int totalBudget)
    {
        var allocations = new int[sections.Count];
        var remaining = totalBudget;

        // Pass 1: lock P0 / required sections first (fairly among themselves if tight).
        var requiredIndices = new List<int>();
        for (var i = 0; i < sections.Count; i++)
        {
            if (sections[i].IsRequired || sections[i].Priority == AiMarkdownPriority.P0Required)
            {
                requiredIndices.Add(i);
            }
        }

        remaining = AllocateTier(requiredIndices, demands, allocations, remaining);

        // Pass 2: high-signal P1 sections.
        var p1Indices = new List<int>();
        for (var i = 0; i < sections.Count; i++)
        {
            if (!sections[i].IsRequired && sections[i].Priority == AiMarkdownPriority.P1HighSignal)
            {
                p1Indices.Add(i);
            }
        }

        remaining = AllocateTier(p1Indices, demands, allocations, remaining);

        // Pass 3: supplemental P2 context sections.
        var p2Indices = new List<int>();
        for (var i = 0; i < sections.Count; i++)
        {
            if (!sections[i].IsRequired && sections[i].Priority == AiMarkdownPriority.P2Context)
            {
                p2Indices.Add(i);
            }
        }

        AllocateTier(p2Indices, demands, allocations, remaining);
        return allocations;
    }

    private static int AllocateTier(
        List<int> indices,
        int[] demands,
        int[] allocations,
        int remainingBudget)
    {
        if (indices.Count == 0 || remainingBudget <= 0)
        {
            return remainingBudget;
        }

        var tierDemands = new int[indices.Count];
        for (var i = 0; i < indices.Count; i++)
        {
            tierDemands[i] = demands[indices[i]];
        }

        var shares = AllocateShares(tierDemands, remainingBudget);
        var spent = 0;
        for (var i = 0; i < indices.Count; i++)
        {
            allocations[indices[i]] = shares[i];
            spent += shares[i];
        }

        return Math.Max(0, remainingBudget - spent);
    }

    private static int EstimateSectionDemand(AiMarkdownSection section, int headingLength)
    {
        if (section.Items.Count == 0)
        {
            return headingLength + 2 + (section.EmptyPlaceholder?.Length ?? 0) + (section.PreOmittedCount > 0 ? 72 : 0);
        }

        var total = headingLength + 2;
        var count = Math.Min(section.Items.Count, section.MaxItems);
        for (var i = 0; i < count; i++)
        {
            total += section.Items[i].Text.Length + 1;
        }

        if (section.Items.Count > count || section.PreOmittedCount > 0)
        {
            total += 80;
        }

        return total;
    }

    private static string RenderSection(
        AiMarkdownSection section,
        string heading,
        int charBudget,
        AiExportBudget budget,
        out int omittedCount,
        out bool wasTrimmed)
    {
        omittedCount = section.PreOmittedCount;
        wasTrimmed = section.PreOmittedCount > 0;

        var sb = new StringBuilder();
        sb.Append(heading);

        if (section.Items.Count == 0)
        {
            if (!string.IsNullOrEmpty(section.EmptyPlaceholder))
            {
                sb.Append('\n');
                sb.Append(section.EmptyPlaceholder);
            }

            if (section.PreOmittedCount > 0)
            {
                sb.Append('\n');
                sb.Append(BuildOmittedFooter(section.PreOmittedCount, budget));
            }

            return sb.ToString();
        }

        // First cap by MaxItems using priority ordering (and Head+Tail for P2 overflows).
        var selectedIndices = SelectItemIndices(section, out var droppedByMaxItems);
        omittedCount += droppedByMaxItems;
        wasTrimmed |= droppedByMaxItems > 0;

        var demands = new int[selectedIndices.Count];
        var totalItemDemand = 0;
        for (var i = 0; i < selectedIndices.Count; i++)
        {
            var demand = section.Items[selectedIndices[i]].Text.Length + 1;
            demands[i] = demand;
            totalItemDemand += demand;
        }

        var availableBeforeFooter = Math.Max(0, charBudget - heading.Length - 2);
        var mayOmitMore = omittedCount > 0 || totalItemDemand > availableBeforeFooter;
        var footerReserve = mayOmitMore ? 80 : 0;
        var itemBudget = Math.Max(0, availableBeforeFooter - footerReserve);
        var shares = AllocateShares(demands, itemBudget);
        var remainingChars = itemBudget;
        var insertedOmissionGap = false;
        var previousIndex = -1;

        for (var i = 0; i < selectedIndices.Count; i++)
        {
            var idx = selectedIndices[i];
            var item = section.Items[idx];
            var text = item.Text;

            if (item.CanTruncate)
            {
                if (remainingChars < 16)
                {
                    omittedCount++;
                    wasTrimmed = true;
                    continue;
                }

                var targetLen = Math.Min(remainingChars - 1, Math.Max(16, shares[i] - 1));
                if (text.Length > targetLen)
                {
                    text = TruncatePreservingCodeFences(text, targetLen);
                    wasTrimmed = true;
                }
            }

            if (section.KeepHeadAndTailWhenTrimming && previousIndex >= 0 && idx > previousIndex + 1 && !insertedOmissionGap && omittedCount > 0)
            {
                sb.Append('\n');
                sb.Append(BuildOmittedFooter(omittedCount, budget));
                insertedOmissionGap = true;
            }

            sb.Append('\n');
            sb.Append(text);
            remainingChars = Math.Max(0, remainingChars - (text.Length + 1));
            previousIndex = idx;
        }

        if (omittedCount > 0 && !insertedOmissionGap)
        {
            sb.Append('\n');
            sb.Append(BuildOmittedFooter(omittedCount, budget));
        }

        return sb.ToString();
    }

    internal static string TruncatePreservingCodeFences(string text, int maxCharacters)
    {
        if (maxCharacters <= 0)
        {
            return string.Empty;
        }

        if (text.Length <= maxCharacters)
        {
            return text;
        }

        if (!text.Contains("```", StringComparison.Ordinal))
        {
            return MarkdownFence.TruncateWithMarker(text, maxCharacters);
        }

        var truncated = MarkdownFence.TruncateWithMarker(text, maxCharacters);
        if (!TryFindOpenCodeFence(truncated, out var openIndent, out var openFenceLength))
        {
            return truncated;
        }

        var closingFence = $"\n{openIndent}{new string('`', openFenceLength)}";
        var bodyBudget = maxCharacters - closingFence.Length;
        if (bodyBudget < 12)
        {
            var firstFence = text.IndexOf("```", StringComparison.Ordinal);
            return firstFence > 0
                ? MarkdownFence.TruncateWithMarker(text[..firstFence].TrimEnd(), maxCharacters)
                : MarkdownFence.TruncateWithMarker("code omitted", maxCharacters);
        }

        var body = MarkdownFence.TruncateWithMarker(text, bodyBudget);
        if (TryFindOpenCodeFence(body, out var bodyIndent, out var bodyFenceLength))
        {
            var matchedClosing = $"\n{bodyIndent}{new string('`', bodyFenceLength)}";
            if (body.Length + matchedClosing.Length <= maxCharacters)
            {
                return string.Concat(body, matchedClosing);
            }

            body = MarkdownFence.TruncateWithMarker(text, Math.Max(1, maxCharacters - matchedClosing.Length));
            return TryFindOpenCodeFence(body, out _, out _)
                ? string.Concat(body, matchedClosing)
                : body;
        }

        return body;
    }

    private static bool TryFindOpenCodeFence(string markdown, out string openIndent, out int openFenceLength)
    {
        openIndent = string.Empty;
        openFenceLength = 0;

        var isOpen = false;
        var span = markdown.AsSpan();
        var lineStart = 0;

        while (lineStart <= span.Length)
        {
            var relativeEnd = span[lineStart..].IndexOf('\n');
            var lineEnd = relativeEnd >= 0 ? lineStart + relativeEnd : span.Length;
            var line = span[lineStart..lineEnd];
            if (line.Length > 0 && line[^1] == '\r')
            {
                line = line[..^1];
            }

            var indentEnd = 0;
            while (indentEnd < line.Length && line[indentEnd] is ' ' or '\t')
            {
                indentEnd++;
            }

            var content = line[indentEnd..];
            var tickCount = 0;
            while (tickCount < content.Length && content[tickCount] == '`')
            {
                tickCount++;
            }

            if (tickCount >= 3)
            {
                var rest = content[tickCount..];
                if (!isOpen)
                {
                    if (!rest.Contains('`'))
                    {
                        isOpen = true;
                        openIndent = line[..indentEnd].ToString();
                        openFenceLength = tickCount;
                    }
                }
                else if (tickCount >= openFenceLength && rest.Trim().IsEmpty)
                {
                    isOpen = false;
                    openIndent = string.Empty;
                    openFenceLength = 0;
                }
            }

            if (relativeEnd < 0)
            {
                break;
            }

            lineStart = lineEnd + 1;
        }

        return isOpen;
    }

    private static List<int> SelectItemIndices(AiMarkdownSection section, out int omitted)
    {
        var count = section.Items.Count;
        if (count <= section.MaxItems)
        {
            omitted = 0;
            var all = new List<int>(count);
            for (var i = 0; i < count; i++)
            {
                all.Add(i);
            }

            return all;
        }

        var picked = new HashSet<int>();
        // Keep P0, then P1, then P2.
        foreach (var tier in new[] { AiMarkdownPriority.P0Required, AiMarkdownPriority.P1HighSignal, AiMarkdownPriority.P2Context })
        {
            var candidates = new List<int>();
            for (var i = 0; i < count; i++)
            {
                if (section.Items[i].Priority == tier && !picked.Contains(i))
                {
                    candidates.Add(i);
                }
            }

            var room = section.MaxItems - picked.Count;
            if (room <= 0)
            {
                break;
            }

            if (candidates.Count <= room)
            {
                foreach (var c in candidates)
                {
                    picked.Add(c);
                }
            }
            else if (section.KeepHeadAndTailWhenTrimming && room >= 2)
            {
                var headCount = room / 2;
                var tailCount = room - headCount;
                for (var h = 0; h < headCount; h++)
                {
                    picked.Add(candidates[h]);
                }

                for (var t = candidates.Count - tailCount; t < candidates.Count; t++)
                {
                    picked.Add(candidates[t]);
                }
            }
            else
            {
                for (var k = 0; k < room; k++)
                {
                    picked.Add(candidates[k]);
                }
            }
        }

        var ordered = picked.OrderBy(static i => i).ToList();
        omitted = count - ordered.Count;
        return ordered;
    }

    private static string BuildOmittedFooter(int omittedCount, AiExportBudget budget)
    {
        return $"_... (+{Humanizer.HumanizeNumber(omittedCount)} items omitted to fit {Humanizer.HumanizeNumber(budget.MaxCharacters)}-char {budget.Preset} budget)_";
    }

    private static string BuildHeader(
        string documentTitle,
        AiExportBudget budget,
        AiRedactionMode redactionMode,
        int redactedCount,
        string? scopeDescription,
        string? themeName,
        int estimatedTokens)
    {
        var meta = new List<string>(5)
        {
            $"Preset: {budget.Preset} (~{Humanizer.HumanizeNumber(estimatedTokens)} / {Humanizer.HumanizeNumber(budget.MaxTokens)} tok)",
            redactedCount > 0
                ? $"Redaction: {redactionMode} ({redactedCount.ToString(CultureInfo.InvariantCulture)} redacted)"
                : $"Redaction: {redactionMode}",
        };

        if (!string.IsNullOrWhiteSpace(scopeDescription))
        {
            meta.Add($"Scope: {scopeDescription.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(themeName))
        {
            meta.Add($"Theme: {themeName}");
        }

        meta.Add("Avalonia 12");
        return $"# {documentTitle}\n> {string.Join(" | ", meta)}";
    }
}
