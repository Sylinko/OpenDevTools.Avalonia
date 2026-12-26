using System.Text;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;
using OpenDevTools.Avalonia.Services.Changes;
using OpenDevTools.Avalonia.Services.Console;
using OpenDevTools.Avalonia.Services.Events;

namespace OpenDevTools.Avalonia.Services.AiExport;

/// <summary>
/// Centralized budgeted, redacted Markdown exporter for all OpenDevTools diagnostic views.
/// </summary>
internal sealed class AiExportService(DevToolsSession session)
{
    private readonly DevToolsSession _session = session ?? throw new ArgumentNullException(nameof(session));

    public AiExportResult ExportIssueBundle(
        object target,
        string? screenshotPath = null,
        AiExportCallOptions? overrides = null)
    {
        var (budget, redactor, includeSource) = ResolveConfig(overrides);
        var doc = new BudgetedMarkdownDocument();

        if (!string.IsNullOrWhiteSpace(screenshotPath))
        {
            var shotSection = new AiMarkdownSection("Screenshot", AiMarkdownPriority.P0Required, isRequired: true);
            shotSection.Items.Add(new AiMarkdownItem($"- **PNG Path**: {MarkdownFence.InlineCode(screenshotPath)}", AiMarkdownPriority.P0Required, CanTruncate: false));
            doc.AddSection(shotSection);
        }

        doc.AddSection(ElementTreeCollector.BuildTargetAndSourceSection(
            target,
            _session.SourceLocator,
            _session.SourceSnippetReader,
            budget,
            redactor,
            includeSource));

        if (target is Visual visual)
        {
            doc.AddSection(LayoutDiagnosticCollector.BuildLayoutSection(visual));
        }

        if (target is AvaloniaObject ao)
        {
            doc.AddSection(PropertiesProvenanceCollector.BuildKeyPropertiesSection(
                ao,
                _session.ChangeLedger,
                _session.SourceLocator,
                _session.SourceSnippetReader,
                budget,
                redactor));
        }

        if (target is StyledElement styled)
        {
            doc.AddSection(StylesAndResourcesCollector.BuildActiveStylesSection(
                styled,
                _session.SourceLocator,
                budget,
                redactor));
        }

        // Include recent console warnings/errors (and fatal) with prioritized user stack frames.
        var recentLogs = new List<DevToolsLogRecord>();
        _session.LogCollector.CopySnapshot(recentLogs, out _);
        var warnOrHigher = new List<DevToolsLogRecord>();
        for (var i = 0; i < recentLogs.Count; i++)
        {
            if (recentLogs[i].Level >= DevToolsLogLevel.Warning)
            {
                warnOrHigher.Add(recentLogs[i]);
            }
        }

        if (warnOrHigher.Count > 0)
        {
            doc.AddSection(BuildConsoleSection(
                warnOrHigher,
                budget,
                redactor,
                title: "Recent Console Warnings & Errors",
                maxItemsOverride: Math.Min(budget.MaxBatchItems, 12)));
        }

        // Include pending runtime changes.
        if (_session.ChangeLedger.Entries.Count > 0)
        {
            var changesPrompt = _session.ChangeExportService.ExportAiPrompt(
                _session.ChangeLedger.Entries,
                new ChangePromptOptions(IncludeTreePath: true, IncludeSourceSnippet: includeSource, IncludeOriginDetails: true),
                redactor);
            var changeSection = new AiMarkdownSection("Pending Runtime Changes", AiMarkdownPriority.P1HighSignal);
            changeSection.Items.Add(new AiMarkdownItem(
                redactor.RedactFreeText(changesPrompt)));
            doc.AddSection(changeSection);
        }

        return doc.Render(
            "OpenDevTools Issue Bundle",
            scopeDescription: ElementTreeCollector.FormatElementSelector(target),
            themeName: GetThemeName(target),
            budget,
            redactor);
    }

