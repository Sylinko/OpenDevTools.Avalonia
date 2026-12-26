using System.Collections;
using System.Reflection;
using System.Text;
using OpenDevTools.Avalonia.Inspection.Properties.Collections;

namespace OpenDevTools.Avalonia.Inspection.Properties;

internal static class PropertyPathResolver
{
    public static string FormatPath(IReadOnlyList<PropertyPathSegment> segments)
    {
        if (segments.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (i == 0)
            {
                sb.Append(segment.PathToken);
                continue;
            }

            if (segment.Kind is PropertyPathSegmentKind.Index or PropertyPathSegmentKind.DictionaryKey)
            {
                sb.Append(segment.PathToken);
            }
            else if (segment.Kind == PropertyPathSegmentKind.Auxiliary)
            {
                sb.Append(" \u2192 ");
                sb.Append(segment.DisplayLabel);
            }
            else
            {
                sb.Append('.');
                sb.Append(segment.PathToken);
            }
        }

        return sb.ToString();
    }

    public static string FormatDictionaryKeyToken(object key)
    {
        var text = key switch
        {
            Type type => CollectionAdapterRegistry.FormatKeyDisplay(type),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => key.ToString() ?? string.Empty,
        };
        var escaped = text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        return $"[\"{escaped}\"]";
    }

