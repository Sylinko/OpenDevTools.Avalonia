using System.Text;

namespace OpenDevTools.Avalonia.Services.SourceMapping;

internal sealed record SourceSnippetLine(int LineNumber, string Text, bool IsTargetLine);

internal sealed record SourceSnippet(
    string FilePath,
    int TargetLineNumber,
    int StartLineNumber,
    int EndLineNumber,
    IReadOnlyList<SourceSnippetLine> Lines,
    string? TargetStartTagText);

internal sealed record SourceAttributePeek(
    string AttributeName,
    string RawValue,
    bool IsMarkupExtension);

internal sealed class SourceSnippetReader
{
    private const long MaxReadableFileBytes = 5 * 1024 * 1024;
    private const int MaxStartTagLines = 30;
    private const int MaxCachedFiles = 64;

    private readonly object _cacheLock = new();
    private readonly Dictionary<string, CachedFileLines> _fileCache = new(StringComparer.OrdinalIgnoreCase);

    private sealed record CachedFileLines(DateTime LastWriteTimeUtc, long Length, string[] Lines);

    public SourceSnippet? ReadSnippet(SourceLocation? location, int contextLines = 7)
    {
        if (location is not { IsLocalFile: true, LineNumber: > 0 } || string.IsNullOrEmpty(location.FilePath))
        {
            return null;
        }

        var allLines = ReadFileLinesCached(location.FilePath);
        if (allLines is null || location.LineNumber > allLines.Length)
        {
            return null;
        }

        var safeContext = Math.Max(0, contextLines);
        var startLine = Math.Max(1, location.LineNumber - safeContext);
        var endLine = Math.Min(allLines.Length, location.LineNumber + safeContext);

        var lines = new List<SourceSnippetLine>(endLine - startLine + 1);
        for (var lineNumber = startLine; lineNumber <= endLine; lineNumber++)
        {
            lines.Add(new SourceSnippetLine(
                lineNumber,
                allLines[lineNumber - 1],
                lineNumber == location.LineNumber));
        }

        var startTagText = IsXamlFile(location.FilePath)
            ? ExtractStartTagText(allLines, location.LineNumber, location.LinePosition)
            : null;
        return new SourceSnippet(
            location.FilePath,
            location.LineNumber,
            startLine,
            endLine,
            lines,
            startTagText);
    }