    public AiExportResult ExportElementSnapshot(
        object target,
        bool includeLayoutAndStyles = true,
        bool includeSubtree = true,
        AiExportCallOptions? overrides = null)
    {
        var (budget, redactor, includeSource) = ResolveConfig(overrides);
        var doc = new BudgetedMarkdownDocument();

        doc.AddSection(ElementTreeCollector.BuildTargetAndSourceSection(
            target,
            _session.SourceLocator,
            _session.SourceSnippetReader,
            budget,
            redactor,
            includeSource));

        if (includeLayoutAndStyles && target is Visual visual)
        {
            doc.AddSection(LayoutDiagnosticCollector.BuildLayoutSection(visual));
        }

        if (includeLayoutAndStyles && target is AvaloniaObject ao)
        {
            doc.AddSection(PropertiesProvenanceCollector.BuildKeyPropertiesSection(
                ao,
                _session.ChangeLedger,
                _session.SourceLocator,
                _session.SourceSnippetReader,
                budget,
                redactor));
        }

        if (includeLayoutAndStyles && target is StyledElement styled)
        {
            doc.AddSection(StylesAndResourcesCollector.BuildActiveStylesSection(
                styled,
                _session.SourceLocator,
                budget,
                redactor));
        }

        if (includeSubtree)
        {
            doc.AddSection(ElementTreeCollector.BuildSubtreeSection(
                target,
                _session.SourceLocator,
                budget,
                redactor));
        }

        var title = includeSubtree && !includeLayoutAndStyles
            ? "OpenDevTools Subtree Summary"
            : "OpenDevTools Element Snapshot";
        return doc.Render(title, ElementTreeCollector.FormatElementSelector(target), GetThemeName(target), budget, redactor);
    }

    public AiExportResult ExportBindingErrors(object target, AiExportCallOptions? overrides = null)
    {
        var (budget, redactor, includeSource) = ResolveConfig(overrides);
        var doc = new BudgetedMarkdownDocument();
        doc.AddSection(ElementTreeCollector.BuildTargetAndSourceSection(
            target,
            _session.SourceLocator,
            _session.SourceSnippetReader,
            budget,
            redactor,
            includeSource));

        if (target is AvaloniaObject ao)
        {
            doc.AddSection(PropertiesProvenanceCollector.BuildKeyPropertiesSection(
                ao,
                _session.ChangeLedger,
                _session.SourceLocator,
                _session.SourceSnippetReader,
                budget,
                redactor,
                bindingErrorsOnly: true));
        }

        return doc.Render("OpenDevTools Binding Errors", ElementTreeCollector.FormatElementSelector(target), GetThemeName(target), budget, redactor);
    }

    public AiExportResult ExportLayout(Visual target, AiExportCallOptions? overrides = null)
    {
        var (budget, redactor, includeSource) = ResolveConfig(overrides);
        var doc = new BudgetedMarkdownDocument();
        doc.AddSection(ElementTreeCollector.BuildTargetAndSourceSection(
            target,
            _session.SourceLocator,
            _session.SourceSnippetReader,
            budget,
            redactor,
            includeSource));
        doc.AddSection(LayoutDiagnosticCollector.BuildLayoutSection(target));
        return doc.Render("OpenDevTools Layout Report", ElementTreeCollector.FormatElementSelector(target), GetThemeName(target), budget, redactor);
    }

    public AiExportResult ExportStyles(StyledElement target, AiExportCallOptions? overrides = null)
    {
        var (budget, redactor, includeSource) = ResolveConfig(overrides);
        var doc = new BudgetedMarkdownDocument();
        doc.AddSection(ElementTreeCollector.BuildTargetAndSourceSection(
            target,
            _session.SourceLocator,
            _session.SourceSnippetReader,
            budget,
            redactor,
            includeSource));
        doc.AddSection(StylesAndResourcesCollector.BuildActiveStylesSection(target, _session.SourceLocator, budget, redactor));
        return doc.Render("OpenDevTools Styles Report", ElementTreeCollector.FormatElementSelector(target), GetThemeName(target), budget, redactor);
    }

