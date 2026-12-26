using System.Text;
using System.Text.Json;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services.Console;
using OpenDevTools.Avalonia.Services.Events;
using OpenDevTools.Avalonia.Services.SourceMapping;

namespace OpenDevTools.Avalonia.Services.AiExport;

internal enum DiagnosticExportFormat
{
    Jsonl,
    Tsv,
}

internal sealed record DiagnosticFileExportResult(
    string FilePath,
    DiagnosticExportFormat Format,
    int ItemCount,
    int RedactedCount,
    long ByteSize)
{
    public DevToolTipContent BuildFeedbackToolTip()
    {
        var formatLabel = Format == DiagnosticExportFormat.Jsonl ? "JSONL" : "TSV";
        var itemLabel = ItemCount == 1 ? "1 item" : $"{ItemCount.ToString("N0", CultureInfo.InvariantCulture)} items";
        return new DevToolTipContent(
            Title: $"Exported {formatLabel}",
            Description: $"{itemLabel} · {Humanizer.HumanizeBytes(ByteSize)}",
            Tone: DevToolTipTone.Accent,
            BadgeText: RedactedCount > 0 ? $"{RedactedCount.ToString(CultureInfo.InvariantCulture)} redacted" : null,
            Detail: FilePath,
            IsDetailMonospace: true);
    }
}

