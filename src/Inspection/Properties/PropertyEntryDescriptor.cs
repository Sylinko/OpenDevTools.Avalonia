using System.Reflection;
using OpenDevTools.Avalonia.Inspection.Properties.Collections;

namespace OpenDevTools.Avalonia.Inspection.Properties;

internal sealed record PropertyEntryCallbacks(
    Func<PropertyEntry, string> PathBuilder,
    IPropertyMutationRecorder MutationRecorder,
    Action<PropertyEntry> OpenRequested,
    Action<PropertyEntry> TogglePinRequested,
    Action<PropertyEntry>? RemoveRequested = null,
    Action<PropertyEntry, int>? MoveRequested = null,
    Action<string>? CopyTextRequested = null,
    Action<PropertyEntry>? InspectKeyRequested = null,
    Action<PropertyEntry>? InspectValueSourceRequested = null,
    Action? OnValueSourceMutated = null);

internal sealed record PropertyEntryDescriptor(
    PropertyEntryKey Key,
    PropertyEntryKind Kind,
    string Name,
    string GroupName,
    Type DeclaredType,
    bool IsReadOnly,
    bool IsNonPublic,
    bool IsAttached,
    AvaloniaProperty? AvaloniaProperty = null,
    PropertyInfo? PropertyInfo = null,
    FieldInfo? FieldInfo = null,
    int? InitialCollectionIndex = null,
    object? DictionaryKey = null,
    string? StaticInterfaceName = null,
    object? RootTarget = null,
    bool HasSnapshotValue = false,
    object? SnapshotValue = null,
    ICollectionAdapter? CollectionAdapter = null,
    object? CollectionKey = null,
    bool ShowKeyColumn = true,
    bool IsMonospaceKey = false,
    bool HasComplexKey = false,
    string? ResourceOwnerLabel = null,
    ThemeVariant? ResourceThemeVariant = null);
