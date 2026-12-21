namespace OpenDevTools.Avalonia.Inspection.Properties.Collections;

internal enum CollectionKind
{
    Indexed,
    Set,
    Map,
    Deferred,
}

[Flags]
internal enum CollectionCapabilities
{
    None = 0,
    CanReadCount = 1 << 0,
    CanReplace = 1 << 1,
    CanAdd = 1 << 2,
    CanRemove = 1 << 3,
    CanReorder = 1 << 4,
    IsDeferred = 1 << 5,
}

internal enum ContainerViewSection
{
    Elements,
    Properties,
}

internal enum ContainerSortColumn
{
    None,
    Key,
    Value,
}

internal enum ContainerSortDirection
{
    None,
    Ascending,
    Descending,
}

internal sealed record CollectionItemSnapshot(
    object? Key,
    string KeyDisplay,
    object? Value,
    Type DeclaredValueType,
    int? Index,
    bool HasComplexKey
);

internal sealed record CollectionPageResult(
    IReadOnlyList<CollectionItemSnapshot> Items,
    int? TotalCount,
    bool HasMore,
    bool IsEvaluated
);

internal interface ICollectionAdapter : IDisposable
{
    object Target { get; }

    CollectionKind Kind { get; }

    CollectionCapabilities Capabilities { get; }

    Type? KeyType { get; }

    Type ValueType { get; }

    int? Count { get; }

    bool IsEvaluated { get; }

    CollectionPageResult ReadPage(int maxCount);

    void Evaluate(int initialCount);

    void ResetEvaluation();

    bool TryGetValue(object keyOrIndex, out object? value);

    bool TrySetValue(object keyOrIndex, object? value, out string? error);

    bool TryAdd(object? key, object? value, out object? addedKeyOrIndex, out string? error);

    bool TryRemove(object? keyOrIndex, out object? removedValue, out string? error);

    bool TryMove(int fromIndex, int toIndex, out string? error);

    bool TryLookupByKeyText(string keyText, out object? rawKey, out object? value);
}
