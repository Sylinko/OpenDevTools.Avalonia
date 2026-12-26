using System.Text;

namespace OpenDevTools.Avalonia.Services.Console;

internal enum ConsoleFilterChipKind
{
    Level,
    Source,
    Category,
    Property,
}

internal sealed record ConsoleFilterChip(
    ConsoleFilterChipKind Kind,
    string Key,
    string Value,
    bool IsExclude
)
{
    public string DisplayText
    {
        get
        {
            var prefix = IsExclude ? "NOT " : string.Empty;
            return Kind switch
            {
                ConsoleFilterChipKind.Level => $"{prefix}level:{Value}",
                ConsoleFilterChipKind.Source => $"{prefix}source:{Value}",
                ConsoleFilterChipKind.Category => $"{prefix}cat:{Value}",
                ConsoleFilterChipKind.Property => string.IsNullOrEmpty(Value) ? $"{prefix}prop:{Key}" : $"{prefix}{Key}={Value}",
                _ => Value,
            };
        }
    }
}

internal sealed class ConsoleLogQuery
{
    private readonly FilterMatcher? _regexMatcher;
    private readonly List<QueryClause> _clauses;
    private readonly bool _useCaseSensitive;
    private readonly bool _useWholeWord;

    internal ConsoleLogQuery(
        FilterMatcher? regexMatcher,
        List<QueryClause> clauses,
        bool useCaseSensitive,
        bool useWholeWord)
    {
        _regexMatcher = regexMatcher;
        _clauses = clauses;
        _useCaseSensitive = useCaseSensitive;
        _useWholeWord = useWholeWord;
    }

    public bool MatchesNonLevel(DevToolsLogRecord record)
    {
        if (_regexMatcher is not null)
        {
            if (_regexMatcher.HasActiveFilter && !MatchesRegex(record, _regexMatcher))
            {
                return false;
            }
        }

        foreach (var clause in _clauses)
        {
            if (clause.Kind == QueryClauseKind.Level)
            {
                continue;
            }

            var matched = EvaluateClause(record, clause, _useCaseSensitive, _useWholeWord);
            if (clause.IsNegated ? matched : !matched)
            {
                return false;
            }
        }

        return true;
    }

    public bool MatchesLevelClauses(DevToolsLogRecord record)
    {
        foreach (var clause in _clauses)
        {
            if (clause.Kind != QueryClauseKind.Level)
            {
                continue;
            }

            var matched = EvaluateLevelClause(record.Level, clause);
            if (clause.IsNegated ? matched : !matched)
            {
                return false;
            }
        }

        return true;
    }

    public bool Matches(DevToolsLogRecord record) => MatchesNonLevel(record) && MatchesLevelClauses(record);