    public AiExportResult ExportResources(
        ScopedResourcesSnapshot snapshot,
        string scopeDescription,
        AiExportCallOptions? overrides = null)
    {
        var (budget, redactor, _) = ResolveConfig(overrides);
        var doc = new BudgetedMarkdownDocument();
        doc.AddSection(StylesAndResourcesCollector.BuildResourcesSection(snapshot, budget, redactor));
        return doc.Render(
            "OpenDevTools Scoped Resources",
            scopeDescription,
            snapshot.EffectiveThemeVariant.ToString(),
            budget,
            redactor);
    }

    public AiExportResult ExportPropertyProvenance(
        PropertyEntry entry,
        PropertyValueProvenance provenance,
        AiExportCallOptions? overrides = null)
    {
        var (budget, redactor, _) = ResolveConfig(overrides);
        var doc = new BudgetedMarkdownDocument();
        doc.AddSection(PropertiesProvenanceCollector.BuildSingleProvenanceSection(entry, provenance, redactor, budget));
        return doc.Render(
            "OpenDevTools Property Provenance",
            entry.Name,
            GetThemeName(entry.Owner),
            budget,
            redactor);
    }

    public AiExportResult ExportConsoleLogs(
        IReadOnlyList<DevToolsLogRecord> records,
        string scopeDescription,
        bool errorsAndWarningsOnly = false,
        AiExportCallOptions? overrides = null)
    {
        var (budget, redactor, _) = ResolveConfig(overrides);
        IReadOnlyList<DevToolsLogRecord> filtered = records;
        if (errorsAndWarningsOnly)
        {
            var onlyWarnOrError = new List<DevToolsLogRecord>();
            for (var i = 0; i < records.Count; i++)
            {
                if (records[i].Level >= DevToolsLogLevel.Warning)
                {
                    onlyWarnOrError.Add(records[i]);
                }
            }

            filtered = onlyWarnOrError;
        }

        var doc = new BudgetedMarkdownDocument();
        doc.AddSection(BuildConsoleSection(filtered, budget, redactor, title: "Console Logs"));
        var scope = errorsAndWarningsOnly ? $"{scopeDescription}; Warning/Error/Fatal only" : scopeDescription;
        return doc.Render("Avalonia Console Logs", scope, GetCurrentDevToolsThemeName(), budget, redactor);
    }

