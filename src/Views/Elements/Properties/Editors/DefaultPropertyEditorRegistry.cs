using OpenDevTools.Avalonia.Inspection.Properties;

namespace OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

internal static class DefaultPropertyEditorRegistry
{
    public static PropertyEditorRegistry Create()
    {
        var registry = new PropertyEditorRegistry(new DefaultObjectSummaryEditorProvider());
        registry.Register(new BoolPropertyEditorProvider());
        registry.Register(new FlagsEnumPropertyEditorProvider());
        registry.Register(new BrushEditorProvider());
        registry.Register(new EnumPropertyEditorProvider());
        registry.Register(new TransformEditorProvider());
        registry.Register(new EasingEditorProvider());
        registry.Register(new NumericPropertyEditorProvider());
        registry.Register(new BoxShadowsEditorProvider());
        registry.Register(new EffectEditorProvider());
        registry.Register(new StringAndUriPropertyEditorProvider());
        registry.Register(new GeometryEditorProvider());
        registry.Register(new StructVectorPropertyEditorProvider());
        registry.Register(new FontFamilyPropertyEditorProvider());
        registry.Register(new CursorPropertyEditorProvider());
        registry.Register(new PolymorphicTypeSwitcherEditorProvider());
        return registry;
    }
}
