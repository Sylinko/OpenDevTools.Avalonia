namespace OpenDevTools.Avalonia.Common;

internal static class DoubleExtensions
{
    public static double FiniteOrDefault(this double value, double defaultValue = 0d)
    {
        return double.IsFinite(value) ? value : defaultValue;
    }

    public static double FiniteClamp(this double value, double defaultValue, double min, double max)
    {
        return Math.Clamp(value.FiniteOrDefault(defaultValue), min, max);
    }
}

internal static class StringUtilities
{
    /// <summary>
    /// Returns a prefix within a hard UTF-16 limit, backing off rather than splitting a surrogate pair.
    /// </summary>
    public static string TruncateUtf16(this string text, int maximumCharacters)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumCharacters);
        if (text.Length <= maximumCharacters)
        {
            return text;
        }

        var end = maximumCharacters;
        if (end > 0 && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]))
        {
            end--;
        }

        return text[..end];
    }
}