    public static bool TryResolve(
        object root,
        string rootLabel,
        string pathText,
        out List<(PropertyPathSegment Segment, object Target)> chain,
        out string? error)
    {
        chain = [];
        error = null;

        var trimmed = pathText.Trim();
        var rootSegment = new PropertyPathSegment(PropertyPathSegmentKind.Root, rootLabel, rootLabel);
        chain.Add((rootSegment, root));

        if (string.IsNullOrEmpty(trimmed))
        {
            return true;
        }

        var pos = 0;
        if (TryConsumeRootPrefix(trimmed, rootLabel, root.GetType().Name, out var afterRoot))
        {
            pos = afterRoot;
            if (pos >= trimmed.Length)
            {
                return true;
            }
        }

        var current = root;
        while (pos < trimmed.Length)
        {
            var ch = trimmed[pos];
            if (ch == '.')
            {
                pos++;
                if (pos >= trimmed.Length)
                {
                    error = "Unexpected trailing '.' in path.";
                    return false;
                }

                if (trimmed[pos] == '[')
                {
                    continue;
                }

                if (!TryReadIdentifier(trimmed, ref pos, out var memberName))
                {
                    error = $"Expected property name at position {pos}.";
                    return false;
                }

                if (!TryStepMember(current, memberName, out var nextValue, out var stepError))
                {
                    error = stepError;
                    return false;
                }

                if (nextValue is null)
                {
                    error = $"Member '{memberName}' is null.";
                    return false;
                }

                chain.Add((new PropertyPathSegment(PropertyPathSegmentKind.Property, memberName, memberName), nextValue));
                current = nextValue;
            }
            else if (ch == '[')
            {
                if (!TryParseBracketSegment(trimmed, ref pos, out var bracketKind, out var bracketText, out var parseError))
                {
                    error = parseError;
                    return false;
                }

                if (bracketKind == BracketKind.StringKey)
                {
                    if (!TryStepDictionary(current, bracketText, out var rawKey, out var nextValue, out var stepError))
                    {
                        error = stepError;
                        return false;
                    }

                    if (nextValue is null)
                    {
                        error = $"Entry [\"{bracketText}\"] is null.";
                        return false;
                    }

                    var token = FormatDictionaryKeyToken(rawKey ?? bracketText);
                    chain.Add((new PropertyPathSegment(PropertyPathSegmentKind.DictionaryKey, $"[{bracketText}]", token, rawKey), nextValue));
                    current = nextValue;
                }
                else if (TryParseMultiDimCoordinates(bracketText, out var coords) && current is Array multiArray && multiArray.Rank == coords.Length)
                {
                    if (!AreCoordinatesInBounds(multiArray, coords))
                    {
                        error = $"Coordinates [{bracketText}] are out of range.";
                        return false;
                    }

                    var nextValue = multiArray.GetValue(coords);
                    if (nextValue is null)
                    {
                        error = $"Item [{bracketText}] is null.";
                        return false;
                    }

                    var token = $"[{string.Join(", ", coords)}]";
                    chain.Add((new PropertyPathSegment(PropertyPathSegmentKind.Index, token, token, coords), nextValue));
                    current = nextValue;
                }
                else if (int.TryParse(bracketText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                {
                    if (current is Array { Rank: 1 } oneDimArray && oneDimArray.GetLowerBound(0) != 0)
                    {
                        var lower = oneDimArray.GetLowerBound(0);
                        var upper = oneDimArray.GetUpperBound(0);
                        if (index < lower || index > upper)
                        {
                            error = $"Index [{index}] is out of range ({lower}..{upper}).";
                            return false;
                        }

                        var arrayValue = oneDimArray.GetValue(index);
                        if (arrayValue is null)
                        {
                            error = $"Item [{index}] is null.";
                            return false;
                        }

                        var arrayToken = $"[{index}]";
                        chain.Add((new PropertyPathSegment(PropertyPathSegmentKind.Index, arrayToken, arrayToken, new[] { index }), arrayValue));
                        current = arrayValue;
                        continue;
                    }

                    using var currentAdapter = CollectionAdapterRegistry.TryCreate(current);
                    if (currentAdapter?.Kind == CollectionKind.Map)
                    {
                        if (!TryStepDictionaryWithAdapter(currentAdapter, bracketText, out var rawKey, out var dictValue, out var dictError))
                        {
                            error = dictError;
                            return false;
                        }

                        if (dictValue is null)
                        {
                            error = $"Entry [{bracketText}] is null.";
                            return false;
                        }

                        var dictToken = FormatDictionaryKeyToken(rawKey ?? bracketText);
                        chain.Add((new PropertyPathSegment(PropertyPathSegmentKind.DictionaryKey, $"[{bracketText}]", dictToken, rawKey), dictValue));
                        current = dictValue;
                        continue;
                    }

                    if (!TryStepIndexWithAdapter(current, currentAdapter, index, out var nextValue, out var stepError))
                    {
                        error = stepError;
                        return false;
                    }

                    if (nextValue is null)
                    {
                        error = $"Item [{index}] is null.";
                        return false;
                    }

                    var token = $"[{index}]";
                    chain.Add((new PropertyPathSegment(PropertyPathSegmentKind.Index, token, token, index), nextValue));
                    current = nextValue;
                }
                else if (bracketText.Contains('.', StringComparison.Ordinal))
                {
                    using var currentAdapter = CollectionAdapterRegistry.TryCreate(current);
                    if (currentAdapter?.Kind == CollectionKind.Map)
                    {
                        if (!TryStepDictionaryWithAdapter(currentAdapter, bracketText, out var rawKey, out var mapValue, out var mapError))
                        {
                            error = mapError;
                            return false;
                        }

                        if (mapValue is null)
                        {
                            error = $"Entry [{bracketText}] is null.";
                            return false;
                        }

                        var mapToken = FormatDictionaryKeyToken(rawKey ?? bracketText);
                        chain.Add((new PropertyPathSegment(PropertyPathSegmentKind.DictionaryKey, $"[{bracketText}]", mapToken, rawKey), mapValue));
                        current = mapValue;
                        continue;
                    }

                    if (!TryStepAttachedProperty(current, bracketText, out var attachedProperty, out var nextValue, out var stepError) ||
                        attachedProperty is null)
                    {
                        if (TryStepDictionary(current, bracketText, out var fallbackKey, out var fallbackValue, out _))
                        {
                            if (fallbackValue is null)
                            {
                                error = $"Entry [{bracketText}] is null.";
                                return false;
                            }

                            var fallbackToken = FormatDictionaryKeyToken(fallbackKey ?? bracketText);
                            chain.Add((new PropertyPathSegment(PropertyPathSegmentKind.DictionaryKey, $"[{bracketText}]", fallbackToken, fallbackKey), fallbackValue));
                            current = fallbackValue;
                            continue;
                        }

                        error = stepError;
                        return false;
                    }

                    if (nextValue is null)
                    {
                        error = $"Attached property [{bracketText}] is null.";
                        return false;
                    }

                    var token = $"[{attachedProperty.OwnerType.Name}.{attachedProperty.Name}]";
                    chain.Add((new PropertyPathSegment(
                        PropertyPathSegmentKind.AttachedProperty,
                        token,
                        token,
                        AttachedProperty: attachedProperty), nextValue));
                    current = nextValue;
                }
                else
                {
                    // Fallback: try unquoted dictionary key lookup
                    if (!TryStepDictionary(current, bracketText, out var rawKey, out var nextValue, out var stepError))
                    {
                        error = stepError;
                        return false;
                    }

                    if (nextValue is null)
                    {
                        error = $"Entry [{bracketText}] is null.";
                        return false;
                    }

                    var token = FormatDictionaryKeyToken(rawKey ?? bracketText);
                    chain.Add((new PropertyPathSegment(PropertyPathSegmentKind.DictionaryKey, $"[{bracketText}]", token, rawKey), nextValue));
                    current = nextValue;
                }
            }
            else if (chain.Count == 1)
            {
                // Leading identifier without dot (e.g. user typed "RenderTransform.Children[0]")
                if (!TryReadIdentifier(trimmed, ref pos, out var memberName))
                {
                    error = $"Unexpected character '{ch}' at position {pos}.";
                    return false;
                }

                if (!TryStepMember(current, memberName, out var nextValue, out var stepError))
                {
                    error = stepError;
                    return false;
                }

                if (nextValue is null)
                {
                    error = $"Member '{memberName}' is null.";
                    return false;
                }

                chain.Add((new PropertyPathSegment(PropertyPathSegmentKind.Property, memberName, memberName), nextValue));
                current = nextValue;
            }
            else
            {
                error = $"Expected '.' or '[' at position {pos}.";
                return false;
            }
        }

        return true;
    }

    private static bool TryConsumeRootPrefix(string text, string rootLabel, string typeName, out int nextIndex)
    {
        nextIndex = 0;

        if (TryMatchPrefix(text, rootLabel, out nextIndex))
        {
            return true;
        }

        if (!string.Equals(rootLabel, typeName, StringComparison.Ordinal) &&
            TryMatchPrefix(text, typeName, out nextIndex))
        {
            return true;
        }

        return false;
    }

    private static bool TryMatchPrefix(string text, string prefix, out int nextIndex)
    {
        nextIndex = 0;
        if (string.IsNullOrEmpty(prefix) || !text.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        if (text.Length == prefix.Length || text[prefix.Length] is '.' or '[')
        {
            nextIndex = prefix.Length;
            return true;
        }

        return false;
    }

    private static bool TryReadIdentifier(string text, ref int pos, out string identifier)
    {
        var start = pos;
        while (pos < text.Length && text[pos] is not '.' and not '[' and not ']')
        {
            pos++;
        }

        identifier = text[start..pos].Trim();
        return identifier.Length > 0;
    }

    private static bool TryParseBracketSegment(
        string text,
        ref int pos,
        out BracketKind kind,
        out string value,
        out string? error)
    {
        kind = BracketKind.Plain;
        value = string.Empty;
        error = null;

        pos++; // skip '['
        if (pos >= text.Length)
        {
            error = "Unterminated '[' in path.";
            return false;
        }

        if (text[pos] is '"' or '\'')
        {
            kind = BracketKind.StringKey;
            var quote = text[pos++];
            var sb = new StringBuilder();
            var closed = false;

            while (pos < text.Length)
            {
                var c = text[pos++];
                if (c == '\\' && pos < text.Length)
                {
                    sb.Append(text[pos++]);
                }
                else if (c == quote)
                {
                    closed = true;
                    break;
                }
                else
                {
                    sb.Append(c);
                }
            }

            if (!closed)
            {
                error = "Unterminated string literal in bracket segment.";
                return false;
            }

            if (pos >= text.Length || text[pos] != ']')
            {
                error = "Expected ']' after dictionary key literal.";
                return false;
            }

            pos++; // skip ']'
            value = sb.ToString();
            return true;
        }

        var closeIdx = text.IndexOf(']', pos);
        if (closeIdx < 0)
        {
            error = "Unterminated '[' in path.";
            return false;
        }

        value = text[pos..closeIdx].Trim();
        pos = closeIdx + 1;

        if (value.Length == 0)
        {
            error = "Empty '[]' segment is not allowed.";
            return false;
        }

        return true;
    }

    private static bool TryStepMember(object current, string memberName, out object? nextValue, out string? error)
    {
        nextValue = null;
        error = null;

        if (current is AvaloniaObject avaloniaObject)
        {
            var registered = AvaloniaPropertyRegistry.Instance.GetRegistered(avaloniaObject.GetType());
            foreach (var prop in registered)
            {
                if (string.Equals(prop.Name, memberName, StringComparison.Ordinal))
                {
                    try
                    {
                        nextValue = avaloniaObject.GetValue(prop);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        error = $"Failed to read '{memberName}': {(ex.InnerException ?? ex).Message}";
                        return false;
                    }
                }
            }
        }

        var type = current.GetType();
        const BindingFlags DeclaredFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        PropertyInfo? property = null;
        for (var walk = type; walk is not null; walk = walk.BaseType)
        {
            foreach (var candidate in walk.GetProperties(DeclaredFlags))
            {
                if (string.Equals(candidate.Name, memberName, StringComparison.Ordinal) &&
                    candidate.GetIndexParameters().Length == 0 &&
                    candidate.GetMethod is not null)
                {
                    property = candidate;
                    break;
                }
            }

            if (property is not null)
            {
                break;
            }
        }

        if (property is not null)
        {
            try
            {
                nextValue = property.GetValue(current);
                return true;
            }
            catch (Exception ex)
            {
                error = $"Failed to read '{memberName}': {(ex.InnerException ?? ex).Message}";
                return false;
            }
        }

        FieldInfo? field = null;
        for (var walk = type; walk is not null; walk = walk.BaseType)
        {
            var candidate = walk.GetField(memberName, DeclaredFlags);
            if (candidate is not null)
            {
                field = candidate;
                break;
            }
        }

        if (field is not null)
        {
            try
            {
                nextValue = field.GetValue(current);
                return true;
            }
            catch (Exception ex)
            {
                error = $"Failed to read field '{memberName}': {ex.Message}";
                return false;
            }
        }

        error = $"Member '{memberName}' was not found on {type.Name}.";
        return false;
    }

    private static bool TryStepAttachedProperty(
        object current,
        string qualifiedName,
        out AvaloniaProperty? attachedProperty,
        out object? nextValue,
        out string? error)
    {
        attachedProperty = null;
        nextValue = null;
        error = null;

        if (current is not AvaloniaObject avaloniaObject)
        {
            error = $"Attached properties require an AvaloniaObject (got {current.GetType().Name}).";
            return false;
        }

        var dotIndex = qualifiedName.IndexOf('.');
        var ownerName = qualifiedName[..dotIndex].Trim();
        var propName = qualifiedName[(dotIndex + 1)..].Trim();

        var attached = AvaloniaPropertyRegistry.Instance.GetRegisteredAttached(avaloniaObject.GetType());
        foreach (var prop in attached)
        {
            if (string.Equals(prop.Name, propName, StringComparison.Ordinal) &&
                (string.Equals(prop.OwnerType.Name, ownerName, StringComparison.Ordinal) ||
                 string.Equals(prop.OwnerType.FullName, ownerName, StringComparison.Ordinal)))
            {
                attachedProperty = prop;
                try
                {
                    nextValue = avaloniaObject.GetValue(prop);
                    return true;
                }
                catch (Exception ex)
                {
                    error = $"Failed to read attached property '[{qualifiedName}]': {(ex.InnerException ?? ex).Message}";
                    return false;
                }
            }
        }

        error = $"Attached property '[{qualifiedName}]' was not found on {current.GetType().Name}.";
        return false;
    }

    private static bool TryParseMultiDimCoordinates(string text, out int[] coords)
    {
        if (!text.Contains(',', StringComparison.Ordinal))
        {
            coords = [];
            return false;
        }

        var parts = text.Split(',');
        var parsed = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var coord))
            {
                coords = [];
                return false;
            }

            parsed[i] = coord;
        }

        coords = parsed;
        return true;
    }

