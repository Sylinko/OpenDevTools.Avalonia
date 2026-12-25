using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors.Flyouts;

namespace OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

internal sealed class TransformEditorProvider : IPropertyEditorProvider
{
    public int Priority => 88;

    public bool CanEdit(PropertyEntry entry)
    {
        if (entry.Kind == PropertyEntryKind.InterfaceInfo)
        {
            return false;
        }

        return typeof(ITransform).IsAssignableFrom(entry.DeclaredType);
    }

    public Control CreateInlineEditor(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var editor = SpecializedEditorHelpers.CreateInlineSwatchRow(
            null,
            TransformEditorViewModel.FormatTransformSummary(entry.Value),
            entry.IsUnset,
            entry.IsReadOnly,
            "Edit transform",
            () => CreateFlyoutEditor(context),
            out var summaryText,
            out _,
            out var lifecycleHost,
            entry,
            defaultDockedWidth: 306,
            minDetachedSize: new Size(284, 200));

        InlineEditorLifecycle.AttachEntrySync(lifecycleHost, entry, () =>
        {
            var summary = TransformEditorViewModel.FormatTransformSummary(entry.Value);
            summaryText.Text = summary;
            summaryText.Opacity = entry.IsUnset ? 0.65 : 1.0;
            ToolTipAssist.SetTrimmedTip(summaryText, summary);
        });

        return editor;
    }

    public Control CreateFlyoutEditor(PropertyEditorContext context)
    {
        return new TransformEditorView
        {
            ViewModel = new TransformEditorViewModel(context),
        };
    }
}