    public AiExportResult ExportEventTrace(
        IReadOnlyList<RecordedEventEntry> entries,
        string scopeDescription,
        AiExportCallOptions? overrides = null)
    {
        var (budget, redactor, _) = ResolveConfig(overrides);
        var doc = new BudgetedMarkdownDocument();
        var section = new AiMarkdownSection("Routed Event Trace", AiMarkdownPriority.P1HighSignal, isRequired: true, maxItems: budget.MaxBatchItems)
        {
            EmptyPlaceholder = "_No events recorded._",
            KeepHeadAndTailWhenTrimming = true,
        };

        if (entries.Count > 0)
        {
            // Sample BEFORE calling ResolveSourceLocation so huge 10K-200K event buffers never freeze the UI thread.
            var sampled = SampleEventsByPriority(entries, budget.MaxBatchItems, out var preOmitted);
            section.PreOmittedCount = preOmitted;

            var originTicks = sampled[0].StartStopwatchTicks;
            for (var i = 1; i < sampled.Count; i++)
            {
                if (sampled[i].StartStopwatchTicks < originTicks)
                {
                    originTicks = sampled[i].StartStopwatchTicks;
                }
            }

            foreach (var entry in sampled)
            {
                var offsetText = Humanizer.HumanizeOffset(StopwatchHelper.TicksToTimeSpan(entry.StartStopwatchTicks - originTicks));
                var sb = new StringBuilder();
                sb.Append($"- `{offsetText}` **{entry.RoutedEvent.OwnerType.Name}.{entry.RoutedEvent.Name}** [{entry.Category}] ");
                sb.Append($"routes={FormatRoutes(entry.ObservedRoutes)}, duration={Humanizer.HumanizeDuration(entry.Duration)}");
                if (entry.IsCoalesced)
                {
                    sb.Append($" (peak; avg={Humanizer.HumanizeDuration(entry.AverageEventDuration)}, total={Humanizer.HumanizeDuration(entry.TotalProcessingDuration)}, span={Humanizer.HumanizeDuration(entry.SpanDuration)}), repeat=×{entry.RepeatCount.ToString(CultureInfo.InvariantCulture)}");
                }

                if (entry.Source is { } source)
                {
                    sb.Append($", source={FormatTrackedTarget(source)}");
                }

                if (entry.HandledBy is { } handledBy)
                {
                    sb.Append($", handledBy={FormatTrackedTarget(handledBy)}");
                }
                else if (entry.IsHandled)
                {
                    sb.Append(", handled=true");
                }

                if (!string.IsNullOrEmpty(entry.PayloadSummary))
                {
                    var safePayload = redactor.RedactFreeText(entry.PayloadSummary);
                    sb.Append($" — {MarkdownFence.InlineCode(MarkdownFence.TruncateWithMarker(safePayload, budget.MaxValueCharacters))}");
                }

                var priority = entry.IsHandled || entry.Duration.TotalMilliseconds >= 4.0
                    ? AiMarkdownPriority.P0Required
                    : AiMarkdownPriority.P1HighSignal;
                section.Items.Add(new AiMarkdownItem(sb.ToString(), priority));
            }
        }

        doc.AddSection(section);
        return doc.Render("Avalonia Routed Event Trace", scopeDescription, GetCurrentDevToolsThemeName(), budget, redactor);
    }

