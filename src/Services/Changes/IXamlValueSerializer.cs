namespace ClassicDiagnostics.Avalonia.Services.Changes;

internal enum XamlSerializedKind
{
    InlineAttribute,
    PropertyElement,
    Unsupported,
}

internal sealed record XamlSerializedValue(
    XamlSerializedKind Kind,
    string Text,
    string? Reason = null)
{
    public bool IsSupported => Kind != XamlSerializedKind.Unsupported;
}

internal interface IXamlValueSerializer
{
    XamlSerializedValue SerializeValue(object? value, Type? declaredType = null);

    XamlSerializedValue SerializeProperty(
        string ownerElementTag,
        string propertyName,
        object? value,
        Type? declaredType = null,
        bool isAttached = false,
        Type? attachedOwnerType = null);
}
