namespace OpenDevTools.Avalonia.Inspection.Properties;

internal enum PropertyPathSegmentKind
{
    Root,
    Property,
    AttachedProperty,
    Index,
    DictionaryKey,
    Auxiliary,
}

internal sealed record PropertyPathSegment(
    PropertyPathSegmentKind Kind,
    string DisplayLabel,
    string PathToken,
    object? RawKey = null,
    AvaloniaProperty? AttachedProperty = null);