    public AiExportResult ExportSingleEvent(RecordedEventEntry entry, AiExportCallOptions? overrides = null)
    {
        var (budget, redactor, _) = ResolveConfig(overrides);
        var doc = new BudgetedMarkdownDocument();

        var summary = new AiMarkdownSection("Event Summary", AiMarkdownPriority.P0Required, isRequired: true);
        summary.Items.Add(new AiMarkdownItem($"- **Event**: `{entry.RoutedEvent.OwnerType.Name}.{entry.RoutedEvent.Name}`", AiMarkdownPriority.P0Required, CanTruncate: false));
        summary.Items.Add(new AiMarkdownItem($"- **Category**: `{entry.Category}` | **Duration**: `{Humanizer.HumanizeDuration(entry.Duration)}` | **Handled**: `{entry.IsHandled}`", AiMarkdownPriority.P0Required, CanTruncate: false));
        summary.Items.Add(new AiMarkdownItem($"- **Routes**: {FormatRoutes(entry.ObservedRoutes)} | **Timestamp**: `{entry.StartTimestamp:O}`"));
        if (entry.IsCoalesced)
        {
            summary.Items.Add(new AiMarkdownItem(
                $"- **Burst**: ×{entry.RepeatCount.ToString(CultureInfo.InvariantCulture)} (peak={Humanizer.HumanizeDuration(entry.MaxEventDuration)}, avg={Humanizer.HumanizeDuration(entry.AverageEventDuration)}, total={Humanizer.HumanizeDuration(entry.TotalProcessingDuration)}, span={Humanizer.HumanizeDuration(entry.SpanDuration)})"));
        }

        if (entry.Source is { } source)
        {
            summary.Items.Add(new AiMarkdownItem($"- **Source**: {FormatTrackedTarget(source)}", AiMarkdownPriority.P0Required));
        }

        if (entry.HandledBy is { } handledBy)
        {
            summary.Items.Add(new AiMarkdownItem($"- **Handled by**: {FormatTrackedTarget(handledBy)}", AiMarkdownPriority.P0Required));
        }

        if (!string.IsNullOrEmpty(entry.PayloadSummary))
        {
            var safePayload = redactor.RedactFreeText(entry.PayloadSummary);
            summary.Items.Add(new AiMarkdownItem(
                $"- **Payload**: {MarkdownFence.InlineCode(MarkdownFence.TruncateWithMarker(safePayload, budget.MaxValueCharacters))}"));
        }

        doc.AddSection(summary);

        // Route Waterfall with consecutive pass-through hop folding.
        var waterfall = new AiMarkdownSection(
            entry.IsCoalesced ? "Route Waterfall (Slowest Sample)" : "Route Waterfall",
            AiMarkdownPriority.P1HighSignal,
            maxItems: budget.MaxEventHops);

        var hops = entry.Hops;
        var i = 0;
        var step = 1;
        while (i < hops.Count)
        {
            if (IsPassThroughHop(hops[i]) && i > 0 && i < hops.Count - 1)
            {
                var runEnd = i;
                while (runEnd < hops.Count - 1 && IsPassThroughHop(hops[runEnd]))
                {
                    runEnd++;
                }

                var runLen = runEnd - i;
                if (runLen >= 3)
                {
                    var previewTypes = hops.Skip(i).Take(Math.Min(4, runLen)).Select(static h => h.Target.TypeName);
                    var suffix = runLen > 4 ? " → ..." : string.Empty;
                    waterfall.Items.Add(new AiMarkdownItem(
                        $"- _... ({runLen.ToString(CultureInfo.InvariantCulture)} pass-through hops collapsed: {string.Join(" → ", previewTypes)}{suffix})_",
                        AiMarkdownPriority.P2Context,
                        CanTruncate: false));
                    step += runLen;
                    i = runEnd;
                    continue;
                }
            }

            var hop = hops[i];
            var phase = hop.Route switch
            {
                RoutingStrategies.Tunnel => "Tunnel ↓",
                RoutingStrategies.Bubble => "Bubble ↑",
                _ => "Direct",
            };
            var handledMark = hop.DidHandle ? " **[HANDLED]**" : string.Empty;
            waterfall.Items.Add(new AiMarkdownItem(
                $"{step.ToString(CultureInfo.InvariantCulture)}. [{phase}] {FormatTrackedTarget(hop.Target)} ({Humanizer.HumanizeDuration(hop.Duration)}){handledMark}",
                hop.DidHandle || hop.Duration.TotalMilliseconds >= 1.0 ? AiMarkdownPriority.P0Required : AiMarkdownPriority.P1HighSignal));
            step++;
            i++;
        }

        doc.AddSection(waterfall);
        return doc.Render("Avalonia Routed Event Detail", $"{entry.RoutedEvent.OwnerType.Name}.{entry.RoutedEvent.Name}", GetCurrentDevToolsThemeName(), budget, redactor);
    }

    public AiExportResult ExportChangesPrompt(
        IReadOnlyList<ChangeEntry> entries,
        ChangePromptOptions promptOptions,
        AiExportCallOptions? overrides = null)
    {
        var (budget, redactor, includeSource) = ResolveConfig(overrides);
        var effectiveOptions = promptOptions with
        {
            IncludeSourceSnippet = promptOptions.IncludeSourceSnippet && includeSource,
        };
        var doc = new BudgetedMarkdownDocument();
        var section = new AiMarkdownSection("Runtime Changes", AiMarkdownPriority.P0Required, isRequired: true)
        {
            EmptyPlaceholder = "_No changes selected._",
        };

        if (entries.Count > 0)
        {
            var raw = _session.ChangeExportService.ExportAiPrompt(entries, effectiveOptions, redactor);
            var safe = redactor.RedactFreeText(raw);
            section.Items.Add(new AiMarkdownItem(safe));
        }

        doc.AddSection(section);
        return doc.Render(
            "OpenDevTools Runtime Changes",
            $"{entries.Count.ToString(CultureInfo.InvariantCulture)} selected change(s)",
            GetCurrentDevToolsThemeName(),
            budget,
            redactor);
    }

