using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;
using OpenDevTools.Avalonia.Views.Elements.Properties.Editors.Flyouts;

namespace OpenDevTools.Avalonia.Views.Elements.Properties.Editors;

internal sealed class BrushEditorProvider : IPropertyEditorProvider
{
    public int Priority => 92;

    public bool CanEdit(PropertyEntry entry)
    {
        if (entry.Kind == PropertyEntryKind.InterfaceInfo)
        {
            return false;
        }

        var effective = Nullable.GetUnderlyingType(entry.DeclaredType) ?? entry.DeclaredType;
        return effective == typeof(Color) || typeof(IBrush).IsAssignableFrom(effective);
    }

    public Control CreateInlineEditor(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var previewBrush = ResolvePreviewBrush(entry.Value);
        var swatch = SpecializedEditorHelpers.CreatePreviewSwatch(14, 14, 3, previewBrush);

        var effective = Nullable.GetUnderlyingType(entry.DeclaredType) ?? entry.DeclaredType;
        var isColorOnly = effective == typeof(Color);

        var editor = SpecializedEditorHelpers.CreateInlineSwatchRow(
            swatch,
            SpecializedEditorHelpers.FormatBrushSummary(entry.Value),
            entry.IsUnset,
            entry.IsReadOnly,
            "Edit brush / color",
            () => CreateFlyoutEditor(context),
            out var summaryText,
            out _,
            out var lifecycleHost,
            entry,
            defaultDockedWidth: isColorOnly ? 276 : 304,
            minDetachedSize: isColorOnly ? new Size(256, 260) : new Size(280, 300));

        InlineEditorLifecycle.AttachEntrySync(lifecycleHost, entry, () =>
        {
            if (swatch.Child is Border fill)
            {
                fill.Background = ResolvePreviewBrush(entry.Value) ?? Brushes.Transparent;
            }

            var summary = SpecializedEditorHelpers.FormatBrushSummary(entry.Value);
            summaryText.Text = summary;
            summaryText.Opacity = entry.IsUnset ? 0.65 : 1.0;
            ToolTipAssist.SetTrimmedTip(summaryText, summary);
        });

        return editor;
    }

    public Control CreateFlyoutEditor(PropertyEditorContext context)
    {
        var entry = context.Entry;
        var effective = Nullable.GetUnderlyingType(entry.DeclaredType) ?? entry.DeclaredType;
        if (effective == typeof(Color))
        {
            var isNullable = Nullable.GetUnderlyingType(entry.DeclaredType) is not null;
            var session = new PropertyEditSession(context);
            var initialColor = entry.Value is Color c ? c : Colors.White;
            var pickerVm = new DevColorPickerViewModel(initialColor, canSetNull: isNullable);
            session.Reverted += (_, _) =>
            {
                if (session.OriginalValue is Color revertedColor)
                {
                    pickerVm.SetColorFromExternal(revertedColor);
                }

                pickerVm.HasExternalChanges = session.HasEdited;
            };
            pickerVm.UserColorChanged += color =>
            {
                session.Commit(color);
                pickerVm.HasExternalChanges = session.HasEdited;
            };
            pickerVm.RevertRequested += (_, _) =>
            {
                session.Revert();
                pickerVm.HasExternalChanges = session.HasEdited;
            };
            pickerVm.NullRequested += (_, _) =>
            {
                session.Commit(null);
                pickerVm.HasExternalChanges = session.HasEdited;
            };
            return new DevColorPicker { ViewModel = pickerVm };
        }

        return new BrushEditorView
        {
            ViewModel = new BrushEditorViewModel(context),
        };
    }

    private static IBrush? ResolvePreviewBrush(object? value)
    {
        return value switch
        {
            Color color => new SolidColorBrush(color),
            IBrush brush => brush,
            _ => null,
        };
    }
}
