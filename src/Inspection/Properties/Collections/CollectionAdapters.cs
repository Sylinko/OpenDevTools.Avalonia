using System.Collections;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Avalonia.Collections;

namespace OpenDevTools.Avalonia.Inspection.Properties.Collections;

internal static class CollectionAdapterRegistry
{
    private static readonly ConcurrentDictionary<Type, Func<object, ICollectionAdapter>?> FactoryCache = new();

    public static ICollectionAdapter? TryCreate(object target)
    {
        if (target is string)
        {
            return null;
        }

        var factory = FactoryCache.GetOrAdd(target.GetType(), BuildFactory);
        return factory?.Invoke(target);
    }

    internal static string FormatKeyDisplay(object? key)
    {
        return key switch
        {
            null => "(null)",
            Type type => $"typeof({PropertyEntry.FormatTypeName(type)})",
            string text => text,
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => key.ToString() ?? key.GetType().Name,
        };
    }

    internal static bool IsComplexKey(object? key)
    {
        return key is not null &&
            !key.GetType().IsPrimitive &&
            key is not string &&
            key is not decimal &&
            key is not Enum &&
            key is not Guid &&
            key is not DateTime &&
            key is not DateTimeOffset &&
            key is not TimeSpan;
    }

    private static Func<object, ICollectionAdapter>? BuildFactory(Type type)
    {
        if (type == typeof(string))
        {
            return null;
        }

        // 1. IResourceDictionary (Avalonia)
        if (typeof(IResourceDictionary).IsAssignableFrom(type))
        {
            return static target => new ResourceDictionaryAdapter((IResourceDictionary)target);
        }

        var interfaces = type.GetInterfaces();

        // 2. Generic IDictionary<TKey, TValue>
        if (FindGenericInterface(type, interfaces, typeof(IDictionary<,>)) is { } genericDict)
        {
            var args = genericDict.GetGenericArguments();
            return CreateTwoArgFactory(typeof(GenericDictionaryAdapter<,>), args[0], args[1]);
        }

        // 3. Non-generic IDictionary
        if (typeof(IDictionary).IsAssignableFrom(type))
        {
            return static target => new NonGenericDictionaryAdapter((IDictionary)target);
        }

        // 4. IReadOnlyDictionary<TKey, TValue>
        if (FindGenericInterface(type, interfaces, typeof(IReadOnlyDictionary<,>)) is { } readOnlyDict)
        {
            var args = readOnlyDict.GetGenericArguments();
            return CreateTwoArgFactory(typeof(ReadOnlyDictionaryAdapter<,>), args[0], args[1]);
        }

        // 5. All arrays (1D zero-based -> ArrayAdapter; multi-dim or non-zero lower bound -> MultiDimensionalArrayAdapter)
        if (type.IsArray)
        {
            var elementType = type.GetElementType() ?? typeof(object);
            if (type.GetArrayRank() == 1)
            {
                return target =>
                {
                    var array = (Array)target;
                    return array.GetLowerBound(0) == 0 ? new ArrayAdapter(array, elementType) : new MultiDimensionalArrayAdapter(array, elementType);
                };
            }

            return target => new MultiDimensionalArrayAdapter((Array)target, elementType);
        }

        // 6. Generic IList<T>
        if (FindGenericInterface(type, interfaces, typeof(IList<>)) is { } genericList)
        {
            return CreateOneArgFactory(typeof(GenericListAdapter<>), genericList.GetGenericArguments()[0]);
        }

        // 7. Non-generic IList
        if (typeof(IList).IsAssignableFrom(type))
        {
            return static target => new NonGenericListAdapter((IList)target);
        }

        // 8. Generic ISet<T>
        if (FindGenericInterface(type, interfaces, typeof(ISet<>)) is { } genericSet)
        {
            return CreateOneArgFactory(typeof(GenericSetAdapter<>), genericSet.GetGenericArguments()[0]);
        }

        // 9. Generic IReadOnlySet<T>
        if (FindGenericInterface(type, interfaces, typeof(IReadOnlySet<>)) is { } readOnlySet)
        {
            return CreateOneArgFactory(typeof(ReadOnlySetAdapter<>), readOnlySet.GetGenericArguments()[0]);
        }

        // 10. Generic IReadOnlyList<T> (preferred over read-only ICollection<T> so list wrappers stay Indexed)
        var genericCollection = FindGenericInterface(type, interfaces, typeof(ICollection<>));
        var readOnlyList = FindGenericInterface(type, interfaces, typeof(IReadOnlyList<>));
        if (readOnlyList is not null && genericCollection is not null)
        {
            var listElemType = readOnlyList.GetGenericArguments()[0];
            var colElemType = genericCollection.GetGenericArguments()[0];
            return CreateReadOnlyListOrCollectionFactory(listElemType, colElemType);
        }

        if (readOnlyList is not null)
        {
            return CreateOneArgFactory(typeof(ReadOnlyListAdapter<>), readOnlyList.GetGenericArguments()[0]);
        }

        // 11. Generic ICollection<T>
        if (genericCollection is not null)
        {
            return CreateOneArgFactory(typeof(GenericCollectionAdapter<>), genericCollection.GetGenericArguments()[0]);
        }

        // 12. Eager read-only collections (Queue<T>, Stack<T>, ConcurrentBag<T>, etc.)
        if (FindGenericInterface(type, interfaces, typeof(IReadOnlyCollection<>)) is { } readOnlyCollection)
        {
            return CreateOneArgFactory(typeof(GenericReadOnlyCollectionAdapter<>), readOnlyCollection.GetGenericArguments()[0]);
        }

        if (typeof(ICollection).IsAssignableFrom(type))
        {
            var elemType = FindGenericInterface(type, interfaces, typeof(IEnumerable<>))?.GetGenericArguments()[0]
                ?? type.GetElementType()
                ?? typeof(object);
            return target => new NonGenericCollectionAdapter((ICollection)target, elemType);
        }

        // 13. Deferred IEnumerable (LINQ queries, generators, etc.)
        if (typeof(IEnumerable).IsAssignableFrom(type))
        {
            var elemType = FindGenericInterface(type, interfaces, typeof(IEnumerable<>))?.GetGenericArguments()[0]
                ?? typeof(object);
            return target => new DeferredEnumerableAdapter((IEnumerable)target, elemType);
        }

        return null;
    }