    public Task<DiagnosticFileExportResult?> ExportEventsFileAsync(
        IReadOnlyList<RecordedEventEntry> entries,
        DiagnosticExportFormat format,
        bool useFilePicker = false,
        AiExportCallOptions? overrides = null)
    {
        var (_, redactor, _) = ResolveConfig(overrides);
        return useFilePicker
            ? DiagnosticFileExporter.SaveEventsWithPickerAsync(entries, _session.SourceLocator, redactor, format, ownerTopLevel: _session.ActiveWindow)
            : WrapNonNull(DiagnosticFileExporter.ExportEventsToTempFileAsync(entries, _session.SourceLocator, redactor, format));
    }

    public Task<DiagnosticFileExportResult?> ExportConsoleFileAsync(
        IReadOnlyList<DevToolsLogRecord> records,
        DiagnosticExportFormat format,
        bool useFilePicker = false,
        AiExportCallOptions? overrides = null)
    {
        var (_, redactor, _) = ResolveConfig(overrides);
        return useFilePicker
            ? DiagnosticFileExporter.SaveConsoleWithPickerAsync(records, redactor, format, ownerTopLevel: _session.ActiveWindow)
            : WrapNonNull(DiagnosticFileExporter.ExportConsoleToTempFileAsync(records, redactor, format));
    }

    private static async Task<DiagnosticFileExportResult?> WrapNonNull(Task<DiagnosticFileExportResult> task) => await task;

    private (AiExportBudget Budget, SensitiveDataRedactor Redactor, bool IncludeSource) ResolveConfig(AiExportCallOptions? overrides)
    {
        var preset = overrides?.Preset ?? _session.Settings.AiExportPreset;
        var redactionMode = overrides?.RedactionMode ?? _session.Settings.AiExportRedactionMode;
        var includeSource = overrides?.IncludeSourceContext ?? _session.Settings.AiExportIncludeSourceContext;
        var aiExportOptions = _session.Options.AiExport;
        var budget = AiExportBudget.ForPreset(preset, aiExportOptions?.CustomMaxCharacters);
        var redactor = new SensitiveDataRedactor(redactionMode, aiExportOptions?.ExtraSensitiveKeys);
        return (budget, redactor, includeSource);
    }

