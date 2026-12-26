using Avalonia.Input.Platform;

namespace OpenDevTools.Avalonia.Inspection.Properties;

internal sealed record PropertyEditorContext(
    PropertyEntry Entry,
    PropertiesExplorerViewModel? Explorer,
    Action OpenDrillIn,
    Func<object?, (bool Success, string? Error)> CommitValue,
    Func<IClipboard?>? ClipboardProvider = null);

internal interface IPropertyEditorProvider
{
    int Priority { get; }

    bool SupportsEmbeddedInlineEdit => true;

    bool CanEdit(PropertyEntry entry);

    Control CreateInlineEditor(PropertyEditorContext context);

    Control? CreateFlyoutEditor(PropertyEditorContext context) => null;
}

internal sealed class PropertyEditorRegistry(IPropertyEditorProvider fallback)
{
    private readonly List<IPropertyEditorProvider> _providers = [];
    private readonly IPropertyEditorProvider _fallback = fallback ?? throw new ArgumentNullException(nameof(fallback));

    public void Register(IPropertyEditorProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _providers.Add(provider);
        _providers.Sort(static (a, b) => b.Priority.CompareTo(a.Priority));
    }

    public IPropertyEditorProvider Resolve(PropertyEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        foreach (var provider in _providers)
        {
            if (provider.CanEdit(entry))
            {
                return provider;
            }
        }

        return _fallback;
    }
}