    private static bool MatchesRegex(DevToolsLogRecord record, FilterMatcher matcher)
    {
        if (matcher.Matches(record.Message) ||
            matcher.Matches(record.Source) ||
            matcher.Matches(record.Category))
        {
            return true;
        }

        if (record.Exception is { } ex &&
            (matcher.Matches(ex.GetType().Name) || matcher.Matches(ex.Message)))
        {
            return true;
        }

        if (record.Properties is { } props)
        {
            // Avoid IEnumerator<T> heap allocation on IReadOnlyList<T> in hot filter/find paths.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < props.Count; i++)
            {
                var prop = props[i];
                if (matcher.Matches(prop.Key) ||
                    matcher.Matches(AvaloniaLogMessageFormatter.SafeFormatValue(prop.Value)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool EvaluateClause(DevToolsLogRecord record, QueryClause clause, bool caseSensitive, bool wholeWord)
    {
        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return clause.Kind switch
        {
            QueryClauseKind.Text => MatchesAnyField(record, clause.Value, comparison, wholeWord),
            QueryClauseKind.Source => clause.IsExactChip
                ? string.Equals(record.Source, clause.Value, StringComparison.OrdinalIgnoreCase)
                : Contains(record.Source, clause.Value, comparison, wholeWord),
            QueryClauseKind.Category => clause.IsExactChip
                ? string.Equals(record.Category, clause.Value, StringComparison.OrdinalIgnoreCase)
                : Contains(record.Category, clause.Value, comparison, wholeWord),
            QueryClauseKind.Property => MatchesProperty(record, clause.Key, clause.Value, comparison, clause.IsExactChip),
            QueryClauseKind.Has => clause.Value.ToLowerInvariant() switch
            {
                "exception" or "ex" or "err" => record.Exception is not null,
                "props" or "properties" => record.Properties is { Count: > 0 },
                "visual" or "element" => record.VisualSource is { } wr && wr.TryGetTarget(out _),
                _ => false,
            },
            QueryClauseKind.Level => EvaluateLevelClause(record.Level, clause),
            _ => true,
        };
    }

    private static bool EvaluateLevelClause(DevToolsLogLevel level, QueryClause clause)
    {
        if (!TryParseLevel(clause.Value, out var target, out var isAtLeast))
        {
            return false;
        }

        return isAtLeast ? level >= target : level == target;
    }

    private static bool MatchesAnyField(DevToolsLogRecord record, string term, StringComparison comparison, bool wholeWord)
    {
        if (Contains(record.Message, term, comparison, wholeWord) ||
            Contains(record.Source, term, comparison, wholeWord) ||
            Contains(record.Category, term, comparison, wholeWord))
        {
            return true;
        }

        if (record.Exception is { } ex &&
            (Contains(ex.GetType().Name, term, comparison, wholeWord) ||
                Contains(ex.Message, term, comparison, wholeWord)))
        {
            return true;
        }

        if (record.Properties is { } props)
        {
            // Avoid IEnumerator<T> heap allocation on IReadOnlyList<T> in hot filter/find paths.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < props.Count; i++)
            {
                var prop = props[i];
                if (Contains(prop.Key, term, comparison, wholeWord) ||
                    Contains(AvaloniaLogMessageFormatter.SafeFormatValue(prop.Value), term, comparison, wholeWord))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool MatchesProperty(
        DevToolsLogRecord record,
        string key,
        string value,
        StringComparison comparison,
        bool isExactChip)
    {
        if (record.Properties is not { Count: > 0 } props)
        {
            return false;
        }

        // Avoid IEnumerator<T> heap allocation on IReadOnlyList<T> in hot filter/find paths.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < props.Count; i++)
        {
            var prop = props[i];
            var keyMatches = isExactChip ? string.Equals(prop.Key, key, StringComparison.OrdinalIgnoreCase) : prop.Key.Contains(key, comparison);
            if (!keyMatches)
            {
                continue;
            }

            if (string.IsNullOrEmpty(value))
            {
                return true;
            }

            var formatted = AvaloniaLogMessageFormatter.SafeFormatValue(prop.Value);
            var valueMatches = isExactChip ? string.Equals(formatted, value, comparison) : formatted.Contains(value, comparison);
            if (valueMatches)
            {
                return true;
            }
        }

        return false;
    }

    private static bool Contains(string? source, string term, StringComparison comparison, bool wholeWord)
    {
        if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(term))
        {
            return false;
        }

        if (!wholeWord)
        {
            return source.Contains(term, comparison);
        }

        var index = 0;
        while ((index = source.IndexOf(term, index, comparison)) >= 0)
        {
            var beforeOk = index == 0 || !IsWordChar(source[index - 1]);
            var afterIndex = index + term.Length;
            var afterOk = afterIndex == source.Length || !IsWordChar(source[afterIndex]);
            if (beforeOk && afterOk)
            {
                return true;
            }

            index++;
        }

        return false;
    }

    private static bool IsWordChar(char ch) => char.IsLetterOrDigit(ch) || ch == '_';

    internal static bool TryParseLevel(string value, out DevToolsLogLevel level, out bool isAtLeast)
    {
        isAtLeast = false;
        var span = value.AsSpan().Trim();
        if (span.StartsWith(">="))
        {
            isAtLeast = true;
            span = span[2..].Trim();
        }
        else if (span.EndsWith("+"))
        {
            isAtLeast = true;
            span = span[..^1].Trim();
        }

        switch (span.ToString().ToLowerInvariant())
        {
            case "vrb" or "verb" or "verbose" or "trace":
                level = DevToolsLogLevel.Verbose;
                return true;
            case "dbg" or "debug":
                level = DevToolsLogLevel.Debug;
                return true;
            case "inf" or "info" or "information":
                level = DevToolsLogLevel.Information;
                return true;
            case "wrn" or "warn" or "warning":
                level = DevToolsLogLevel.Warning;
                return true;
            case "err" or "error":
                level = DevToolsLogLevel.Error;
                return true;
            case "ftl" or "fatal" or "crit" or "critical":
                level = DevToolsLogLevel.Fatal;
                return true;
            default:
                level = DevToolsLogLevel.Information;
                return false;
        }
    }

    internal enum QueryClauseKind
    {
        Text,
        Source,
        Category,
        Level,
        Property,
        Has,
    }

    internal readonly record struct QueryClause(
        QueryClauseKind Kind,
        string Key,
        string Value,
        bool IsNegated,
        bool IsExactChip = false
    );
}

internal static class ConsoleLogQueryParser
{
    public static ConsoleLogQuery Parse(
        string? text,
        bool useCaseSensitive,
        bool useWholeWord,
        bool useRegex,
        IReadOnlyList<ConsoleFilterChip>? chips = null,
        FilterMatcher? regexMatcher = null)
    {
        var clauses = new List<ConsoleLogQuery.QueryClause>();

        if (chips is { Count: > 0 })
        {
            foreach (var chip in chips)
            {
                var kind = chip.Kind switch
                {
                    ConsoleFilterChipKind.Level => ConsoleLogQuery.QueryClauseKind.Level,
                    ConsoleFilterChipKind.Source => ConsoleLogQuery.QueryClauseKind.Source,
                    ConsoleFilterChipKind.Category => ConsoleLogQuery.QueryClauseKind.Category,
                    ConsoleFilterChipKind.Property => ConsoleLogQuery.QueryClauseKind.Property,
                    _ => ConsoleLogQuery.QueryClauseKind.Text,
                };
                clauses.Add(new ConsoleLogQuery.QueryClause(kind, chip.Key, chip.Value, chip.IsExclude, IsExactChip: true));
            }
        }

        FilterMatcher? activeRegex = null;
        if (useRegex && !string.IsNullOrEmpty(text))
        {
            activeRegex = regexMatcher ?? new FilterMatcher();
            if (!ReferenceEquals(activeRegex, regexMatcher))
            {
                activeRegex.ApplyState(new FilterMatcherState(text, useCaseSensitive, useWholeWord, true), notify: false);
            }
        }
        else if (!string.IsNullOrWhiteSpace(text))
        {
            foreach (var rawToken in Tokenize(text))
            {
                if (rawToken.Length == 0)
                {
                    continue;
                }

                var isNegated = false;
                var token = rawToken;
                if (token.Length > 1 && token[0] == '-')
                {
                    isNegated = true;
                    token = token[1..];
                }

                var colonIndex = token.IndexOf(':');
                if (colonIndex > 0 && colonIndex < token.Length - 1)
                {
                    var key = token[..colonIndex].ToLowerInvariant();
                    var val = Unquote(token[(colonIndex + 1)..]);
                    switch (key)
                    {
                        case "source" or "src":
                            clauses.Add(new ConsoleLogQuery.QueryClause(ConsoleLogQuery.QueryClauseKind.Source, string.Empty, val, isNegated));
                            continue;
                        case "cat" or "category" or "area":
                            clauses.Add(new ConsoleLogQuery.QueryClause(ConsoleLogQuery.QueryClauseKind.Category, string.Empty, val, isNegated));
                            continue;
                        case "level" or "lvl":
                            clauses.Add(new ConsoleLogQuery.QueryClause(ConsoleLogQuery.QueryClauseKind.Level, string.Empty, val, isNegated));
                            continue;
                        case "has":
                            clauses.Add(new ConsoleLogQuery.QueryClause(ConsoleLogQuery.QueryClauseKind.Has, string.Empty, val, isNegated));
                            continue;
                        case "prop" or "property":
                            var eqIndex = val.IndexOf('=');
                            if (eqIndex > 0)
                            {
                                var propKey = val[..eqIndex].Trim();
                                var propVal = Unquote(val[(eqIndex + 1)..]);
                                clauses.Add(new ConsoleLogQuery.QueryClause(ConsoleLogQuery.QueryClauseKind.Property, propKey, propVal, isNegated));
                            }
                            else
                            {
                                clauses.Add(new ConsoleLogQuery.QueryClause(ConsoleLogQuery.QueryClauseKind.Property, val, string.Empty, isNegated));
                            }

                            continue;
                    }
                }

                clauses.Add(new ConsoleLogQuery.QueryClause(ConsoleLogQuery.QueryClauseKind.Text, string.Empty, Unquote(token), isNegated));
            }
        }

        // Preserve any Regex validation error flag on caller's matcher.
        if (useRegex && regexMatcher is not null && !string.IsNullOrEmpty(text))
        {
            _ = regexMatcher.Matches(string.Empty);
        }

        return new ConsoleLogQuery(activeRegex, clauses, useCaseSensitive, useWholeWord);
    }

    private static List<string> Tokenize(string input)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (ch == '\\' && i + 1 < input.Length && input[i + 1] == '"')
            {
                current.Append('"');
                i++;
            }
            else if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(ch);
            }
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }

    private static string Unquote(string value)
    {
        if (value is ['"', _, ..] && value[^1] == '"')
        {
            return value[1..^1];
        }

        return value;
    }
}