    private static AiMarkdownSection BuildConsoleSection(
        IReadOnlyList<DevToolsLogRecord> records,
        AiExportBudget budget,
        SensitiveDataRedactor redactor,
        string title,
        int? maxItemsOverride = null)
    {
        var maxItems = maxItemsOverride ?? budget.MaxBatchItems;
        var section = new AiMarkdownSection(title, AiMarkdownPriority.P1HighSignal, isRequired: true, maxItems: maxItems)
        {
            EmptyPlaceholder = "_No log records matched._",
            KeepHeadAndTailWhenTrimming = true,
        };

        if (records.Count == 0)
        {
            return section;
        }

        // Pre-select up to maxItems favoring Fatal/Error/Warning + newest tail so huge 60K+ buffers stay fast.
        var selected = SelectConsoleRecords(records, maxItems, out var preOmitted);
        section.PreOmittedCount = preOmitted;

        foreach (var record in selected)
        {
            var ts = (record.LastTimestamp ?? record.Timestamp).ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
            var levelTag = ConsoleLogExporter.FormatShortLevel(record.Level);
            var source = string.IsNullOrEmpty(record.Category) ? record.Source : $"{record.Source}/{record.Category}";
            var safeMessage = redactor.RedactFreeText(record.Message);
            safeMessage = MarkdownFence.TruncateWithMarker(safeMessage.ReplaceLineEndings(" ↵ "), budget.MaxValueCharacters);

            var sb = new StringBuilder();
            sb.Append($"- `{ts}` **[{levelTag}]** {MarkdownFence.InlineCode(source)} {safeMessage}");
            if (record.RepeatCount > 1)
            {
                sb.Append($" (×{Humanizer.HumanizeNumber(record.RepeatCount)})");
            }

            if (record.Properties is { Count: > 0 } props)
            {
                var propLimit = Math.Min(props.Count, 8);
                var propParts = new List<string>(propLimit);
                for (var p = 0; p < propLimit; p++)
                {
                    var key = props[p].Key;
                    var rawVal = AvaloniaLogMessageFormatter.SafeFormatValue(props[p].Value);
                    var safeVal = redactor.RedactValue(key, rawVal);
                    safeVal = MarkdownFence.TruncateWithMarker(safeVal, Math.Min(80, budget.MaxValueCharacters));
                    propParts.Add($"{key}={MarkdownFence.InlineCode(safeVal)}");
                }

                if (props.Count > propLimit)
                {
                    propParts.Add($"+{(props.Count - propLimit).ToString(CultureInfo.InvariantCulture)} more");
                }

                sb.Append($" {{ {string.Join(", ", propParts)} }}");
            }

            if (record.Exception is { } ex)
            {
                var exMsg = redactor.RedactFreeText(ex.Message.ReplaceLineEndings(" "));
                sb.Append($"\n  - Exception: {MarkdownFence.InlineCode($"{ex.GetType().Name}: {MarkdownFence.TruncateWithMarker(exMsg, budget.MaxValueCharacters)}")}");
                if (!string.IsNullOrWhiteSpace(ex.StackTrace) && budget.MaxStackFrames > 0)
                {
                    var frames = FormatPrioritizedStackTrace(ex.StackTrace, budget.MaxStackFrames, redactor);
                    if (!string.IsNullOrEmpty(frames))
                    {
                        sb.Append('\n');
                        sb.Append(IndentLines(MarkdownFence.CodeBlock(frames, "text"), "    "));
                    }
                }
            }

            var priority = record.Level >= DevToolsLogLevel.Error
                ? AiMarkdownPriority.P0Required
                : record.Level == DevToolsLogLevel.Warning
                    ? AiMarkdownPriority.P1HighSignal
                    : AiMarkdownPriority.P2Context;
            section.Items.Add(new AiMarkdownItem(sb.ToString(), priority));
        }

        return section;
    }

    private static List<DevToolsLogRecord> SelectConsoleRecords(
        IReadOnlyList<DevToolsLogRecord> records,
        int maxItems,
        out int omitted)
    {
        if (records.Count <= maxItems)
        {
            omitted = 0;
            return [.. records];
        }

        var chosen = new HashSet<int>();
        // Prioritize Fatal/Error (newest first), then Warning (newest first), then newest remaining entries.
        foreach (var minLevel in new[] { DevToolsLogLevel.Error, DevToolsLogLevel.Warning, DevToolsLogLevel.Verbose })
        {
            for (var i = records.Count - 1; i >= 0 && chosen.Count < maxItems; i--)
            {
                if (records[i].Level >= minLevel)
                {
                    chosen.Add(i);
                }
            }

            if (chosen.Count >= maxItems)
            {
                break;
            }
        }

        var ordered = chosen.OrderBy(static i => i).Select(i => records[i]).ToList();
        omitted = records.Count - ordered.Count;
        return ordered;
    }

    private static List<RecordedEventEntry> SampleEventsByPriority(
        IReadOnlyList<RecordedEventEntry> entries,
        int maxItems,
        out int omitted)
    {
        if (entries.Count <= maxItems)
        {
            omitted = 0;
            return [.. entries];
        }

        var chosen = new HashSet<int> { 0, entries.Count - 1 };
        // Keep Handled and slow events first, newest first.
        for (var i = entries.Count - 1; i >= 0 && chosen.Count < maxItems; i--)
        {
            if (entries[i].IsHandled || entries[i].Duration.TotalMilliseconds >= 4.0)
            {
                chosen.Add(i);
            }
        }

        // Fill remaining slots with Head + Tail.
        var headQuota = (maxItems - chosen.Count) / 2;
        for (var i = 0; i < entries.Count && headQuota > 0; i++)
        {
            if (chosen.Add(i))
            {
                headQuota--;
            }
        }

        for (var i = entries.Count - 1; i >= 0 && chosen.Count < maxItems; i--)
        {
            chosen.Add(i);
        }

        var ordered = chosen.OrderBy(static i => i).Select(i => entries[i]).ToList();
        omitted = entries.Count - ordered.Count;
        return ordered;
    }