/// <summary>
/// Exports full, redacted routed-event and console log streams as structured JSONL or TSV files
/// so coding agents can inspect or script against complete runtime traces without bloating clipboard context.
/// </summary>
internal static class DiagnosticFileExporter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonWriterOptions CompactJsonOptions = new() { Indented = false };

    private static readonly FilePickerFileType JsonlFileType = new("JSON Lines")
    {
        Patterns = ["*.jsonl"],
        MimeTypes = ["application/x-ndjson"],
    };

    private static readonly FilePickerFileType TsvFileType = new("Tab-Separated Values")
    {
        Patterns = ["*.tsv"],
        MimeTypes = ["text/tab-separated-values"],
    };

    public static void WriteEventsJsonl(
        Stream stream,
        IReadOnlyList<RecordedEventEntry> entries,
        ISourceLocator sourceLocator,
        SensitiveDataRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(sourceLocator);
        ArgumentNullException.ThrowIfNull(redactor);

        if (entries.Count == 0)
        {
            return;
        }

        var originTicks = GetMinStartTicks(entries);
        using var writer = new Utf8JsonWriter(stream, CompactJsonOptions);
        foreach (var entry in entries)
        {
            var offsetMs = StopwatchHelper.TicksToTimeSpan(entry.StartStopwatchTicks - originTicks).TotalMilliseconds;
            var sourceLoc = entry.Source?.ResolveSourceLocation(sourceLocator)?.DisplayText;
            var handledByLoc = entry.HandledBy?.ResolveSourceLocation(sourceLocator)?.DisplayText;

            writer.WriteStartObject();
            writer.WriteNumber("seq", entry.SequenceId);
            writer.WriteString("ts", entry.StartTimestamp.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteNumber("offsetMs", Math.Round(offsetMs, 3));
            writer.WriteString("event", $"{entry.RoutedEvent.OwnerType.Name}.{entry.RoutedEvent.Name}");
            writer.WriteString("category", entry.Category.ToString());
            writer.WriteString("routes", FormatRoutes(entry.ObservedRoutes));
            writer.WriteNumber("durationMs", Math.Round(entry.Duration.TotalMilliseconds, 3));
            writer.WriteBoolean("handled", entry.IsHandled);
            writer.WriteNumber("repeat", entry.RepeatCount);
            WriteOptionalString(writer, "source", entry.Source?.DisplayNameWithLiveness);
            WriteOptionalString(writer, "sourceLocation", sourceLoc);
            WriteOptionalString(writer, "handledBy", entry.HandledBy?.DisplayNameWithLiveness);
            WriteOptionalString(writer, "handledByLocation", handledByLoc);
            WriteOptionalString(writer, "payload", string.IsNullOrEmpty(entry.PayloadSummary) ? null : redactor.RedactFreeText(entry.PayloadSummary));

            writer.WritePropertyName("hops");
            writer.WriteStartArray();
            foreach (var hop in entry.Hops)
            {
                writer.WriteStartObject();
                writer.WriteString("route", hop.Route.ToString());
                writer.WriteString("target", hop.Target.DisplayNameWithLiveness);
                writer.WriteNumber("durationMs", Math.Round(hop.Duration.TotalMilliseconds, 3));
                writer.WriteBoolean("didHandle", hop.DidHandle);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.Flush();
            stream.WriteByte((byte)'\n');
            writer.Reset(stream);
        }
    }

    public static void WriteEventsTsv(
        TextWriter writer,
        IReadOnlyList<RecordedEventEntry> entries,
        ISourceLocator sourceLocator,
        SensitiveDataRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(sourceLocator);
        ArgumentNullException.ThrowIfNull(redactor);

        writer.Write("seq\tts\toffset_ms\tevent\tcategory\troutes\tduration_ms\thandled\trepeat\tsource\thandled_by\tpayload\n");
        if (entries.Count == 0)
        {
            return;
        }

        var originTicks = GetMinStartTicks(entries);
        foreach (var entry in entries)
        {
            var offsetMs = StopwatchHelper.TicksToTimeSpan(entry.StartStopwatchTicks - originTicks).TotalMilliseconds;
            var payload = string.IsNullOrEmpty(entry.PayloadSummary) ? string.Empty : redactor.RedactFreeText(entry.PayloadSummary);

            writer.Write(entry.SequenceId.ToString(CultureInfo.InvariantCulture));
            writer.Write('\t');
            writer.Write(entry.StartTimestamp.ToString("O", CultureInfo.InvariantCulture));
            writer.Write('\t');
            writer.Write(offsetMs.ToString("0.###", CultureInfo.InvariantCulture));
            writer.Write('\t');
            writer.Write(SanitizeTsvField($"{entry.RoutedEvent.OwnerType.Name}.{entry.RoutedEvent.Name}"));
            writer.Write('\t');
            writer.Write(entry.Category.ToString());
            writer.Write('\t');
            writer.Write(SanitizeTsvField(FormatRoutes(entry.ObservedRoutes)));
            writer.Write('\t');
            writer.Write(entry.Duration.TotalMilliseconds.ToString("0.###", CultureInfo.InvariantCulture));
            writer.Write('\t');
            writer.Write(entry.IsHandled ? "true" : "false");
            writer.Write('\t');
            writer.Write(entry.RepeatCount.ToString(CultureInfo.InvariantCulture));
            writer.Write('\t');
            writer.Write(SanitizeTsvField(entry.Source?.DisplayNameWithLiveness));
            writer.Write('\t');
            writer.Write(SanitizeTsvField(entry.HandledBy?.DisplayNameWithLiveness));
            writer.Write('\t');
            writer.Write(SanitizeTsvField(payload));
            writer.Write('\n');
        }
    }

    public static void WriteConsoleJsonl(
        Stream stream,
        IReadOnlyList<DevToolsLogRecord> records,
        SensitiveDataRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(redactor);

        if (records.Count == 0)
        {
            return;
        }

        using var writer = new Utf8JsonWriter(stream, CompactJsonOptions);
        foreach (var record in records)
        {
            writer.WriteStartObject();
            writer.WriteNumber("seq", record.SequenceId);
            writer.WriteString("ts", (record.LastTimestamp ?? record.Timestamp).ToString("O", CultureInfo.InvariantCulture));
            writer.WriteString("level", record.Level.ToString());
            writer.WriteString("source", record.Source);
            WriteOptionalString(writer, "category", record.Category);
            writer.WriteString("message", redactor.RedactFreeText(record.Message));
            writer.WriteNumber("repeat", record.RepeatCount);
            writer.WriteNumber("threadId", record.ThreadId);

            if (record.Properties is { Count: > 0 } props)
            {
                writer.WritePropertyName("properties");
                writer.WriteStartObject();
                foreach (var (key, value) in props)
                {
                    var formatted = AvaloniaLogMessageFormatter.SafeFormatValue(value);
                    writer.WriteString(key, redactor.RedactValue(key, formatted));
                }

                writer.WriteEndObject();
            }

            if (record.Exception is { } ex)
            {
                writer.WritePropertyName("exception");
                writer.WriteStartObject();
                writer.WriteString("type", ex.GetType().FullName ?? ex.GetType().Name);
                writer.WriteString("message", redactor.RedactFreeText(ex.Message));
                WriteOptionalString(writer, "stackTrace", string.IsNullOrWhiteSpace(ex.StackTrace) ? null : redactor.RedactFreeText(ex.StackTrace));
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.Flush();
            stream.WriteByte((byte)'\n');
            writer.Reset(stream);
        }
    }

    public static void WriteConsoleTsv(
        TextWriter writer,
        IReadOnlyList<DevToolsLogRecord> records,
        SensitiveDataRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(redactor);

        writer.Write("seq\tts\tlevel\tsource\tcategory\trepeat\tmessage\texception\n");
        foreach (var record in records)
        {
            var exText = record.Exception is { } ex
                ? redactor.RedactFreeText($"{ex.GetType().Name}: {ex.Message}")
                : string.Empty;

            writer.Write(record.SequenceId.ToString(CultureInfo.InvariantCulture));
            writer.Write('\t');
            writer.Write((record.LastTimestamp ?? record.Timestamp).ToString("O", CultureInfo.InvariantCulture));
            writer.Write('\t');
            writer.Write(record.Level.ToString());
            writer.Write('\t');
            writer.Write(SanitizeTsvField(record.Source));
            writer.Write('\t');
            writer.Write(SanitizeTsvField(record.Category));
            writer.Write('\t');
            writer.Write(record.RepeatCount.ToString(CultureInfo.InvariantCulture));
            writer.Write('\t');
            writer.Write(SanitizeTsvField(redactor.RedactFreeText(record.Message)));
            writer.Write('\t');
            writer.Write(SanitizeTsvField(exText));
            writer.Write('\n');
        }
    }

    public static async Task<DiagnosticFileExportResult> ExportEventsToTempFileAsync(
        IReadOnlyList<RecordedEventEntry> entries,
        ISourceLocator sourceLocator,
        SensitiveDataRedactor redactor,
        DiagnosticExportFormat format,
        string prefix = "events")
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(sourceLocator);
        ArgumentNullException.ThrowIfNull(redactor);

        var filePath = BuildTempFilePath(prefix, format);
        RecordedEventEntry[] snapshot = entries.Count == 0 ? [] : [.. entries];
        var bytes = await Task.Run(() => SerializeEvents(snapshot, sourceLocator, redactor, format)).ConfigureAwait(false);
        await File.WriteAllBytesAsync(filePath, bytes).ConfigureAwait(false);
        return new DiagnosticFileExportResult(filePath, format, snapshot.Length, redactor.RedactedCount, bytes.LongLength);
    }

    public static async Task<DiagnosticFileExportResult> ExportConsoleToTempFileAsync(
        IReadOnlyList<DevToolsLogRecord> records,
        SensitiveDataRedactor redactor,
        DiagnosticExportFormat format,
        string prefix = "console")
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(redactor);

        var filePath = BuildTempFilePath(prefix, format);
        DevToolsLogRecord[] snapshot = records.Count == 0 ? [] : [.. records];
        var bytes = await Task.Run(() => SerializeConsole(snapshot, redactor, format)).ConfigureAwait(false);
        await File.WriteAllBytesAsync(filePath, bytes).ConfigureAwait(false);
        return new DiagnosticFileExportResult(filePath, format, snapshot.Length, redactor.RedactedCount, bytes.LongLength);
    }

    public static async Task<DiagnosticFileExportResult?> SaveEventsWithPickerAsync(
        IReadOnlyList<RecordedEventEntry> entries,
        ISourceLocator sourceLocator,
        SensitiveDataRedactor redactor,
        DiagnosticExportFormat defaultFormat,
        string prefix = "events",
        TopLevel? ownerTopLevel = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(sourceLocator);
        ArgumentNullException.ThrowIfNull(redactor);

        var topLevel = ResolvePickerTopLevel(ownerTopLevel);
        if (topLevel is null)
        {
            return null;
        }

        using var file = await OpenSavePickerAsync(topLevel, "Export Routed Events", prefix, defaultFormat);
        if (file is null)
        {
            return null;
        }

        var path = file.TryGetLocalPath() ?? file.Name;
        var resolvedFormat = ResolveFormatFromPath(path, defaultFormat);
        RecordedEventEntry[] snapshot = entries.Count == 0 ? [] : [.. entries];
        var bytes = await Task.Run(() => SerializeEvents(snapshot, sourceLocator, redactor, resolvedFormat));
        await using (var stream = await file.OpenWriteAsync())
        {
            await stream.WriteAsync(bytes);
        }

        return new DiagnosticFileExportResult(path, resolvedFormat, snapshot.Length, redactor.RedactedCount, bytes.LongLength);
    }

    public static async Task<DiagnosticFileExportResult?> SaveConsoleWithPickerAsync(
        IReadOnlyList<DevToolsLogRecord> records,
        SensitiveDataRedactor redactor,
        DiagnosticExportFormat defaultFormat,
        string prefix = "console",
        TopLevel? ownerTopLevel = null)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(redactor);

        var topLevel = ResolvePickerTopLevel(ownerTopLevel);
        if (topLevel is null)
        {
            return null;
        }

        using var file = await OpenSavePickerAsync(topLevel, "Export Console Logs", prefix, defaultFormat);
        if (file is null)
        {
            return null;
        }

        var path = file.TryGetLocalPath() ?? file.Name;
        var resolvedFormat = ResolveFormatFromPath(path, defaultFormat);
        DevToolsLogRecord[] snapshot = records.Count == 0 ? [] : [.. records];
        var bytes = await Task.Run(() => SerializeConsole(snapshot, redactor, resolvedFormat));
        await using (var stream = await file.OpenWriteAsync())
        {
            await stream.WriteAsync(bytes);
        }

        return new DiagnosticFileExportResult(path, resolvedFormat, snapshot.Length, redactor.RedactedCount, bytes.LongLength);
    }

    private static byte[] SerializeEvents(
        IReadOnlyList<RecordedEventEntry> entries,
        ISourceLocator sourceLocator,
        SensitiveDataRedactor redactor,
        DiagnosticExportFormat format)
    {
        using var buffer = new MemoryStream();
        if (format == DiagnosticExportFormat.Jsonl)
        {
            WriteEventsJsonl(buffer, entries, sourceLocator, redactor);
        }
        else
        {
            using var writer = new StreamWriter(buffer, Utf8NoBom, bufferSize: 1024, leaveOpen: true);
            WriteEventsTsv(writer, entries, sourceLocator, redactor);
            writer.Flush();
        }

        return buffer.ToArray();
    }

    private static byte[] SerializeConsole(
        IReadOnlyList<DevToolsLogRecord> records,
        SensitiveDataRedactor redactor,
        DiagnosticExportFormat format)
    {
        using var buffer = new MemoryStream();
        if (format == DiagnosticExportFormat.Jsonl)
        {
            WriteConsoleJsonl(buffer, records, redactor);
        }
        else
        {
            using var writer = new StreamWriter(buffer, Utf8NoBom, bufferSize: 1024, leaveOpen: true);
            WriteConsoleTsv(writer, records, redactor);
            writer.Flush();
        }

        return buffer.ToArray();
    }

    private static string BuildTempFilePath(string prefix, DiagnosticExportFormat format)
    {
        var dir = Path.Combine(Path.GetTempPath(), "OpenDevTools.Avalonia");
        Directory.CreateDirectory(dir);
        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
        var uniqueSuffix = Guid.NewGuid().ToString("N")[..6];
        var ext = format == DiagnosticExportFormat.Tsv ? ".tsv" : ".jsonl";
        return Path.Combine(dir, $"{prefix}_{timestamp}_{uniqueSuffix}{ext}");
    }

    private static Task<IStorageFile?> OpenSavePickerAsync(
        TopLevel topLevel,
        string title,
        string prefix,
        DiagnosticExportFormat defaultFormat)
    {
        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var ext = defaultFormat == DiagnosticExportFormat.Tsv ? ".tsv" : ".jsonl";
        FilePickerFileType[] choices = defaultFormat == DiagnosticExportFormat.Tsv
            ? [TsvFileType, JsonlFileType]
            : [JsonlFileType, TsvFileType];

        return topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = $"{prefix}_{timestamp}{ext}",
            DefaultExtension = ext,
            FileTypeChoices = choices,
        });
    }

    internal static TopLevel? ResolvePickerTopLevel(TopLevel? ownerTopLevel = null)
    {
        if (ownerTopLevel is not null)
        {
            return ownerTopLevel;
        }

        return Application.Current?.ApplicationLifetime switch
        {
            IClassicDesktopStyleApplicationLifetime desktop =>
                desktop.Windows.FirstOrDefault(static window => window is IDevToolsRoot)
                ?? desktop.Windows.FirstOrDefault(),
            ISingleViewApplicationLifetime singleView =>
                AvaloniaInternals.GetSingleViewTopLevel(singleView),
            _ => null,
        };
    }

    private static DiagnosticExportFormat ResolveFormatFromPath(string path, DiagnosticExportFormat fallback)
    {
        if (path.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase))
        {
            return DiagnosticExportFormat.Tsv;
        }

        return path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)
            ? DiagnosticExportFormat.Jsonl
            : fallback;
    }

    private static long GetMinStartTicks(IReadOnlyList<RecordedEventEntry> entries)
    {
        var min = entries[0].StartStopwatchTicks;
        for (var i = 1; i < entries.Count; i++)
        {
            if (entries[i].StartStopwatchTicks < min)
            {
                min = entries[i].StartStopwatchTicks;
            }
        }

        return min;
    }

    private static void WriteOptionalString(Utf8JsonWriter writer, string propertyName, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            writer.WriteString(propertyName, value);
        }
    }

    private static string SanitizeTsvField(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value
            .Replace('\t', ' ')
            .Replace('\r', ' ')
            .Replace('\n', ' ');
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

        return string.Join(" -> ", parts);
    }
}
