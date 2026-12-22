using System.Buffers;

namespace OpenDevTools.Avalonia.Common;

internal sealed class CaptureFilter
{
    private static readonly char[] LineSeparators = ['\r', '\n'];
    private static readonly char[] InlineTokenSeparators = [',', ';'];
    private static readonly char[] SanitizedRuleCharacters = [',', ';', '#', '\r', '\n'];

    private readonly string[] _includes;
    private readonly string[] _excludes;

    private CaptureFilter(string[] includes, string[] excludes)
    {
        _includes = includes;
        _excludes = excludes;
    }

    public static CaptureFilter Empty { get; } = new([], []);

    public bool IsEmpty => _includes.Length == 0 && _excludes.Length == 0;

    public static CaptureFilter Parse(string? rawPattern)
    {
        if (string.IsNullOrWhiteSpace(rawPattern))
        {
            return Empty;
        }

        List<string>? includes = null;
        HashSet<string>? includeSet = null;
        List<string>? excludes = null;
        HashSet<string>? excludeSet = null;

        foreach (var (isExclude, pattern) in EnumerateTokens(rawPattern))
        {
            if (isExclude)
            {
                excludeSet ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (excludeSet.Add(pattern))
                {
                    excludes ??= [];
                    excludes.Add(pattern);
                }
            }
            else
            {
                includeSet ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (includeSet.Add(pattern))
                {
                    includes ??= [];
                    includes.Add(pattern);
                }
            }
        }

        if (includes is null && excludes is null)
        {
            return Empty;
        }

        return new CaptureFilter(
            includes is null ? [] : [.. includes],
            excludes is null ? [] : [.. excludes]);
    }

    public bool RulesEqual(CaptureFilter other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return RuleSetsEqual(_includes, other._includes) && RuleSetsEqual(_excludes, other._excludes);
    }

    public bool IsAllowed(ReadOnlySpan<char> primary, ReadOnlySpan<char> secondary = default, ReadOnlySpan<char> tertiary = default)
    {
        if (IsEmpty)
        {
            return true;
        }

        foreach (var exclude in _excludes)
        {
            var pattern = exclude.AsSpan();
            if (MatchesAny(pattern, primary, secondary, tertiary))
            {
                return false;
            }
        }

        if (_includes.Length == 0)
        {
            return true;
        }

        foreach (var include in _includes)
        {
            var pattern = include.AsSpan();
            if (MatchesAny(pattern, primary, secondary, tertiary))
            {
                return true;
            }
        }

        return false;
    }

    public bool IsAllowedPair(ReadOnlySpan<char> prefix, char separator, ReadOnlySpan<char> suffix)
    {
        if (IsEmpty)
        {
            return true;
        }

        if (prefix.IsEmpty)
        {
            return IsAllowed(suffix);
        }

        if (suffix.IsEmpty)
        {
            return IsAllowed(prefix);
        }

        var totalLength = prefix.Length + 1 + suffix.Length;
        char[]? rented = null;
        Span<char> combined = totalLength <= 256 ? stackalloc char[256] : (rented = ArrayPool<char>.Shared.Rent(totalLength));
        try
        {
            prefix.CopyTo(combined);
            combined[prefix.Length] = separator;
            suffix.CopyTo(combined[(prefix.Length + 1)..]);
            return IsAllowed(suffix, prefix, combined[..totalLength]);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<char>.Shared.Return(rented);
            }
        }
    }

    public static bool MatchesGlob(ReadOnlySpan<char> text, ReadOnlySpan<char> pattern)
    {
        var textIndex = 0;
        var patternIndex = 0;
        var starIndex = -1;
        var matchIndex = 0;

        while (textIndex < text.Length)
        {
            if (patternIndex < pattern.Length &&
                (pattern[patternIndex] == '?' ||
                    char.ToUpperInvariant(pattern[patternIndex]) == char.ToUpperInvariant(text[textIndex])))
            {
                textIndex++;
                patternIndex++;
            }
            else if (patternIndex < pattern.Length && pattern[patternIndex] == '*')
            {
                starIndex = patternIndex;
                matchIndex = textIndex;
                patternIndex++;
            }
            else if (starIndex >= 0)
            {
                patternIndex = starIndex + 1;
                matchIndex++;
                textIndex = matchIndex;
            }
            else
            {
                return false;
            }
        }

        while (patternIndex < pattern.Length && pattern[patternIndex] == '*')
        {
            patternIndex++;
        }

        return patternIndex == pattern.Length;
    }

    public static string AppendExclude(string? existingRaw, string pattern)
    {
        var normalizedExisting = NormalizeNewlinesTrimEnd(existingRaw);
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return normalizedExisting;
        }

        var trimmedPattern = pattern.Trim();
        while (trimmedPattern.Length > 0 && trimmedPattern[0] is '-' or '!')
        {
            trimmedPattern = trimmedPattern[1..].Trim();
        }

        if (trimmedPattern.Length == 0)
        {
            return normalizedExisting;
        }

        var sanitizedPattern = SanitizeRulePattern(trimmedPattern);
        var excludeToken = $"-{sanitizedPattern}";
        if (normalizedExisting.Length == 0)
        {
            return excludeToken;
        }

        foreach (var (isExclude, existingPattern) in EnumerateTokens(existingRaw))
        {
            if (isExclude && string.Equals(existingPattern, sanitizedPattern, StringComparison.OrdinalIgnoreCase))
            {
                return normalizedExisting;
            }
        }

        return $"{normalizedExisting}\n{excludeToken}";
    }

    private static IEnumerable<(bool IsExclude, string Pattern)> EnumerateTokens(string? rawPattern)
    {
        if (string.IsNullOrWhiteSpace(rawPattern))
        {
            yield break;
        }

        foreach (var rawLine in rawPattern.Split(LineSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            var commentIndex = rawLine.IndexOf('#');
            var line = (commentIndex >= 0 ? rawLine[..commentIndex] : rawLine).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            foreach (var part in line.Split(InlineTokenSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (part[0] is '-' or '!')
                {
                    var pattern = part[1..].Trim();
                    if (pattern.Length > 0)
                    {
                        yield return (true, pattern);
                    }
                }
                else
                {
                    yield return (false, part);
                }
            }
        }
    }

    private static string NormalizeNewlinesTrimEnd(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').TrimEnd('\n');
    }

    private static string SanitizeRulePattern(string pattern)
    {
        if (pattern.IndexOfAny(SanitizedRuleCharacters) < 0)
        {
            return pattern;
        }

        return string.Create(
            pattern.Length,
            pattern,
            static (destination, source) =>
            {
                for (var i = 0; i < source.Length; i++)
                {
                    var ch = source[i];
                    destination[i] = ch is ',' or ';' or '#' or '\r' or '\n' ? '?' : ch;
                }
            });
    }

    private static bool RuleSetsEqual(string[] left, string[] right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        if (left.Length == 0)
        {
            return true;
        }

        foreach (var item in left)
        {
            var found = false;
            foreach (var candidate in right)
            {
                if (string.Equals(item, candidate, StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private static bool MatchesAny(
        ReadOnlySpan<char> pattern,
        ReadOnlySpan<char> primary,
        ReadOnlySpan<char> secondary,
        ReadOnlySpan<char> tertiary)
    {
        if (MatchesGlob(primary, pattern))
        {
            return true;
        }

        if (!secondary.IsEmpty && MatchesGlob(secondary, pattern))
        {
            return true;
        }

        return !tertiary.IsEmpty && MatchesGlob(tertiary, pattern);
    }
}