    private static string FormatPrioritizedStackTrace(string stackTrace, int maxFrames, SensitiveDataRedactor redactor)
    {
        var rawLines = stackTrace.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (rawLines.Length == 0)
        {
            return string.Empty;
        }

        var selected = new HashSet<int>();
        // Keep top user-code frames first (non-System/non-Avalonia), then remaining top frames.
        for (var i = 0; i < rawLines.Length && selected.Count < maxFrames; i++)
        {
            if (!IsFrameworkFrame(rawLines[i]))
            {
                selected.Add(i);
            }
        }

        for (var i = 0; i < rawLines.Length && selected.Count < maxFrames; i++)
        {
            selected.Add(i);
        }

        var ordered = selected.OrderBy(static i => i).ToList();
        var sb = new StringBuilder();
        var prev = -1;
        foreach (var idx in ordered)
        {
            if (prev >= 0 && idx > prev + 1)
            {
                sb.AppendLine($"... ({(idx - prev - 1).ToString(CultureInfo.InvariantCulture)} framework frames omitted)");
            }

            sb.AppendLine(redactor.RedactFreeText(rawLines[idx]));
            prev = idx;
        }

        if (ordered[^1] < rawLines.Length - 1)
        {
            sb.AppendLine($"... ({(rawLines.Length - 1 - ordered[^1]).ToString(CultureInfo.InvariantCulture)} more frames omitted)");
        }

        return sb.ToString().TrimEnd();
    }

    private static bool IsFrameworkFrame(string frame)
    {
        var line = frame.StartsWith("at ", StringComparison.Ordinal) ? frame[3..] : frame;
        return line.StartsWith("System.", StringComparison.Ordinal) ||
               line.StartsWith("Microsoft.", StringComparison.Ordinal) ||
               line.StartsWith("Avalonia.", StringComparison.Ordinal);
    }

    private static bool IsPassThroughHop(EventRouteHop hop) =>
        !hop.DidHandle && hop.Duration.TotalMilliseconds < 0.1;

    private string FormatTrackedTarget(TrackedElementRef target)
    {
        var location = target.ResolveSourceLocation(_session.SourceLocator);
        return location is not null
            ? $"{MarkdownFence.InlineCode(target.DisplayNameWithLiveness)} ({location.DisplayText})"
            : MarkdownFence.InlineCode(target.DisplayNameWithLiveness);
    }

    private static string FormatRoutes(RoutingStrategies routes)
    {
        if (routes == 0)
        {
            return "None";
        }

        var parts = new List<string>(3);
        if (routes.HasFlag(RoutingStrategies.Tunnel))
        {
            parts.Add("Tunnel");
        }

        if (routes.HasFlag(RoutingStrategies.Direct))
        {
            parts.Add("Direct");
        }

        if (routes.HasFlag(RoutingStrategies.Bubble))
        {
            parts.Add("Bubble");
        }

        return string.Join(" → ", parts);
    }

    private static string IndentLines(string text, string indent)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            lines[i] = indent + lines[i];
        }

        return string.Join('\n', lines);
    }

    private string? GetThemeName(object? target)
    {
        if (target is StyledElement styled)
        {
            return styled.ActualThemeVariant.ToString();
        }

        return GetCurrentDevToolsThemeName();
    }

    private string? GetCurrentDevToolsThemeName()
    {
        return _session.ActiveWindow?.ActualThemeVariant.ToString();
    }
}