    private static bool AreCoordinatesInBounds(Array array, int[] coords)
    {
        for (var d = 0; d < coords.Length; d++)
        {
            if (coords[d] < array.GetLowerBound(d) || coords[d] > array.GetUpperBound(d))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryStepIndexWithAdapter(object current, ICollectionAdapter? adapter, int index, out object? nextValue, out string? error)
    {
        nextValue = null;
        error = null;
        if (index < 0)
        {
            error = $"Index [{index}] must be non-negative.";
            return false;
        }

        if (adapter is not null && adapter.Kind == CollectionKind.Deferred)
        {
            error = "Deferred sequence cannot be indexed directly by path.";
            return false;
        }

        if (adapter is not null && adapter.Kind == CollectionKind.Indexed)
        {
            if (adapter.Count is { } count && index >= count)
            {
                error = $"Index [{index}] is out of range (count: {count}).";
                return false;
            }

            if (adapter.TryGetValue(index, out nextValue))
            {
                return true;
            }

            error = $"Index [{index}] is out of range.";
            return false;
        }

        if (current is IEnumerable enumerable and not string)
        {
            var i = 0;
            try
            {
                foreach (var item in enumerable)
                {
                    if (i == index)
                    {
                        nextValue = item;
                        return true;
                    }

                    i++;
                }
            }
            catch (Exception ex)
            {
                error = $"Failed to enumerate {current.GetType().Name}: {(ex.InnerException ?? ex).Message}";
                return false;
            }

            error = $"Index [{index}] is out of range (count: {i}).";
            return false;
        }

        error = $"{current.GetType().Name} is not indexable.";
        return false;
    }

    private static bool TryStepDictionary(
        object current,
        string keyText,
        out object? rawKey,
        out object? nextValue,
        out string? error)
    {
        using var adapter = CollectionAdapterRegistry.TryCreate(current);
        if (adapter is not null && adapter.Kind == CollectionKind.Map)
        {
            return TryStepDictionaryWithAdapter(adapter, keyText, out rawKey, out nextValue, out error);
        }

        rawKey = null;
        nextValue = null;
        error = $"{current.GetType().Name} is not a dictionary.";
        return false;
    }

    private static bool TryStepDictionaryWithAdapter(
        ICollectionAdapter adapter,
        string keyText,
        out object? rawKey,
        out object? nextValue,
        out string? error)
    {
        if (adapter.TryLookupByKeyText(keyText, out rawKey, out nextValue))
        {
            error = null;
            return true;
        }

        rawKey = null;
        nextValue = null;
        error = $"Key \"{keyText}\" was not found in {adapter.Target.GetType().Name}.";
        return false;
    }

    private enum BracketKind
    {
        Plain,
        StringKey,
    }
}
