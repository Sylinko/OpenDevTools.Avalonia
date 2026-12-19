using Avalonia.VisualTree;
using ClassicDiagnostics.Avalonia.Inspection.Properties;

namespace ClassicDiagnostics.Avalonia.Views.Elements.Properties;

internal sealed class PropertyRowEditorHost : Decorator
{
    public static readonly StyledProperty<PropertyEntry?> EntryProperty =
        AvaloniaProperty.Register<PropertyRowEditorHost, PropertyEntry?>(nameof(Entry));

    public static readonly StyledProperty<PropertiesExplorerViewModel?> ExplorerProperty =
        AvaloniaProperty.Register<PropertyRowEditorHost, PropertiesExplorerViewModel?>(nameof(Explorer));

    public static readonly StyledProperty<double> MaxEditorWidthProperty =
        AvaloniaProperty.Register<PropertyRowEditorHost, double>(nameof(MaxEditorWidth), 340.0);

    public PropertyEntry? Entry
    {
        get => GetValue(EntryProperty);
        set => SetValue(EntryProperty, value);
    }

    public PropertiesExplorerViewModel? Explorer
    {
        get => GetValue(ExplorerProperty);
        set => SetValue(ExplorerProperty, value);
    }

    public double MaxEditorWidth
    {
        get => GetValue(MaxEditorWidthProperty);
        set => SetValue(MaxEditorWidthProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is not { } child)
        {
            return default;
        }

        var maxWidth = MaxEditorWidth;
        var constrainedWidth = double.IsInfinity(availableSize.Width)
            ? maxWidth
            : Math.Min(availableSize.Width, maxWidth);
        child.Measure(new Size(Math.Max(0, constrainedWidth), availableSize.Height));
        return new Size(Math.Min(child.DesiredSize.Width, constrainedWidth), child.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is { } child)
        {
            var maxWidth = MaxEditorWidth;
            var width = Math.Min(finalSize.Width, maxWidth);
            child.Arrange(new Rect(0, 0, Math.Max(0, width), finalSize.Height));
        }

        return finalSize;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == EntryProperty || change.Property == ExplorerProperty)
        {
            RebuildEditor();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Child is null)
        {
            RebuildEditor();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Child = null;
    }

    private void RebuildEditor()
    {
        var explorer = Explorer ?? this.FindAncestorOfType<PropertiesView>()?.ViewModel;
        if (Entry is not { } entry || explorer is null)
        {
            Child = null;
            return;
        }

        var provider = explorer.EditorRegistry.Resolve(entry);
        var context = new PropertyEditorContext(
            entry,
            explorer,
            () =>
            {
                if (entry.OpenEntryCommand.CanExecute(null))
                {
                    entry.OpenEntryCommand.Execute(null);
                }
            },
            value =>
            {
                var success = entry.TrySetValue(value, out var error);
                return (success, error);
            });

        Child = provider.CreateInlineView(context);
    }
}
