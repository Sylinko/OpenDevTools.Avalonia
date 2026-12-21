using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Inspection.Properties;

namespace OpenDevTools.Avalonia.Views.Elements.Properties;

internal sealed class PropertyRowEditorHost : Decorator
{
    public static readonly StyledProperty<PropertyEntry?> EntryProperty =
        AvaloniaProperty.Register<PropertyRowEditorHost, PropertyEntry?>(nameof(Entry));

    public static readonly StyledProperty<PropertiesExplorerViewModel?> ExplorerProperty =
        AvaloniaProperty.Register<PropertyRowEditorHost, PropertiesExplorerViewModel?>(nameof(Explorer));

    public PropertyRowEditorHost()
    {
        ClipToBounds = true;
    }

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

    private IPropertyEditorProvider? _currentProvider;
    private PropertyEntry? _subscribedEntry;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if ((change.Property == EntryProperty || change.Property == ExplorerProperty) && this.IsAttachedToVisualTree())
        {
            UpdateEntrySubscription();
            RebuildEditor();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateEntrySubscription();
        if (Child is null)
        {
            RebuildEditor();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DetachEntrySubscription();
        _currentProvider = null;
        Child = null;
    }

    private void UpdateEntrySubscription()
    {
        DetachEntrySubscription();

        if (Entry is { } entry && ShouldWatchRuntimeType(entry))
        {
            _subscribedEntry = entry;
            entry.PropertyChanged += OnWatchedEntryPropertyChanged;
        }
    }

    private void DetachEntrySubscription()
    {
        if (_subscribedEntry is null)
        {
            return;
        }

        _subscribedEntry.PropertyChanged -= OnWatchedEntryPropertyChanged;
        _subscribedEntry = null;
    }

    private void OnWatchedEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PropertyEntry.Value))
        {
            return;
        }

        var explorer = Explorer ?? this.FindAncestorOfType<PropertiesView>()?.ViewModel;
        if (Entry is not { } entry || explorer is null)
        {
            return;
        }

        var nextProvider = explorer.EditorRegistry.Resolve(entry);
        if (!ReferenceEquals(nextProvider, _currentProvider))
        {
            RebuildEditor();
        }
    }

    private static bool ShouldWatchRuntimeType(PropertyEntry entry)
    {
        return entry.DeclaredType == typeof(object) ||
            entry.DeclaredType.IsInterface ||
            entry.DeclaredType.IsAbstract;
    }

    private void RebuildEditor()
    {
        var explorer = Explorer ?? this.FindAncestorOfType<PropertiesView>()?.ViewModel;
        if (Entry is not { } entry || explorer is null)
        {
            _currentProvider = null;
            Child = null;
            return;
        }

        var provider = explorer.EditorRegistry.Resolve(entry);
        _currentProvider = provider;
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

        var editor = provider.CreateInlineEditor(context);
        if (!entry.ShowKeyColumn && entry.IsReadOnly && editor is TextBox)
        {
            var textBlock = new SelectableTextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                Text = entry.SummaryText,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            textBlock.Classes.Add("dev-prop-name");
            if (entry.Value is null)
            {
                textBlock.Classes.Add("muted");
            }

            ToolTipAssist.SetShowWhenTrimmed(textBlock, true);
            ToolTip.SetTip(textBlock, entry.ValueToolTip);

            Child = textBlock;
            return;
        }

        Child = editor;
    }
}