    private string[]? ReadFileLinesCached(string filePath)
    {
        try
        {
            var fullPath = Path.GetFullPath(filePath);
            var info = new FileInfo(fullPath);
            if (!info.Exists || info.Length > MaxReadableFileBytes)
            {
                return null;
            }

            var lastWriteUtc = info.LastWriteTimeUtc;
            var length = info.Length;

            lock (_cacheLock)
            {
                if (_fileCache.TryGetValue(fullPath, out var cached) &&
                    cached.LastWriteTimeUtc == lastWriteUtc &&
                    cached.Length == length)
                {
                    return cached.Lines;
                }
            }

            var linesList = new List<string>();
            using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            {
                while (reader.ReadLine() is { } line)
                {
                    linesList.Add(line);
                }
            }

            var lines = linesList.ToArray();
            lock (_cacheLock)
            {
                if (_fileCache.Count >= MaxCachedFiles && !_fileCache.ContainsKey(fullPath))
                {
                    var oldestKey = _fileCache.Keys.FirstOrDefault();
                    if (oldestKey is not null)
                    {
                        _fileCache.Remove(oldestKey);
                    }
                }

                _fileCache[fullPath] = new CachedFileLines(lastWriteUtc, length, lines);
            }

            return lines;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    public SourceAttributePeek? PeekAttribute(string? startTagText, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(startTagText) || string.IsNullOrWhiteSpace(propertyName))
        {
            return null;
        }

        var span = startTagText.AsSpan();
        var i = 0;

        // Skip leading whitespace and opening '<'.
        while (i < span.Length && char.IsWhiteSpace(span[i]))
        {
            i++;
        }

        if (i >= span.Length || span[i] != '<')
        {
            return null;
        }

        i++;

        // Skip tag name.
        while (i < span.Length && !char.IsWhiteSpace(span[i]) && span[i] != '>' && span[i] != '/')
        {
            i++;
        }

        var isTargetAttached = propertyName.Contains('.', StringComparison.Ordinal);

        while (i < span.Length)
        {
            while (i < span.Length && char.IsWhiteSpace(span[i]))
            {
                i++;
            }

            if (i >= span.Length || span[i] == '>' || span[i] == '/')
            {
                break;
            }

            // Skip XML comments inside edge-case malformed inputs.
            if (StartsWith(span, i, "<!--"))
            {
                var commentEnd = IndexOf(span, i + 4, "-->");
                if (commentEnd < 0)
                {
                    break;
                }

                i = commentEnd + 3;
                continue;
            }

            var nameStart = i;
            while (i < span.Length && !char.IsWhiteSpace(span[i]) && span[i] != '=' && span[i] != '>' && span[i] != '/')
            {
                i++;
            }

            if (i == nameStart)
            {
                i++;
                continue;
            }

            var attrName = span[nameStart..i].ToString();

            while (i < span.Length && char.IsWhiteSpace(span[i]))
            {
                i++;
            }

            if (i >= span.Length || span[i] != '=')
            {
                continue;
            }

            i++;
            while (i < span.Length && char.IsWhiteSpace(span[i]))
            {
                i++;
            }

            if (i >= span.Length)
            {
                break;
            }

            string rawValue;
            var quote = span[i];
            if (quote is '"' or '\'')
            {
                i++;
                var valStart = i;
                while (i < span.Length && span[i] != quote)
                {
                    i++;
                }

                rawValue = span[valStart..i].ToString();
                if (i < span.Length)
                {
                    i++;
                }
            }
            else
            {
                var valStart = i;
                while (i < span.Length && !char.IsWhiteSpace(span[i]) && span[i] != '>' && span[i] != '/')
                {
                    i++;
                }

                rawValue = span[valStart..i].ToString();
            }

            if (AttributeNameMatches(attrName, propertyName, isTargetAttached))
            {
                var trimmed = rawValue.TrimStart();
                var isMarkup = trimmed.StartsWith('{') && !trimmed.StartsWith("{}", StringComparison.Ordinal);
                return new SourceAttributePeek(attrName, rawValue, isMarkup);
            }
        }

        return null;
    }

    private static string? ExtractStartTagText(IReadOnlyList<string> allLines, int lineNumber, int linePosition)
    {
        var startLineIndex = lineNumber - 1;
        var firstLine = allLines[startLineIndex];
        var tagStartCol = FindTagStartColumn(firstLine, linePosition);
        if (tagStartCol < 0)
        {
            return null;
        }

        var builder = new StringBuilder();
        var maxLineIndex = Math.Min(allLines.Count - 1, startLineIndex + MaxStartTagLines - 1);
        var quoteChar = '\0';
        var inComment = false;

        for (var lineIndex = startLineIndex; lineIndex <= maxLineIndex; lineIndex++)
        {
            var line = allLines[lineIndex];
            var col = lineIndex == startLineIndex ? tagStartCol : 0;

            if (lineIndex > startLineIndex)
            {
                builder.Append('\n');
            }

            var lineSpan = line.AsSpan();
            while (col < lineSpan.Length)
            {
                if (inComment)
                {
                    var commentEnd = IndexOf(lineSpan, col, "-->");
                    if (commentEnd < 0)
                    {
                        builder.Append(lineSpan[col..]);
                        col = lineSpan.Length;
                        break;
                    }

                    builder.Append(lineSpan[col..(commentEnd + 3)]);
                    col = commentEnd + 3;
                    inComment = false;
                    continue;
                }

                var ch = lineSpan[col];
                if (quoteChar != '\0')
                {
                    builder.Append(ch);
                    if (ch == quoteChar)
                    {
                        quoteChar = '\0';
                    }

                    col++;
                    continue;
                }

                if (StartsWith(lineSpan, col, "<!--"))
                {
                    builder.Append("<!--");
                    col += 4;
                    inComment = true;
                    continue;
                }

                if (ch is '"' or '\'')
                {
                    quoteChar = ch;
                    builder.Append(ch);
                    col++;
                    continue;
                }

                builder.Append(ch);
                if (ch == '>')
                {
                    return NormalizeStartTagIndentation(builder.ToString());
                }

                col++;
            }
        }

        return null;
    }

    private static bool IsXamlFile(string filePath)
    {
        return filePath.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase) ||
               filePath.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeStartTagIndentation(string tagText)
    {
        var lines = tagText.Split('\n');
        if (lines.Length <= 1)
        {
            return tagText;
        }

        var minIndent = int.MaxValue;
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var ws = CountLeadingWhitespace(line);
            if (ws < minIndent)
            {
                minIndent = ws;
            }
        }

        if (minIndent is int.MaxValue or <= 2)
        {
            return tagText;
        }

        var stripCount = minIndent - 2;
        var builder = new StringBuilder(tagText.Length);
        builder.Append(lines[0]);
        for (var i = 1; i < lines.Length; i++)
        {
            builder.Append('\n');
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var toStrip = Math.Min(stripCount, CountLeadingWhitespace(line));
            builder.Append(line.AsSpan(toStrip));
        }

        return builder.ToString();
    }

    private static int CountLeadingWhitespace(string line)
    {
        var count = 0;
        while (count < line.Length && char.IsWhiteSpace(line[count]))
        {
            count++;
        }

        return count;
    }

    private static int FindTagStartColumn(string line, int linePosition)
    {
        if (linePosition > 0)
        {
            var zeroBased = Math.Min(linePosition - 1, line.Length - 1);
            if (zeroBased >= 0 && line[zeroBased] == '<')
            {
                return zeroBased;
            }

            for (var i = zeroBased; i >= 0; i--)
            {
                if (line[i] == '<')
                {
                    return i;
                }
            }
        }

        return line.IndexOf('<');
    }

    private static bool AttributeNameMatches(string attrName, string propertyName, bool isTargetAttached)
    {
        if (string.Equals(attrName, propertyName, StringComparison.Ordinal))
        {
            return true;
        }

        if (isTargetAttached && attrName.Contains(':', StringComparison.Ordinal))
        {
            var colonIndex = attrName.IndexOf(':');
            if (colonIndex >= 0 &&
                colonIndex + 1 < attrName.Length &&
                string.Equals(attrName[(colonIndex + 1)..], propertyName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool StartsWith(ReadOnlySpan<char> span, int index, string value)
    {
        return index + value.Length <= span.Length &&
               span.Slice(index, value.Length).SequenceEqual(value.AsSpan());
    }

    private static int IndexOf(ReadOnlySpan<char> span, int startIndex, string value)
    {
        var relative = span[startIndex..].IndexOf(value.AsSpan(), StringComparison.Ordinal);
        return relative < 0 ? -1 : startIndex + relative;
    }
}
