namespace OpenDevTools.Avalonia.Services.AiExport;

/// <summary>
/// Safe Markdown fencing and surrogate-aware truncation helpers for exported diagnostic text.
/// </summary>
internal static class MarkdownFence
{
    public static string InlineCode(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "``";
        }

        var flattened = text.ReplaceLineEndings(" ↵ ");
        var maxRun = GetLongestBacktickRun(flattened);
        var fenceLen = maxRun + 1;
        var fence = new string('`', fenceLen);
        var needsPadding = flattened[0] == '`' || flattened[^1] == '`' || (flattened[0] == ' ' && flattened[^1] == ' ');
        return needsPadding ? $"{fence} {flattened} {fence}" : $"{fence}{flattened}{fence}";
    }

    public static string CodeBlock(string code, string language = "")
    {
        var maxRun = GetLongestBacktickRun(code);
        var fenceLen = Math.Max(3, maxRun + 1);
        var fence = new string('`', fenceLen);
        var normalized = code.ReplaceLineEndings("\n").TrimEnd('\n');
        return string.IsNullOrEmpty(language)
            ? $"{fence}\n{normalized}\n{fence}"
            : $"{fence}{language}\n{normalized}\n{fence}";
    }

    public static string TruncateWithMarker(string text, int maxCharacters)
    {
        if (maxCharacters <= 0)
        {
            return string.Empty;
        }

        if (text.Length <= maxCharacters)
        {
            return text;
        }

        var omittedEstimate = text.Length - maxCharacters;
        var marker = BuildOmittedCharsMarker(omittedEstimate);
        if (maxCharacters <= marker.Length + 4)
        {
            return text.TruncateUtf16(maxCharacters);
        }

        var prefixLimit = maxCharacters - marker.Length;
        var prefix = text.TruncateUtf16(prefixLimit);
        var actualOmitted = text.Length - prefix.Length;
        marker = BuildOmittedCharsMarker(actualOmitted);
        if (prefix.Length + marker.Length > maxCharacters)
        {
            prefix = text.TruncateUtf16(Math.Max(0, maxCharacters - marker.Length));
            actualOmitted = text.Length - prefix.Length;
            marker = BuildOmittedCharsMarker(actualOmitted);
        }

        return string.Concat(prefix, marker);
    }

    public static string TruncateMiddleWithMarker(string text, int maxCharacters)
    {
        if (maxCharacters <= 0)
        {
            return string.Empty;
        }

        if (text.Length <= maxCharacters)
        {
            return text;
        }

        var probeMarker = BuildOmittedCharsMarker(text.Length);
        if (maxCharacters <= probeMarker.Length + 12)
        {
            return TruncateWithMarker(text, maxCharacters);
        }

        var available = maxCharacters - probeMarker.Length;
        var headLen = (int)(available * 0.68);
        var tailLen = Math.Max(0, available - headLen);

        var head = text.TruncateUtf16(headLen);
        var tailStart = Math.Max(head.Length, text.Length - tailLen);
        if (tailStart < text.Length && char.IsLowSurrogate(text[tailStart]))
        {
            tailStart++;
        }

        var omitted = tailStart - head.Length;
        if (omitted <= 0)
        {
            return text;
        }

        var marker = BuildOmittedCharsMarker(omitted);
        return string.Concat(head, marker, text.AsSpan(tailStart));
    }

    private static string BuildOmittedCharsMarker(int omittedChars)
    {
        return $"... (+{Humanizer.HumanizeNumber(Math.Max(1, omittedChars))} chars)";
    }

    private static int GetLongestBacktickRun(string text)
    {
        var maxRun = 0;
        var current = 0;
        foreach (var ch in text)
        {
            if (ch == '`')
            {
                current++;
                if (current > maxRun)
                {
                    maxRun = current;
                }
            }
            else
            {
                current = 0;
            }
        }

        return maxRun;
    }
}
