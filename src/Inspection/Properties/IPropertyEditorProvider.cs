using ClassicDiagnostics.Avalonia.Views.Elements.Properties.Editors;

namespace ClassicDiagnostics.Avalonia.Inspection.Properties;

internal sealed record PropertyEditorContext(
    PropertyEntry Entry,
    PropertiesExplorerViewModel Explorer,
    Action OpenDrillIn,
    Func<object?, (bool Success, string? Error)> CommitValue);

internal interface IPropertyEditorProvider
{
    int Priority { get; }

    bool CanEdit(PropertyEntry entry);

    Control CreateInlineView(PropertyEditorContext context);

    Control? CreateFlyoutEditor(PropertyEditorContext context) => null;
}

internal sealed class PropertyEditorRegistry
{
    private readonly List<IPropertyEditorProvider> _providers = [];
    private readonly IPropertyEditorProvider _fallback;

    public PropertyEditorRegistry(IPropertyEditorProvider? fallback = null)
    {
        _fallback = fallback ?? new DefaultObjectSummaryEditorProvider();
    }

    public static PropertyEditorRegistry CreateDefault()
    {
        var registry = new PropertyEditorRegistry(new DefaultObjectSummaryEditorProvider());
        registry.Register(new BoolPropertyEditorProvider());
        registry.Register(new FlagsEnumPropertyEditorProvider());
        registry.Register(new EnumPropertyEditorProvider());
        registry.Register(new NumericPropertyEditorProvider());
        registry.Register(new StringAndUriPropertyEditorProvider());
        registry.Register(new StructVectorPropertyEditorProvider());
        registry.Register(new FontFamilyPropertyEditorProvider());
        registry.Register(new CursorPropertyEditorProvider());
        return registry;
    }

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
