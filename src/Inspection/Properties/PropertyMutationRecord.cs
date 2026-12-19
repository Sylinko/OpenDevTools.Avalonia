using System.Reflection;

namespace ClassicDiagnostics.Avalonia.Inspection.Properties;

internal enum PropertyMutationKind
{
    SetValue,
    ClearValue,
    CollectionAdd,
    CollectionRemove,
    CollectionMove,
    DictionaryAdd,
    DictionaryRemove,
    StyleClassAdd,
    StyleClassRemove,
}

internal sealed record PropertyMutationRecord(
    object Target,
    string PropertyPath,
    string PropertyName,
    AvaloniaProperty? AvaloniaProperty,
    object? OldValue,
    object? NewValue,
    DateTimeOffset Timestamp,
    object? RootTarget = null,
    PropertyEntryKind EntryKind = PropertyEntryKind.Avalonia,
    PropertyMutationKind MutationKind = PropertyMutationKind.SetValue,
    BindingPriority? OldPriority = null,
    bool HadLocalValue = false,
    PropertyInfo? ClrProperty = null,
    FieldInfo? ClrField = null,
    bool IsAttached = false);