    private static Type? FindGenericInterface(Type type, Type[] interfaces, Type genericDefinition)
    {
        if (type.IsGenericType && type.GetGenericTypeDefinition() == genericDefinition)
        {
            return type;
        }

        foreach (var iface in interfaces)
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == genericDefinition)
            {
                return iface;
            }
        }

        return null;
    }

    private static Func<object, ICollectionAdapter> CreateOneArgFactory(Type adapterOpenType, Type arg0)
    {
        var closedType = adapterOpenType.MakeGenericType(arg0);
        var ctor = closedType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)[0];
        return target => (ICollectionAdapter)ctor.Invoke([target]);
    }

    private static Func<object, ICollectionAdapter> CreateTwoArgFactory(Type adapterOpenType, Type arg0, Type arg1)
    {
        var closedType = adapterOpenType.MakeGenericType(arg0, arg1);
        var ctor = closedType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)[0];
        return target => (ICollectionAdapter)ctor.Invoke([target]);
    }

    private static Func<object, ICollectionAdapter> CreateReadOnlyListOrCollectionFactory(Type listElemType, Type colElemType)
    {
        var openMethod = typeof(CollectionAdapterRegistry)
            .GetMethod(nameof(CreateReadOnlyListOrCollectionCore), BindingFlags.Static | BindingFlags.NonPublic);
        var method = openMethod?.MakeGenericMethod(listElemType, colElemType);
        return target => method?.Invoke(null, [target]) as ICollectionAdapter
            ?? throw new InvalidOperationException("Failed to create collection adapter.");
    }

    private static ICollectionAdapter CreateReadOnlyListOrCollectionCore<TList, TCol>(object target)
    {
        if (target is ICollection<TCol> { IsReadOnly: true })
        {
            return new ReadOnlyListAdapter<TList>((IReadOnlyList<TList>)target);
        }

        return new GenericCollectionAdapter<TCol>((ICollection<TCol>)target);
    }

    internal static bool TryConvertRuntimeValue(Type targetType, object? value, out object? converted, out string? error)
    {
        error = null;
        if (value is null)
        {
            if (!targetType.IsValueType || Nullable.GetUnderlyingType(targetType) is not null)
            {
                converted = null;
                return true;
            }

            converted = null;
            error = $"Value cannot be null for {targetType.Name}.";
            return false;
        }

        if (targetType.IsInstanceOfType(value))
        {
            converted = value;
            return true;
        }

        if (value is string text && TypeInstantiationCatalog.TryCreateFromText(targetType, text, out var parsed, out var parseError))
        {
            if (parsed is null && targetType.IsValueType && Nullable.GetUnderlyingType(targetType) is null)
            {
                converted = null;
                error = $"Value cannot be null for {targetType.Name}.";
                return false;
            }

            if (parsed is null || targetType.IsInstanceOfType(parsed))
            {
                converted = parsed;
                return true;
            }

            error = parseError;
        }

        converted = null;
        error ??= $"Cannot convert {value.GetType().Name} to {targetType.Name}.";
        return false;
    }

    internal static bool TryConvertKey<TKey>(object? value, [NotNullWhen(true)] out TKey? converted, out string? error)
        where TKey : notnull
    {
        error = null;
        if (value is TKey typed)
        {
            converted = typed;
            return true;
        }

        if (value is null)
        {
            converted = default;
            error = "Key cannot be null.";
            return false;
        }

        if (value is string text && TypeInstantiationCatalog.TryCreateFromText(typeof(TKey), text, out var parsed, out var parseError))
        {
            if (parsed is TKey parsedTyped)
            {
                converted = parsedTyped;
                return true;
            }

            error = parseError;
        }

        converted = default;
        error ??= $"Cannot convert {value.GetType().Name} to {typeof(TKey).Name}.";
        return false;
    }

    internal static bool TryConvertValue<T>(object? value, out bool isNull, out T? converted, out string? error)
    {
        isNull = false;
        error = null;
        if (value is T typed)
        {
            converted = typed;
            return true;
        }

        if (value is null)
        {
            if (!typeof(T).IsValueType || Nullable.GetUnderlyingType(typeof(T)) is not null)
            {
                isNull = true;
                converted = default;
                return true;
            }

            converted = default;
            error = $"Value cannot be null for {typeof(T).Name}.";
            return false;
        }

        if (value is string text && TypeInstantiationCatalog.TryCreateFromText(typeof(T), text, out var parsed, out var parseError))
        {
            if (parsed is T parsedTyped)
            {
                converted = parsedTyped;
                return true;
            }

            if (parsed is null && (!typeof(T).IsValueType || Nullable.GetUnderlyingType(typeof(T)) is not null))
            {
                isNull = true;
                converted = default;
                return true;
            }

            error = parseError;
        }

        converted = default;
        error ??= $"Cannot convert {value.GetType().Name} to {typeof(T).Name}.";
        return false;
    }

    private static void SetDictionaryNull<TKey, TValue>(IDictionary<TKey, TValue> target, TKey key)
        where TKey : notnull
    {
        if (target is IDictionary nonGeneric)
        {
            nonGeneric[key] = null;
            return;
        }

        typeof(IDictionary<TKey, TValue>).GetProperty("Item")?.SetValue(target, null, [key]);
    }

    private static void SetListNull<T>(IList<T> target, int index)
    {
        if (target is IList nonGeneric)
        {
            nonGeneric[index] = null;
            return;
        }

        typeof(IList<T>).GetProperty("Item")?.SetValue(target, null, [index]);
    }

    private static void AddCollectionNull<T>(ICollection<T> target)
    {
        if (target is IList nonGeneric)
        {
            nonGeneric.Add(null);
            return;
        }

        typeof(ICollection<T>).GetMethod(nameof(ICollection<T>.Add))?.Invoke(target, [null]);
    }

    private static bool RemoveCollectionNull<T>(ICollection<T> target)
    {
        if (target is IList nonGeneric)
        {
            if (!nonGeneric.Contains(null))
            {
                return false;
            }

            nonGeneric.Remove(null);
            return true;
        }

        return typeof(ICollection<T>).GetMethod(nameof(ICollection<T>.Remove))?.Invoke(target, [null]) is true;
    }

    private static bool ContainsCollectionNull<T>(ICollection<T> target)
    {
        if (target is IList nonGeneric)
        {
            return nonGeneric.Contains(null);
        }

        return typeof(ICollection<T>).GetMethod(nameof(ICollection<T>.Contains))?.Invoke(target, [null]) is true;
    }

    private sealed class ResourceDictionaryAdapter(IResourceDictionary target) : ICollectionAdapter
    {
        public object Target => target;

        public CollectionKind Kind => CollectionKind.Map;

        public CollectionCapabilities Capabilities => target.IsReadOnly ?
            CollectionCapabilities.CanReadCount :
            CollectionCapabilities.CanReadCount | CollectionCapabilities.CanReplace | CollectionCapabilities.CanAdd
            | CollectionCapabilities.CanRemove;

        public Type KeyType => typeof(object);

        public Type ValueType => typeof(object);

        public int? Count => target.Count;

        public bool IsEvaluated => true;

        public CollectionPageResult ReadPage(int maxCount)
        {
            var limit = Math.Max(0, maxCount);
            var total = target.Count;
            var items = new List<CollectionItemSnapshot>(Math.Min(limit, total));
            var hasMore = false;
            foreach (var kvp in target)
            {
                if (items.Count >= limit)
                {
                    hasMore = true;
                    break;
                }

                items.Add(
                    new CollectionItemSnapshot(
                        kvp.Key,
                        FormatKeyDisplay(kvp.Key),
                        kvp.Value,
                        kvp.Value?.GetType() ?? typeof(object),
                        Index: null,
                        HasComplexKey: IsComplexKey(kvp.Key)));
            }

            return new CollectionPageResult(items, total, hasMore, IsEvaluated: true);
        }

        public void Evaluate(int initialCount)
        {
        }

        public void ResetEvaluation()
        {
        }

        public bool TryGetValue(object keyOrIndex, out object? value)
        {
            return target.TryGetValue(keyOrIndex, out value);
        }

        public bool TrySetValue(object keyOrIndex, object? value, out string? error)
        {
            if (target.IsReadOnly)
            {
                error = "Dictionary is read-only.";
                return false;
            }

            target[keyOrIndex] = value;
            error = null;
            return true;
        }

        public bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error)
        {
            if (target.IsReadOnly)
            {
                addedKeyOrIndex = null;
                error = "Dictionary is read-only.";
                return false;
            }

            if (key is null)
            {
                addedKeyOrIndex = null;
                error = "Dictionary key cannot be null.";
                return false;
            }

            if (!target.TryAdd(key, value))
            {
                addedKeyOrIndex = null;
                error = $"Key '{FormatKeyDisplay(key)}' already exists.";
                return false;
            }

            addedKeyOrIndex = key;
            error = null;
            return true;
        }

        public bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error)
        {
            if (target.IsReadOnly)
            {
                removedValue = null;
                error = "Dictionary is read-only.";
                return false;
            }

            if (keyOrIndex is null || !target.TryGetValue(keyOrIndex, out removedValue))
            {
                removedValue = null;
                error = "Key was not found in dictionary.";
                return false;
            }

            if (!target.Remove(keyOrIndex))
            {
                removedValue = null;
                error = "Key was not found in dictionary.";
                return false;
            }

            error = null;
            return true;
        }

        public bool TryMove(int fromIndex, int toIndex, out string? error)
        {
            error = "Dictionaries do not support reordering.";
            return false;
        }

        public bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value)
        {
            if (target.TryGetValue(keyText, out var directValue))
            {
                rawKey = keyText;
                value = directValue;
                return true;
            }

            foreach (var kvp in target)
            {
                if (string.Equals(FormatKeyDisplay(kvp.Key), keyText, StringComparison.Ordinal) ||
                    string.Equals(kvp.Key?.ToString(), keyText, StringComparison.Ordinal))
                {
                    rawKey = kvp.Key;
                    value = kvp.Value;
                    return true;
                }
            }

            rawKey = null;
            value = null;
            return false;
        }

        public void Dispose()
        {
        }
    }

    private sealed class GenericDictionaryAdapter<TKey, TValue>(IDictionary<TKey, TValue> target) : ICollectionAdapter
        where TKey : notnull
    {
        public object Target => target;

        public CollectionKind Kind => CollectionKind.Map;

        public CollectionCapabilities Capabilities => target.IsReadOnly ?
            CollectionCapabilities.CanReadCount :
            CollectionCapabilities.CanReadCount | CollectionCapabilities.CanReplace | CollectionCapabilities.CanAdd
            | CollectionCapabilities.CanRemove;

        public Type KeyType => typeof(TKey);

        public Type ValueType => typeof(TValue);

        public int? Count => target.Count;

        public bool IsEvaluated => true;

        public CollectionPageResult ReadPage(int maxCount)
        {
            var limit = Math.Max(0, maxCount);
            var total = target.Count;
            var items = new List<CollectionItemSnapshot>(Math.Min(limit, total));
            var hasMore = false;
            foreach (var kvp in target)
            {
                if (items.Count >= limit)
                {
                    hasMore = true;
                    break;
                }

                items.Add(
                    new CollectionItemSnapshot(
                        kvp.Key,
                        FormatKeyDisplay(kvp.Key),
                        kvp.Value,
                        kvp.Value?.GetType() ?? typeof(TValue),
                        Index: null,
                        HasComplexKey: IsComplexKey(kvp.Key)));
            }

            return new CollectionPageResult(items, total, hasMore, IsEvaluated: true);
        }

        public void Evaluate(int initialCount)
        {
        }

        public void ResetEvaluation()
        {
        }

        public bool TryGetValue(object keyOrIndex, out object? value)
        {
            if (TryConvertKey<TKey>(keyOrIndex, out var key, out _) && target.TryGetValue(key, out var typedValue))
            {
                value = typedValue;
                return true;
            }

            value = null;
            return false;
        }

        public bool TrySetValue(object keyOrIndex, object? value, out string? error)
        {
            if (target.IsReadOnly)
            {
                error = "Dictionary is read-only.";
                return false;
            }

            if (!TryConvertKey<TKey>(keyOrIndex, out var key, out error))
            {
                return false;
            }

            if (!TryConvertValue<TValue>(value, out var isNull, out var typedValue, out error))
            {
                return false;
            }

            if (isNull || typedValue is null)
            {
                SetDictionaryNull(target, key);
            }
            else
            {
                target[key] = typedValue;
            }

            error = null;
            return true;
        }

        public bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error)
        {
            if (target.IsReadOnly)
            {
                addedKeyOrIndex = null;
                error = "Dictionary is read-only.";
                return false;
            }

            if (!TryConvertKey<TKey>(key, out var typedKey, out error))
            {
                addedKeyOrIndex = null;
                return false;
            }

            if (target.ContainsKey(typedKey))
            {
                addedKeyOrIndex = null;
                error = $"Key '{FormatKeyDisplay(typedKey)}' already exists.";
                return false;
            }

            if (!TryConvertValue<TValue>(value, out var isNull, out var typedValue, out error))
            {
                addedKeyOrIndex = null;
                return false;
            }

            if (isNull || typedValue is null)
            {
                SetDictionaryNull(target, typedKey);
            }
            else
            {
                target[typedKey] = typedValue;
            }

            addedKeyOrIndex = typedKey;
            error = null;
            return true;
        }

        public bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error)
        {
            if (target.IsReadOnly)
            {
                removedValue = null;
                error = "Dictionary is read-only.";
                return false;
            }

            if (!TryConvertKey<TKey>(keyOrIndex, out var typedKey, out error))
            {
                removedValue = null;
                return false;
            }

            if (!target.TryGetValue(typedKey, out var existing) || !target.Remove(typedKey))
            {
                removedValue = null;
                error = "Key was not found in dictionary.";
                return false;
            }

            removedValue = existing;
            error = null;
            return true;
        }

        public bool TryMove(int fromIndex, int toIndex, out string? error)
        {
            error = "Dictionaries do not support reordering.";
            return false;
        }

        public bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value)
        {
            if (TypeInstantiationCatalog.TryCreateFromText(typeof(TKey), keyText, out var parsed, out _) &&
                parsed is TKey parsedKey &&
                target.TryGetValue(parsedKey, out var directValue))
            {
                rawKey = parsedKey;
                value = directValue;
                return true;
            }

            foreach (var kvp in target)
            {
                if (string.Equals(FormatKeyDisplay(kvp.Key), keyText, StringComparison.Ordinal) ||
                    string.Equals(kvp.Key?.ToString(), keyText, StringComparison.Ordinal))
                {
                    rawKey = kvp.Key;
                    value = kvp.Value;
                    return true;
                }
            }

            rawKey = null;
            value = null;
            return false;
        }

        public void Dispose()
        {
        }
    }

    private sealed class NonGenericDictionaryAdapter(IDictionary target) : ICollectionAdapter
    {
        private readonly bool _canReplace = !target.IsReadOnly;
        private readonly bool _isResizable = target is { IsReadOnly: false, IsFixedSize: false };

        public object Target => target;

        public CollectionKind Kind => CollectionKind.Map;

        public CollectionCapabilities Capabilities
        {
            get
            {
                if (!_canReplace)
                {
                    return CollectionCapabilities.CanReadCount;
                }

                return _isResizable ?
                    CollectionCapabilities.CanReadCount | CollectionCapabilities.CanReplace | CollectionCapabilities.CanAdd
                    | CollectionCapabilities.CanRemove :
                    CollectionCapabilities.CanReadCount | CollectionCapabilities.CanReplace;
            }
        }

        public Type KeyType => typeof(object);

        public Type ValueType => typeof(object);

        public int? Count => target.Count;

        public bool IsEvaluated => true;

        public CollectionPageResult ReadPage(int maxCount)
        {
            var limit = Math.Max(0, maxCount);
            var total = target.Count;
            var items = new List<CollectionItemSnapshot>(Math.Min(limit, total));
            var hasMore = false;
            foreach (DictionaryEntry entry in target)
            {
                if (items.Count >= limit)
                {
                    hasMore = true;
                    break;
                }

                items.Add(
                    new CollectionItemSnapshot(
                        entry.Key,
                        FormatKeyDisplay(entry.Key),
                        entry.Value,
                        entry.Value?.GetType() ?? typeof(object),
                        Index: null,
                        HasComplexKey: IsComplexKey(entry.Key)));
            }

            return new CollectionPageResult(items, total, hasMore, IsEvaluated: true);
        }

        public void Evaluate(int initialCount)
        {
        }

        public void ResetEvaluation()
        {
        }

        public bool TryGetValue(object keyOrIndex, out object? value)
        {
            if (target.Contains(keyOrIndex))
            {
                value = target[keyOrIndex];
                return true;
            }

            value = null;
            return false;
        }

        public bool TrySetValue(object keyOrIndex, object? value, out string? error)
        {
            if (!_canReplace)
            {
                error = "Dictionary is read-only.";
                return false;
            }

            target[keyOrIndex] = value;
            error = null;
            return true;
        }

        public bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error)
        {
            if (!_isResizable)
            {
                addedKeyOrIndex = null;
                error = target.IsFixedSize ? "Dictionary has a fixed size." : "Dictionary is read-only.";
                return false;
            }

            if (key is null)
            {
                addedKeyOrIndex = null;
                error = "Dictionary key cannot be null.";
                return false;
            }

            if (target.Contains(key))
            {
                addedKeyOrIndex = null;
                error = $"Key '{FormatKeyDisplay(key)}' already exists.";
                return false;
            }

            target[key] = value;
            addedKeyOrIndex = key;
            error = null;
            return true;
        }

        public bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error)
        {
            if (!_isResizable)
            {
                removedValue = null;
                error = target.IsFixedSize ? "Dictionary has a fixed size." : "Dictionary is read-only.";
                return false;
            }

            if (keyOrIndex is null || !target.Contains(keyOrIndex))
            {
                removedValue = null;
                error = "Key was not found in dictionary.";
                return false;
            }

            removedValue = target[keyOrIndex];
            target.Remove(keyOrIndex);
            error = null;
            return true;
        }

        public bool TryMove(int fromIndex, int toIndex, out string? error)
        {
            error = "Dictionaries do not support reordering.";
            return false;
        }

        public bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value)
        {
            if (target.Contains(keyText))
            {
                rawKey = keyText;
                value = target[keyText];
                return true;
            }

            foreach (DictionaryEntry entry in target)
            {
                if (string.Equals(FormatKeyDisplay(entry.Key), keyText, StringComparison.Ordinal) ||
                    string.Equals(entry.Key?.ToString(), keyText, StringComparison.Ordinal))
                {
                    rawKey = entry.Key;
                    value = entry.Value;
                    return true;
                }
            }

            rawKey = null;
            value = null;
            return false;
        }

        public void Dispose()
        {
        }
    }

    private sealed class ReadOnlyDictionaryAdapter<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> target) : ICollectionAdapter
        where TKey : notnull
    {
        public object Target => target;

        public CollectionKind Kind => CollectionKind.Map;

        public CollectionCapabilities Capabilities => CollectionCapabilities.CanReadCount;

        public Type KeyType => typeof(TKey);

        public Type ValueType => typeof(TValue);

        public int? Count => target.Count;

        public bool IsEvaluated => true;

        public CollectionPageResult ReadPage(int maxCount)
        {
            var limit = Math.Max(0, maxCount);
            var total = target.Count;
            var items = new List<CollectionItemSnapshot>(Math.Min(limit, total));
            var hasMore = false;
            foreach (var kvp in target)
            {
                if (items.Count >= limit)
                {
                    hasMore = true;
                    break;
                }

                items.Add(
                    new CollectionItemSnapshot(
                        kvp.Key,
                        FormatKeyDisplay(kvp.Key),
                        kvp.Value,
                        kvp.Value?.GetType() ?? typeof(TValue),
                        Index: null,
                        HasComplexKey: IsComplexKey(kvp.Key)));
            }

            return new CollectionPageResult(items, total, hasMore, IsEvaluated: true);
        }

        public void Evaluate(int initialCount)
        {
        }

        public void ResetEvaluation()
        {
        }

        public bool TryGetValue(object keyOrIndex, out object? value)
        {
            if (TryConvertKey<TKey>(keyOrIndex, out var key, out _) && target.TryGetValue(key, out var typedValue))
            {
                value = typedValue;
                return true;
            }

            value = null;
            return false;
        }

        public bool TrySetValue(object keyOrIndex, object? value, out string? error)
        {
            error = "Dictionary is read-only.";
            return false;
        }

        public bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error)
        {
            addedKeyOrIndex = null;
            error = "Dictionary is read-only.";
            return false;
        }

        public bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error)
        {
            removedValue = null;
            error = "Dictionary is read-only.";
            return false;
        }

        public bool TryMove(int fromIndex, int toIndex, out string? error)
        {
            error = "Dictionaries do not support reordering.";
            return false;
        }

        public bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value)
        {
            if (TypeInstantiationCatalog.TryCreateFromText(typeof(TKey), keyText, out var parsed, out _) &&
                parsed is TKey parsedKey &&
                target.TryGetValue(parsedKey, out var directValue))
            {
                rawKey = parsedKey;
                value = directValue;
                return true;
            }

            foreach (var kvp in target)
            {
                if (string.Equals(FormatKeyDisplay(kvp.Key), keyText, StringComparison.Ordinal) ||
                    string.Equals(kvp.Key?.ToString(), keyText, StringComparison.Ordinal))
                {
                    rawKey = kvp.Key;
                    value = kvp.Value;
                    return true;
                }
            }

            rawKey = null;
            value = null;
            return false;
        }

        public void Dispose()
        {
        }
    }

    private sealed class ArrayAdapter(Array target, Type elementType) : ICollectionAdapter
    {
        public object Target => target;

        public CollectionKind Kind => CollectionKind.Indexed;

        public CollectionCapabilities Capabilities => CollectionCapabilities.CanReadCount | CollectionCapabilities.CanReplace;

        public Type? KeyType => null;

        public Type ValueType => elementType;

        public int? Count => target.Length;

        public bool IsEvaluated => true;

        public CollectionPageResult ReadPage(int maxCount)
        {
            var total = target.Length;
            var take = Math.Min(total, Math.Max(0, maxCount));
            var items = new List<CollectionItemSnapshot>(take);
            for (var i = 0; i < take; i++)
            {
                var value = target.GetValue(i);
                items.Add(
                    new CollectionItemSnapshot(
                        i,
                        $"[{i}]",
                        value,
                        value?.GetType() ?? elementType,
                        Index: i,
                        HasComplexKey: false));
            }

            return new CollectionPageResult(items, total, take < total, IsEvaluated: true);
        }

        public void Evaluate(int initialCount)
        {
        }

        public void ResetEvaluation()
        {
        }

        public bool TryGetValue(object keyOrIndex, out object? value)
        {
            if (keyOrIndex is int index and >= 0 && index < target.Length)
            {
                value = target.GetValue(index);
                return true;
            }

            value = null;
            return false;
        }

        public bool TrySetValue(object keyOrIndex, object? value, out string? error)
        {
            if (keyOrIndex is not int index || index < 0 || index >= target.Length)
            {
                error = "Index is out of range.";
                return false;
            }

            if (!TryConvertRuntimeValue(elementType, value, out var converted, out error))
            {
                return false;
            }

            target.SetValue(converted, index);
            error = null;
            return true;
        }

        public bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error)
        {
            addedKeyOrIndex = null;
            error = "Arrays have a fixed size.";
            return false;
        }

        public bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error)
        {
            removedValue = null;
            error = "Arrays have a fixed size.";
            return false;
        }

        public bool TryMove(int fromIndex, int toIndex, out string? error)
        {
            error = "Arrays do not support reordering.";
            return false;
        }

        public bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value)
        {
            rawKey = null;
            value = null;
            return false;
        }

        public void Dispose()
        {
        }
    }

    private sealed class MultiDimensionalArrayAdapter : ICollectionAdapter
    {
        private readonly Array _target;
        private readonly int[] _lengths;
        private readonly int[] _lowerBounds;
        private readonly int _totalLength;

        public MultiDimensionalArrayAdapter(Array target, Type elementType)
        {
            _target = target;
            ValueType = elementType;
            var rank = target.Rank;
            _lengths = new int[rank];
            _lowerBounds = new int[rank];
            for (var d = 0; d < rank; d++)
            {
                _lengths[d] = target.GetLength(d);
                _lowerBounds[d] = target.GetLowerBound(d);
            }

            _totalLength = target.Length;
        }

        public object Target => _target;

        public CollectionKind Kind => CollectionKind.Indexed;

        public CollectionCapabilities Capabilities => CollectionCapabilities.CanReadCount | CollectionCapabilities.CanReplace;

        public Type? KeyType => null;

        public Type ValueType { get; }

        public int? Count => _totalLength;

        public bool IsEvaluated => true;

        public CollectionPageResult ReadPage(int maxCount)
        {
            var take = Math.Min(_totalLength, Math.Max(0, maxCount));
            var items = new List<CollectionItemSnapshot>(take);
            for (var flat = 0; flat < take; flat++)
            {
                var coords = FlatToCoordinates(flat);
                var value = _target.GetValue(coords);
                items.Add(
                    new CollectionItemSnapshot(
                        coords,
                        FormatCoordinates(coords),
                        value,
                        value?.GetType() ?? ValueType,
                        Index: flat,
                        HasComplexKey: false));
            }

            return new CollectionPageResult(items, _totalLength, take < _totalLength, IsEvaluated: true);
        }

        public void Evaluate(int initialCount)
        {
        }

        public void ResetEvaluation()
        {
        }

        public bool TryGetValue(object keyOrIndex, out object? value)
        {
            if (TryResolveCoordinates(keyOrIndex, out var coords))
            {
                value = _target.GetValue(coords);
                return true;
            }

            value = null;
            return false;
        }

        public bool TrySetValue(object keyOrIndex, object? value, out string? error)
        {
            if (!TryResolveCoordinates(keyOrIndex, out var coords))
            {
                error = "Array coordinates are out of range.";
                return false;
            }

            if (!TryConvertRuntimeValue(ValueType, value, out var converted, out error))
            {
                return false;
            }

            _target.SetValue(converted, coords);
            error = null;
            return true;
        }

        public bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error)
        {
            addedKeyOrIndex = null;
            error = "Arrays have a fixed size.";
            return false;
        }

        public bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error)
        {
            removedValue = null;
            error = "Arrays have a fixed size.";
            return false;
        }

        public bool TryMove(int fromIndex, int toIndex, out string? error)
        {
            error = "Arrays do not support reordering.";
            return false;
        }

        public bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value)
        {
            rawKey = null;
            value = null;
            return false;
        }

        public void Dispose()
        {
        }

        private bool TryResolveCoordinates(object keyOrIndex, out int[] coords)
        {
            switch (keyOrIndex)
            {
                case int[] supplied when AreCoordinatesInBounds(supplied):
                    coords = supplied;
                    return true;
                case int flatIndex and >= 0 when flatIndex < _totalLength:
                    coords = FlatToCoordinates(flatIndex);
                    return true;
                default:
                    coords = [];
                    return false;
            }
        }

        private bool AreCoordinatesInBounds(int[] coords)
        {
            if (coords.Length != _lengths.Length)
            {
                return false;
            }

            for (var d = 0; d < coords.Length; d++)
            {
                var lower = _lowerBounds[d];
                if (coords[d] < lower || coords[d] >= lower + _lengths[d])
                {
                    return false;
                }
            }

            return true;
        }

        private int[] FlatToCoordinates(int flatIndex)
        {
            var coords = new int[_lengths.Length];
            var remaining = flatIndex;
            for (var d = _lengths.Length - 1; d >= 0; d--)
            {
                var len = _lengths[d];
                coords[d] = (remaining % len) + _lowerBounds[d];
                remaining /= len;
            }

            return coords;
        }

        private static string FormatCoordinates(int[] coords)
        {
            return $"[{string.Join(", ", coords)}]";
        }
    }

    private sealed class GenericListAdapter<T>(IList<T> target) : ICollectionAdapter
    {
        private readonly bool _isUninitialized = IsUninitializedValueList(target);
        private readonly bool _isFixedSize = target is IList { IsFixedSize: true };

        public object Target => target;

        public CollectionKind Kind => CollectionKind.Indexed;

        public CollectionCapabilities Capabilities
        {
            get
            {
                if (_isUninitialized)
                {
                    return CollectionCapabilities.None;
                }

                if (target.IsReadOnly)
                {
                    return CollectionCapabilities.CanReadCount;
                }

                return _isFixedSize ?
                    CollectionCapabilities.CanReadCount | CollectionCapabilities.CanReplace :
                    CollectionCapabilities.CanReadCount | CollectionCapabilities.CanReplace | CollectionCapabilities.CanAdd
                    | CollectionCapabilities.CanRemove | CollectionCapabilities.CanReorder;
            }
        }

        public Type? KeyType => null;

        public Type ValueType => typeof(T);

        public int? Count => _isUninitialized ? 0 : target.Count;

        public bool IsEvaluated => true;

        public CollectionPageResult ReadPage(int maxCount)
        {
            if (_isUninitialized)
            {
                return new CollectionPageResult([], 0, HasMore: false, IsEvaluated: true);
            }

            var total = target.Count;
            var take = Math.Min(total, Math.Max(0, maxCount));
            var items = new List<CollectionItemSnapshot>(take);
            for (var i = 0; i < take; i++)
            {
                var value = target[i];
                items.Add(
                    new CollectionItemSnapshot(
                        i,
                        $"[{i}]",
                        value,
                        value?.GetType() ?? typeof(T),
                        Index: i,
                        HasComplexKey: false));
            }

            return new CollectionPageResult(items, total, take < total, IsEvaluated: true);
        }

        public void Evaluate(int initialCount)
        {
        }

        public void ResetEvaluation()
        {
        }

        public bool TryGetValue(object keyOrIndex, out object? value)
        {
            if (!_isUninitialized && keyOrIndex is int index and >= 0 && index < target.Count)
            {
                value = target[index];
                return true;
            }

            value = null;
            return false;
        }

        public bool TrySetValue(object keyOrIndex, object? value, out string? error)
        {
            if (_isUninitialized || target.IsReadOnly)
            {
                error = "Collection is read-only.";
                return false;
            }

            if (keyOrIndex is not int index || index < 0 || index >= target.Count)
            {
                error = "Index is out of range.";
                return false;
            }

            if (!TryConvertValue<T>(value, out var isNull, out var typedValue, out error))
            {
                return false;
            }

            if (isNull || typedValue is null)
            {
                SetListNull(target, index);
            }
            else
            {
                target[index] = typedValue;
            }

            error = null;
            return true;
        }

        public bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error)
        {
            if (_isUninitialized || target.IsReadOnly || _isFixedSize)
            {
                addedKeyOrIndex = null;
                error = _isFixedSize ? "Collection has a fixed size." : "Collection is read-only.";
                return false;
            }

            if (!TryConvertValue<T>(value, out var isNull, out var typedValue, out error))
            {
                addedKeyOrIndex = null;
                return false;
            }

            if (isNull || typedValue is null)
            {
                AddCollectionNull(target);
            }
            else
            {
                target.Add(typedValue);
            }

            addedKeyOrIndex = target.Count - 1;
            error = null;
            return true;
        }

        public bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error)
        {
            if (_isUninitialized || target.IsReadOnly || _isFixedSize)
            {
                removedValue = null;
                error = _isFixedSize ? "Collection has a fixed size." : "Collection is read-only.";
                return false;
            }

            if (keyOrIndex is not int index || index < 0 || index >= target.Count)
            {
                removedValue = null;
                error = "Index is out of range.";
                return false;
            }

            removedValue = target[index];
            target.RemoveAt(index);
            error = null;
            return true;
        }

        public bool TryMove(int fromIndex, int toIndex, out string? error)
        {
            if (_isUninitialized || target.IsReadOnly || _isFixedSize)
            {
                error = "Collection cannot be reordered.";
                return false;
            }

            if (fromIndex < 0 || fromIndex >= target.Count || toIndex < 0 || toIndex >= target.Count)
            {
                error = "Index is out of range.";
                return false;
            }

            if (fromIndex == toIndex)
            {
                error = null;
                return true;
            }

            if (target is ObservableCollection<T> observableCollection)
            {
                observableCollection.Move(fromIndex, toIndex);
                error = null;
                return true;
            }

            if (target is AvaloniaList<T> avaloniaList)
            {
                avaloniaList.Move(fromIndex, toIndex);
                error = null;
                return true;
            }

            var item = target[fromIndex];
            target.RemoveAt(fromIndex);
            try
            {
                target.Insert(toIndex, item);
            }
            catch (Exception ex)
            {
                try
                {
                    target.Insert(fromIndex, item);
                }
                catch
                {
                    // Best-effort rollback only.
                }

                error = (ex.InnerException ?? ex).Message;
                return false;
            }

            error = null;
            return true;
        }

        public bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value)
        {
            rawKey = null;
            value = null;
            return false;
        }

        public void Dispose()
        {
        }

        private static bool IsUninitializedValueList(IList<T> list)
        {
            if (!list.GetType().IsValueType)
            {
                return false;
            }

            try
            {
                _ = list.Count;
                return false;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }
    }

    private sealed class NonGenericListAdapter(IList target) : ICollectionAdapter
    {
        public object Target => target;

        public CollectionKind Kind => CollectionKind.Indexed;

        public CollectionCapabilities Capabilities
        {
            get
            {
                if (target.IsReadOnly)
                {
                    return CollectionCapabilities.CanReadCount;
                }

                return target.IsFixedSize ?
                    CollectionCapabilities.CanReadCount | CollectionCapabilities.CanReplace :
                    CollectionCapabilities.CanReadCount | CollectionCapabilities.CanReplace | CollectionCapabilities.CanAdd
                    | CollectionCapabilities.CanRemove | CollectionCapabilities.CanReorder;
            }
        }

        public Type? KeyType => null;

        public Type ValueType => typeof(object);

        public int? Count => target.Count;

        public bool IsEvaluated => true;

        public CollectionPageResult ReadPage(int maxCount)
        {
            var total = target.Count;
            var take = Math.Min(total, Math.Max(0, maxCount));
            var items = new List<CollectionItemSnapshot>(take);
            for (var i = 0; i < take; i++)
            {
                var value = target[i];
                items.Add(
                    new CollectionItemSnapshot(
                        i,
                        $"[{i}]",
                        value,
                        value?.GetType() ?? typeof(object),
                        Index: i,
                        HasComplexKey: false));
            }

            return new CollectionPageResult(items, total, take < total, IsEvaluated: true);
        }

        public void Evaluate(int initialCount)
        {
        }

        public void ResetEvaluation()
        {
        }

        public bool TryGetValue(object keyOrIndex, out object? value)
        {
            if (keyOrIndex is int index and >= 0 && index < target.Count)
            {
                value = target[index];
                return true;
            }

            value = null;
            return false;
        }

        public bool TrySetValue(object keyOrIndex, object? value, out string? error)
        {
            if (target.IsReadOnly)
            {
                error = "Collection is read-only.";
                return false;
            }

            if (keyOrIndex is not int index || index < 0 || index >= target.Count)
            {
                error = "Index is out of range.";
                return false;
            }

            target[index] = value;
            error = null;
            return true;
        }

        public bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error)
        {
            if (target.IsReadOnly || target.IsFixedSize)
            {
                addedKeyOrIndex = null;
                error = target.IsFixedSize ? "Collection has a fixed size." : "Collection is read-only.";
                return false;
            }

            var addedIndex = target.Add(value);
            addedKeyOrIndex = addedIndex >= 0 ? addedIndex : target.Count - 1;
            error = null;
            return true;
        }

        public bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error)
        {
            if (target.IsReadOnly || target.IsFixedSize)
            {
                removedValue = null;
                error = target.IsFixedSize ? "Collection has a fixed size." : "Collection is read-only.";
                return false;
            }

            if (keyOrIndex is not int index || index < 0 || index >= target.Count)
            {
                removedValue = null;
                error = "Index is out of range.";
                return false;
            }

            removedValue = target[index];
            target.RemoveAt(index);
            error = null;
            return true;
        }

        public bool TryMove(int fromIndex, int toIndex, out string? error)
        {
            if (target.IsReadOnly || target.IsFixedSize)
            {
                error = "Collection cannot be reordered.";
                return false;
            }

            if (fromIndex < 0 || fromIndex >= target.Count || toIndex < 0 || toIndex >= target.Count)
            {
                error = "Index is out of range.";
                return false;
            }

            if (fromIndex == toIndex)
            {
                error = null;
                return true;
            }

            if (TryInvokeListMove(target, fromIndex, toIndex))
            {
                error = null;
                return true;
            }

            var item = target[fromIndex];
            target.RemoveAt(fromIndex);
            try
            {
                target.Insert(toIndex, item);
            }
            catch (Exception ex)
            {
                try
                {
                    target.Insert(fromIndex, item);
                }
                catch
                {
                    // Best-effort rollback only.
                }

                error = (ex.InnerException ?? ex).Message;
                return false;
            }

            error = null;
            return true;
        }

        public bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value)
        {
            rawKey = null;
            value = null;
            return false;
        }

        private static bool TryInvokeListMove(IList list, int fromIndex, int toIndex)
        {
            var moveMethod = list.GetType().GetMethod("Move", [typeof(int), typeof(int)]);
            if (moveMethod is null || moveMethod.IsStatic)
            {
                return false;
            }

            moveMethod.Invoke(list, [fromIndex, toIndex]);
            return true;
        }

        public void Dispose()
        {
        }
    }

    private sealed class GenericSetAdapter<T>(ISet<T> target) : ICollectionAdapter
    {
        public object Target => target;

        public CollectionKind Kind => CollectionKind.Set;

        public CollectionCapabilities Capabilities => target.IsReadOnly ?
            CollectionCapabilities.CanReadCount :
            CollectionCapabilities.CanReadCount | CollectionCapabilities.CanAdd | CollectionCapabilities.CanRemove;

        public Type? KeyType => null;

        public Type ValueType => typeof(T);

        public int? Count => target.Count;

        public bool IsEvaluated => true;

        public CollectionPageResult ReadPage(int maxCount)
        {
            var limit = Math.Max(0, maxCount);
            var total = target.Count;
            var items = new List<CollectionItemSnapshot>(Math.Min(limit, total));
            var hasMore = false;
            foreach (var item in target)
            {
                if (items.Count >= limit)
                {
                    hasMore = true;
                    break;
                }

                items.Add(
                    new CollectionItemSnapshot(
                        item,
                        FormatKeyDisplay(item),
                        item,
                        item?.GetType() ?? typeof(T),
                        Index: null,
                        HasComplexKey: false));
            }

            return new CollectionPageResult(items, total, hasMore, IsEvaluated: true);
        }

        public void Evaluate(int initialCount)
        {
        }

        public void ResetEvaluation()
        {
        }

        public bool TryGetValue(object keyOrIndex, out object? value)
        {
            value = keyOrIndex;
            return true;
        }

        public bool TrySetValue(object keyOrIndex, object? value, out string? error)
        {
            error = "Set items cannot be edited in place.";
            return false;
        }

        public bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error)
        {
            if (target.IsReadOnly)
            {
                addedKeyOrIndex = null;
                error = "Set is read-only.";
                return false;
            }

            if (!TryConvertValue<T>(value, out var isNull, out var typedValue, out error))
            {
                addedKeyOrIndex = null;
                return false;
            }

            if (isNull || typedValue is null)
            {
                if (ContainsCollectionNull(target))
                {
                    addedKeyOrIndex = null;
                    error = "Item already exists in set.";
                    return false;
                }

                AddCollectionNull(target);
                addedKeyOrIndex = null;
                error = null;
                return true;
            }

            if (!target.Add(typedValue))
            {
                addedKeyOrIndex = null;
                error = "Item already exists in set.";
                return false;
            }

            addedKeyOrIndex = typedValue;
            error = null;
            return true;
        }

        public bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error)
        {
            if (target.IsReadOnly)
            {
                removedValue = null;
                error = "Set is read-only.";
                return false;
            }

            if (!TryConvertValue<T>(keyOrIndex, out var isNull, out var typedValue, out error))
            {
                removedValue = null;
                return false;
            }

            if (isNull || typedValue is null)
            {
                removedValue = null;
                if (!RemoveCollectionNull(target))
                {
                    error = "Item was not found in set.";
                    return false;
                }

                error = null;
                return true;
            }

            if (!target.Remove(typedValue))
            {
                removedValue = null;
                error = "Item was not found in set.";
                return false;
            }

            removedValue = typedValue;
            error = null;
            return true;
        }

        public bool TryMove(int fromIndex, int toIndex, out string? error)
        {
            error = "Sets are unordered and cannot be reordered.";
            return false;
        }

        public bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value)
        {
            rawKey = null;
            value = null;
            return false;
        }

        public void Dispose()
        {
        }
    }

    private sealed class ReadOnlySetAdapter<T>(IReadOnlySet<T> target) : ICollectionAdapter
    {
        public object Target => target;

        public CollectionKind Kind => CollectionKind.Set;

        public CollectionCapabilities Capabilities => CollectionCapabilities.CanReadCount;

        public Type? KeyType => null;

        public Type ValueType => typeof(T);

        public int? Count => target.Count;

        public bool IsEvaluated => true;

        public CollectionPageResult ReadPage(int maxCount)
        {
            var limit = Math.Max(0, maxCount);
            var total = target.Count;
            var items = new List<CollectionItemSnapshot>(Math.Min(limit, total));
            var hasMore = false;
            foreach (var item in target)
            {
                if (items.Count >= limit)
                {
                    hasMore = true;
                    break;
                }

                items.Add(
                    new CollectionItemSnapshot(
                        item,
                        FormatKeyDisplay(item),
                        item,
                        item?.GetType() ?? typeof(T),
                        Index: null,
                        HasComplexKey: false));
            }

            return new CollectionPageResult(items, total, hasMore, IsEvaluated: true);
        }

        public void Evaluate(int initialCount)
        {
        }

        public void ResetEvaluation()
        {
        }

        public bool TryGetValue(object keyOrIndex, out object? value)
        {
            value = keyOrIndex;
            return true;
        }

        public bool TrySetValue(object keyOrIndex, object? value, out string? error)
        {
            error = "Set is read-only.";
            return false;
        }

        public bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error)
        {
            addedKeyOrIndex = null;
            error = "Set is read-only.";
            return false;
        }

        public bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error)
        {
            removedValue = null;
            error = "Set is read-only.";
            return false;
        }

        public bool TryMove(int fromIndex, int toIndex, out string? error)
        {
            error = "Sets are unordered and cannot be reordered.";
            return false;
        }

        public bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value)
        {
            rawKey = null;
            value = null;
            return false;
        }

        public void Dispose()
        {
        }
    }

    private sealed class GenericCollectionAdapter<T>(ICollection<T> target) : ICollectionAdapter
    {
        public object Target => target;

        public CollectionKind Kind => CollectionKind.Set;

        public CollectionCapabilities Capabilities => target.IsReadOnly ?
            CollectionCapabilities.CanReadCount :
            CollectionCapabilities.CanReadCount | CollectionCapabilities.CanAdd | CollectionCapabilities.CanRemove;

        public Type? KeyType => null;

        public Type ValueType => typeof(T);

        public int? Count => target.Count;

        public bool IsEvaluated => true;

        public CollectionPageResult ReadPage(int maxCount)
        {
            var limit = Math.Max(0, maxCount);
            var total = target.Count;
            var items = new List<CollectionItemSnapshot>(Math.Min(limit, total));
            var hasMore = false;
            foreach (var item in target)
            {
                if (items.Count >= limit)
                {
                    hasMore = true;
                    break;
                }

                items.Add(
                    new CollectionItemSnapshot(
                        item,
                        FormatKeyDisplay(item),
                        item,
                        item?.GetType() ?? typeof(T),
                        Index: null,
                        HasComplexKey: false));
            }

            return new CollectionPageResult(items, total, hasMore, IsEvaluated: true);
        }

        public void Evaluate(int initialCount)
        {
        }

        public void ResetEvaluation()
        {
        }

        public bool TryGetValue(object keyOrIndex, out object? value)
        {
            value = keyOrIndex;
            return true;
        }

        public bool TrySetValue(object keyOrIndex, object? value, out string? error)
        {
            error = "Collection items cannot be edited in place.";
            return false;
        }

        public bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error)
        {
            if (target.IsReadOnly)
            {
                addedKeyOrIndex = null;
                error = "Collection is read-only.";
                return false;
            }

            if (!TryConvertValue<T>(value, out var isNull, out var typedValue, out error))
            {
                addedKeyOrIndex = null;
                return false;
            }

            if (isNull || typedValue is null)
            {
                AddCollectionNull(target);
                addedKeyOrIndex = null;
                error = null;
                return true;
            }

            target.Add(typedValue);
            addedKeyOrIndex = typedValue;
            error = null;
            return true;
        }

        public bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error)
        {
            if (target.IsReadOnly)
            {
                removedValue = null;
                error = "Collection is read-only.";
                return false;
            }

            if (!TryConvertValue<T>(keyOrIndex, out var isNull, out var typedValue, out error))
            {
                removedValue = null;
                return false;
            }

            if (isNull || typedValue is null)
            {
                removedValue = null;
                if (!RemoveCollectionNull(target))
                {
                    error = "Item was not found in collection.";
                    return false;
                }

                error = null;
                return true;
            }

            if (!target.Remove(typedValue))
            {
                removedValue = null;
                error = "Item was not found in collection.";
                return false;
            }

            removedValue = typedValue;
            error = null;
            return true;
        }

        public bool TryMove(int fromIndex, int toIndex, out string? error)
        {
            error = "Collection is unordered and cannot be reordered.";
            return false;
        }

        public bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value)
        {
            rawKey = null;
            value = null;
            return false;
        }

        public void Dispose()
        {
        }
    }

    private sealed class ReadOnlyListAdapter<T>(IReadOnlyList<T> target) : ICollectionAdapter
    {
        public object Target => target;

        public CollectionKind Kind => CollectionKind.Indexed;

        public CollectionCapabilities Capabilities => CollectionCapabilities.CanReadCount;

        public Type? KeyType => null;

        public Type ValueType => typeof(T);

        public int? Count => target.Count;

        public bool IsEvaluated => true;

        public CollectionPageResult ReadPage(int maxCount)
        {
            var total = target.Count;
            var take = Math.Min(total, Math.Max(0, maxCount));
            var items = new List<CollectionItemSnapshot>(take);
            for (var i = 0; i < take; i++)
            {
                var value = target[i];
                items.Add(
                    new CollectionItemSnapshot(
                        i,
                        $"[{i}]",
                        value,
                        value?.GetType() ?? typeof(T),
                        Index: i,
                        HasComplexKey: false));
            }

            return new CollectionPageResult(items, total, take < total, IsEvaluated: true);
        }

        public void Evaluate(int initialCount)
        {
        }

        public void ResetEvaluation()
        {
        }

        public bool TryGetValue(object keyOrIndex, out object? value)
        {
            if (keyOrIndex is int index and >= 0 && index < target.Count)
            {
                value = target[index];
                return true;
            }

            value = null;
            return false;
        }

        public bool TrySetValue(object keyOrIndex, object? value, out string? error)
        {
            error = "List is read-only.";
            return false;
        }

        public bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error)
        {
            addedKeyOrIndex = null;
            error = "List is read-only.";
            return false;
        }

        public bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error)
        {
            removedValue = null;
            error = "List is read-only.";
            return false;
        }

        public bool TryMove(int fromIndex, int toIndex, out string? error)
        {
            error = "List is read-only.";
            return false;
        }

        public bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value)
        {
            rawKey = null;
            value = null;
            return false;
        }

        public void Dispose()
        {
        }
    }

    private sealed class GenericReadOnlyCollectionAdapter<T>(IReadOnlyCollection<T> target) : ICollectionAdapter
    {
        public object Target => target;

        public CollectionKind Kind => CollectionKind.Set;

        public CollectionCapabilities Capabilities => CollectionCapabilities.CanReadCount;

        public Type? KeyType => null;

        public Type ValueType => typeof(T);

        public int? Count => target.Count;

        public bool IsEvaluated => true;

        public CollectionPageResult ReadPage(int maxCount)
        {
            var limit = Math.Max(0, maxCount);
            var total = target.Count;
            var items = new List<CollectionItemSnapshot>(Math.Min(limit, total));
            var hasMore = false;
            foreach (var item in target)
            {
                if (items.Count >= limit)
                {
                    hasMore = true;
                    break;
                }

                items.Add(
                    new CollectionItemSnapshot(
                        item,
                        FormatKeyDisplay(item),
                        item,
                        item?.GetType() ?? typeof(T),
                        Index: null,
                        HasComplexKey: false));
            }

            return new CollectionPageResult(items, total, hasMore, IsEvaluated: true);
        }

        public void Evaluate(int initialCount)
        {
        }

        public void ResetEvaluation()
        {
        }

        public bool TryGetValue(object keyOrIndex, out object? value)
        {
            value = keyOrIndex;
            return true;
        }

        public bool TrySetValue(object keyOrIndex, object? value, out string? error)
        {
            error = "Collection is read-only.";
            return false;
        }

        public bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error)
        {
            addedKeyOrIndex = null;
            error = "Collection is read-only.";
            return false;
        }

        public bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error)
        {
            removedValue = null;
            error = "Collection is read-only.";
            return false;
        }

        public bool TryMove(int fromIndex, int toIndex, out string? error)
        {
            error = "Collection is read-only.";
            return false;
        }

        public bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value)
        {
            rawKey = null;
            value = null;
            return false;
        }

        public void Dispose()
        {
        }
    }

    private sealed class NonGenericCollectionAdapter(ICollection target, Type elementType) : ICollectionAdapter
    {
        public object Target => target;

        public CollectionKind Kind => CollectionKind.Set;

        public CollectionCapabilities Capabilities => CollectionCapabilities.CanReadCount;

        public Type? KeyType => null;

        public Type ValueType => elementType;

        public int? Count => target.Count;

        public bool IsEvaluated => true;

        public CollectionPageResult ReadPage(int maxCount)
        {
            var limit = Math.Max(0, maxCount);
            var total = target.Count;
            var items = new List<CollectionItemSnapshot>(Math.Min(limit, total));
            var hasMore = false;
            foreach (var item in target)
            {
                if (items.Count >= limit)
                {
                    hasMore = true;
                    break;
                }

                items.Add(
                    new CollectionItemSnapshot(
                        item,
                        FormatKeyDisplay(item),
                        item,
                        item?.GetType() ?? elementType,
                        Index: null,
                        HasComplexKey: false));
            }

            return new CollectionPageResult(items, total, hasMore, IsEvaluated: true);
        }

        public void Evaluate(int initialCount)
        {
        }

        public void ResetEvaluation()
        {
        }

        public bool TryGetValue(object keyOrIndex, out object? value)
        {
            value = keyOrIndex;
            return true;
        }

        public bool TrySetValue(object keyOrIndex, object? value, out string? error)
        {
            error = "Collection is read-only.";
            return false;
        }

        public bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error)
        {
            addedKeyOrIndex = null;
            error = "Collection is read-only.";
            return false;
        }

        public bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error)
        {
            removedValue = null;
            error = "Collection is read-only.";
            return false;
        }

        public bool TryMove(int fromIndex, int toIndex, out string? error)
        {
            error = "Collection is read-only.";
            return false;
        }

        public bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value)
        {
            rawKey = null;
            value = null;
            return false;
        }

        public void Dispose()
        {
        }
    }

    private sealed class DeferredEnumerableAdapter(IEnumerable target, Type elementType) : ICollectionAdapter
    {
        private readonly List<object?> _buffer = [];
        private IEnumerator? _enumerator;
        private bool _isExhausted;
        private bool _isDisposed;

        public object Target => target;

        public CollectionKind Kind => CollectionKind.Deferred;

        public CollectionCapabilities Capabilities => CollectionCapabilities.IsDeferred;

        public Type? KeyType => null;

        public Type ValueType => elementType;

        public int? Count => _isExhausted ? _buffer.Count : null;

        public bool IsEvaluated { get; private set; }

        public CollectionPageResult ReadPage(int maxCount)
        {
            if (!IsEvaluated)
            {
                return new CollectionPageResult([], TotalCount: null, HasMore: false, IsEvaluated: false);
            }

            var safeLimit = Math.Max(0, maxCount);
            var pullTarget = safeLimit >= int.MaxValue ? int.MaxValue : safeLimit + 1;
            PullUpTo(pullTarget);

            var take = Math.Min(_buffer.Count, safeLimit);
            var items = new List<CollectionItemSnapshot>(take);
            for (var i = 0; i < take; i++)
            {
                var item = _buffer[i];
                items.Add(
                    new CollectionItemSnapshot(
                        i,
                        $"[{i}]",
                        item,
                        item?.GetType() ?? elementType,
                        Index: i,
                        HasComplexKey: false));
            }

            var hasMore = !_isDisposed && (_buffer.Count > take || !_isExhausted);
            return new CollectionPageResult(items, _isExhausted ? _buffer.Count : null, hasMore, IsEvaluated: true);
        }

        public void Evaluate(int initialCount)
        {
            if (_isDisposed)
            {
                return;
            }

            if (!IsEvaluated)
            {
                DisposeEnumerator();
                _isExhausted = false;
                // ReSharper disable once GenericEnumeratorNotDisposed
                _enumerator = target.GetEnumerator();
                IsEvaluated = true;
            }

            var safeLimit = Math.Max(0, initialCount);
            var pullTarget = safeLimit >= int.MaxValue ? int.MaxValue : safeLimit + 1;
            PullUpTo(pullTarget);
        }

        public void ResetEvaluation()
        {
            DisposeEnumerator();
            _buffer.Clear();
            IsEvaluated = false;
            _isExhausted = _isDisposed;
        }

        public bool TryGetValue(object keyOrIndex, out object? value)
        {
            if (keyOrIndex is int index and >= 0 && index < _buffer.Count)
            {
                value = _buffer[index];
                return true;
            }

            value = null;
            return false;
        }

        public bool TrySetValue(object keyOrIndex, object? value, out string? error)
        {
            error = "Deferred sequences are read-only.";
            return false;
        }

        public bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error)
        {
            addedKeyOrIndex = null;
            error = "Deferred sequences are read-only.";
            return false;
        }

        public bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error)
        {
            removedValue = null;
            error = "Deferred sequences are read-only.";
            return false;
        }

        public bool TryMove(int fromIndex, int toIndex, out string? error)
        {
            error = "Deferred sequences are read-only.";
            return false;
        }

        public bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value)
        {
            rawKey = null;
            value = null;
            return false;
        }

        public void Dispose()
        {
            _isDisposed = true;
            _isExhausted = true;
            DisposeEnumerator();
        }

        private void PullUpTo(int targetCount)
        {
            if (_isDisposed || _isExhausted || _enumerator is null)
            {
                return;
            }

            try
            {
                while (_buffer.Count < targetCount)
                {
                    if (!_enumerator.MoveNext())
                    {
                        _isExhausted = true;
                        DisposeEnumerator();
                        break;
                    }

                    _buffer.Add(_enumerator.Current);
                }
            }
            catch
            {
                _isExhausted = true;
                DisposeEnumerator();
                throw;
            }
        }

        private void DisposeEnumerator()
        {
            if (_enumerator is IDisposable disposable)
            {
                disposable.Dispose();
            }

            _enumerator = null;
        }
    }
}
