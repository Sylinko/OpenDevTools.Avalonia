namespace OpenDevTools.Avalonia.Services.AiExport;

/// <summary>
/// Fast, allocation-free script-aware token estimator for LLM context budgeting.
/// </summary>
internal static class AiTokenEstimator
{
    public static int EstimateTokens(string? text)
    {
        return string.IsNullOrEmpty(text) ? 0 : EstimateTokens(text.AsSpan());
    }

    public static int EstimateTokens(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return 0;
        }

        var estimate = 0.0;
        foreach (var ch in text)
        {
            if (ch >= '\u2E80' || char.IsSurrogate(ch))
            {
                estimate += 0.67;
            }
            else if (ch is '<' or '>' or '{' or '}' or '[' or ']' or '(' or ')' or '=' or '"' or '\'' or ':' or ';' or '/' or '\\' or '.' or ',')
            {
                estimate += 0.40;
            }
            else
            {
                estimate += 0.25;
            }
        }

        return (int)Math.Ceiling(estimate);
    }
}
