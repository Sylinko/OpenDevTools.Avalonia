using System.Text;
using System.Text.Json;

namespace OpenDevTools.Avalonia.Services.Console;

internal static class ConsoleLogExporter
{
    public static string ExportFilteredAsMarkdown(IReadOnlyList<DevToolsLogRecord> records, string? scopeDescription = null)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# Avalonia Console Logs");
        builder.AppendLine();
        builder.AppendLine("Captured by OpenDevTools.Avalonia during runtime inspection.");
        if (!string.IsNullOrWhiteSpace(scopeDescription))
        {
            builder.Append("Scope: ");
            builder.AppendLine(scopeDescription.Trim());
        }

        builder.Append("Entries: ");
        builder.AppendLine(records.Count.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine();

        if (records.Count == 0)
        {
            builder.AppendLine("_No log records matched._");
            return builder.ToString();
        }

        foreach (var record in records)
        {
            builder.Append("- `");
            builder.Append((record.LastTimestamp ?? record.Timestamp).ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture));
            builder.Append("` **[");
            builder.Append(FormatShortLevel(record.Level));
            builder.Append("]** `");
            builder.Append(record.Source);
            if (!string.IsNullOrEmpty(record.Category))
            {
                builder.Append('/');
                builder.Append(record.Category);
            }

            builder.Append("` ");
            builder.Append(record.Message.ReplaceLineEndings(" ↵ "));

            if (record.RepeatCount > 1)
            {
                builder.Append(" (×");
                builder.Append(record.RepeatCount.ToString(CultureInfo.InvariantCulture));
                builder.Append(')');
            }

            if (record.Properties is { Count: > 0 } props)
            {
                builder.Append(" { ");
                for (var p = 0; p < props.Count; p++)
                {
                    if (p > 0)
                    {
                        builder.Append(", ");
                    }

                    builder.Append(props[p].Key);
                    builder.Append('=');
                    builder.Append(AvaloniaLogMessageFormatter.SafeFormatValue(props[p].Value));
                }

                builder.Append(" }");
            }

            if (record.Exception is { } ex)
            {
                builder.Append(" — `");
                builder.Append(ex.GetType().Name);
                builder.Append(": ");
                builder.Append(ex.Message.ReplaceLineEndings(" "));
                builder.Append('`');
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    public static string ExportSingleAsText(DevToolsLogRecord record)
    {
        var builder = new StringBuilder();
        builder.Append('[');
        builder.Append(record.Timestamp.ToString("O", CultureInfo.InvariantCulture));
        builder.Append("] [");
        builder.Append(FormatShortLevel(record.Level));
        builder.Append("] ");
        builder.Append(record.Source);
        if (!string.IsNullOrEmpty(record.Category))
        {
            builder.Append('/');
            builder.Append(record.Category);
        }

        builder.Append(" (Thread #");
        builder.Append(record.ThreadId.ToString(CultureInfo.InvariantCulture));
        builder.Append(", Seq #");
        builder.Append(record.SequenceId.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine(")");
        if (record.RepeatCount > 1)
        {
            builder.Append("Repeat: ×");
            builder.Append(record.RepeatCount.ToString(CultureInfo.InvariantCulture));
            if (record.LastTimestamp is { } lastTs)
            {
                builder.Append(" (Last: ");
                builder.Append(lastTs.ToString("O", CultureInfo.InvariantCulture));
                builder.Append(')');
            }

            builder.AppendLine();
        }

        builder.AppendLine(record.Message);

        if (record.Properties is { Count: > 0 } props)
        {
            builder.AppendLine();
            builder.AppendLine("Properties:");
            foreach (var prop in props)
            {
                builder.Append("  ");
                builder.Append(prop.Key);
                builder.Append(" = ");
                builder.AppendLine(AvaloniaLogMessageFormatter.SafeFormatValue(prop.Value));
            }
        }

        if (record.Exception is { } ex)
        {
            builder.AppendLine();
            builder.AppendLine("Exception:");
            builder.AppendLine(ex.ToString());
        }

        return builder.ToString();
    }

    public static string ExportSingleAsJson(DevToolsLogRecord record)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("sequenceId", record.SequenceId);
            writer.WriteString("timestamp", record.Timestamp.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteString("level", record.Level.ToString());
            writer.WriteString("source", record.Source);
            if (!string.IsNullOrEmpty(record.Category))
            {
                writer.WriteString("category", record.Category);
            }

            writer.WriteNumber("threadId", record.ThreadId);
            if (record.RepeatCount > 1)
            {
                writer.WriteNumber("repeatCount", record.RepeatCount);
                if (record.LastTimestamp is { } lastTs)
                {
                    writer.WriteString("lastTimestamp", lastTs.ToString("O", CultureInfo.InvariantCulture));
                }
            }

            writer.WriteString("message", record.Message);

            if (record.Properties is { Count: > 0 } props)
            {
                writer.WriteStartObject("properties");
                foreach (var prop in props)
                {
                    WritePropertyValue(writer, prop.Key, prop.Value);
                }

                writer.WriteEndObject();
            }

            if (record.Exception is { } ex)
            {
                writer.WriteStartObject("exception");
                writer.WriteString("type", ex.GetType().FullName ?? ex.GetType().Name);
                writer.WriteString("message", ex.Message);
                if (!string.IsNullOrEmpty(ex.StackTrace))
                {
                    writer.WriteString("stackTrace", ex.StackTrace);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static string FormatShortLevel(DevToolsLogLevel level) => level switch
    {
        DevToolsLogLevel.Verbose => "VRB",
        DevToolsLogLevel.Debug => "DBG",
        DevToolsLogLevel.Information => "INF",
        DevToolsLogLevel.Warning => "WRN",
        DevToolsLogLevel.Error => "ERR",
        DevToolsLogLevel.Fatal => "FTL",
        _ => "INF",
    };

    private static void WritePropertyValue(Utf8JsonWriter writer, string name, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNull(name);
                break;
            case bool b:
                writer.WriteBoolean(name, b);
                break;
            case sbyte sb:
                writer.WriteNumber(name, sb);
                break;
            case byte bt:
                writer.WriteNumber(name, bt);
                break;
            case short s:
                writer.WriteNumber(name, s);
                break;
            case ushort us:
                writer.WriteNumber(name, us);
                break;
            case int i:
                writer.WriteNumber(name, i);
                break;
            case uint ui:
                writer.WriteNumber(name, ui);
                break;
            case long l:
                writer.WriteNumber(name, l);
                break;
            case ulong ul:
                writer.WriteNumber(name, ul);
                break;
            case float f when float.IsFinite(f):
                writer.WriteNumber(name, f);
                break;
            case double d when double.IsFinite(d):
                writer.WriteNumber(name, d);
                break;
            case decimal m:
                writer.WriteNumber(name, m);
                break;
            case string str:
                writer.WriteString(name, str);
                break;
            default:
                writer.WriteString(name, AvaloniaLogMessageFormatter.SafeFormatValue(value));
                break;
        }
    }
}
