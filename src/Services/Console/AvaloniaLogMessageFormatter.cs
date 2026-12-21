using System.Text;

namespace OpenDevTools.Avalonia.Services.Console;

internal readonly record struct FormattedAvaloniaLog(
    string Message,
    IReadOnlyList<KeyValuePair<string, object?>>? Properties,
    Exception? Exception
);

internal static class AvaloniaLogMessageFormatter
{
    internal const int MaxPropertyValueLength = 4096;
    internal const int MaxPropertyCount = 128;
    internal const string TruncatedPropertiesKey = "_truncatedProperties";

    public static FormattedAvaloniaLog Format(string messageTemplate, object?[]? propertyValues)
    {
        if (propertyValues is null || propertyValues.Length == 0)
        {
            return new FormattedAvaloniaLog(UnescapeBraces(messageTemplate), null, null);
        }

        var builder = new StringBuilder(messageTemplate.Length + (propertyValues.Length * 16));
        var properties = new List<KeyValuePair<string, object?>>(propertyValues.Length);
        Exception? exception = null;
        var valueIndex = 0;

        for (var i = 0; i < messageTemplate.Length; i++)
        {
            var ch = messageTemplate[i];
            if (ch == '{')
            {
                if (i + 1 < messageTemplate.Length && messageTemplate[i + 1] == '{')
                {
                    builder.Append('{');
                    i++;
                    continue;
                }

                var closeIndex = messageTemplate.IndexOf('}', i + 1);
                if (closeIndex > i)
                {
                    var token = messageTemplate.AsSpan(i + 1, closeIndex - i - 1);
                    if (TryParsePlaceholder(token, out var propertyName, out var format))
                    {
                        if (valueIndex < propertyValues.Length)
                        {
                            var rawValue = propertyValues[valueIndex++];
                            if (exception is null && rawValue is Exception ex)
                            {
                                exception = ex;
                            }

                            var displayName = propertyName.Length > 0 ? propertyName.ToString() : $"arg{properties.Count}";
                            var formattedText = FormatValue(rawValue, format);
                            var capturedValue = IsPreservedScalar(rawValue) ? rawValue
                                : format.IsEmpty ? formattedText
                                : SafeFormatValue(rawValue);
                            properties.Add(new KeyValuePair<string, object?>(displayName, capturedValue));
                            builder.Append(formattedText);
                        }
                        else
                        {
                            builder.Append('{');
                            builder.Append(token);
                            builder.Append('}');
                        }

                        i = closeIndex;
                        continue;
                    }
                }

                builder.Append('{');
            }
            else if (ch == '}' && i + 1 < messageTemplate.Length && messageTemplate[i + 1] == '}')
            {
                builder.Append('}');
                i++;
            }
            else
            {
                builder.Append(ch);
            }
        }

        while (valueIndex < propertyValues.Length)
        {
            var extra = propertyValues[valueIndex++];
            if (exception is null && extra is Exception ex)
            {
                exception = ex;
            }

            var capturedExtra = IsPreservedScalar(extra) ? extra : SafeFormatValue(extra);
            properties.Add(new KeyValuePair<string, object?>($"arg{properties.Count}", capturedExtra));
        }

        return new FormattedAvaloniaLog(
            builder.ToString(),
            properties.Count > 0 ? properties : null,
            exception);
    }

    public static string SafeFormatValue(object? value) => FormatValue(value, ReadOnlySpan<char>.Empty);

    public static bool IsPreservedScalar(object? value) => value switch
    {
        null or string or bool or byte or sbyte or short or ushort or int or uint or long or ulong
            or Int128 or UInt128 or Half or float or double or decimal or char
            or DateTime or DateTimeOffset or TimeSpan or DateOnly or TimeOnly or Guid or Enum
            or Point or Size or Rect or Vector or Thickness or CornerRadius or Color or Matrix
            or PixelPoint or PixelSize or PixelRect or RelativePoint or RelativeRect or GridLength => true,
        Uri uri => uri.GetType() == typeof(Uri),
        _ => false,
    };

    public static string TruncatePropertyString(string value)
    {
        if (value.Length <= MaxPropertyValueLength)
        {
            return value;
        }

        var sliceLength = char.IsHighSurrogate(value[MaxPropertyValueLength - 1]) ? MaxPropertyValueLength - 1 : MaxPropertyValueLength;
        return string.Concat(value.AsSpan(0, sliceLength), "… (truncated, ", value.Length.ToString(CultureInfo.InvariantCulture), " chars)");
    }

    public static object? NormalizePropertyValue(object? value)
    {
        if (value is string str)
        {
            return TruncatePropertyString(str);
        }

        if (IsPreservedScalar(value))
        {
            return value;
        }

        return TruncatePropertyString(SafeFormatValue(value));
    }

    private static bool TryParsePlaceholder(ReadOnlySpan<char> token, out ReadOnlySpan<char> name, out ReadOnlySpan<char> format)
    {
        name = default;
        format = default;

        if (token.IsEmpty)
        {
            return false;
        }

        // Skip leading Serilog destructuring/stringify sigils (@ or $).
        if (token[0] is '@' or '$')
        {
            token = token[1..];
            if (token.IsEmpty)
            {
                return false;
            }
        }

        var colonIndex = token.IndexOf(':');
        if (colonIndex >= 0)
        {
            name = token[..colonIndex].Trim();
            format = token[(colonIndex + 1)..];
        }
        else
        {
            name = token.Trim();
        }

        var commaIndex = name.IndexOf(',');
        if (commaIndex >= 0)
        {
            name = name[..commaIndex].Trim();
        }

        return !name.IsEmpty;
    }

    private static string UnescapeBraces(string template)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        if (!template.Contains("{{", StringComparison.Ordinal) && !template.Contains("}}", StringComparison.Ordinal))
        {
            return template;
        }

        return template.Replace("{{", "{", StringComparison.Ordinal).Replace("}}", "}", StringComparison.Ordinal);
    }

    private static string FormatValue(object? value, ReadOnlySpan<char> format)
    {
        if (value is null)
        {
            return "null";
        }

        if (value is string str)
        {
            return str;
        }

        try
        {
            if (value is IFormattable formattable)
            {
                var formatString = format.IsEmpty ? null : format.ToString();
                return formattable.ToString(formatString, CultureInfo.InvariantCulture);
            }

            return value.ToString() ?? value.GetType().Name;
        }
        catch (Exception ex)
        {
            return $"<{value.GetType().Name}: {ex.Message}>";
        }
    }
}
