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

    public static readonly StyledProperty<PropertyPaneViewModel?> PaneProperty =
        AvaloniaProperty.Register<PropertyRowEditorHost, PropertyPaneViewModel?>(nameof(Pane));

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

    public PropertyPaneViewModel? Pane
    {
        get => GetValue(PaneProperty);
        set => SetValue(PaneProperty, value);
    }

    private IPropertyEditorProvider? _currentProvider;
    private PropertyEntry? _subscribedEntry;
    private PropertyPaneViewModel? _activeEditingPane;
    private PropertyEntry? _activeEditingEntry;
    private ComboBox? _subscribedCombo;
    private FontFamilyPicker? _subscribedFontPicker;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == PaneProperty)
        {
            if (_activeEditingPane is not null && !ReferenceEquals(_activeEditingPane, Pane))
            {
                ReleaseEditing();
            }

            if (this.IsAttachedToVisualTree())
            {
                UpdateEditingState();
            }

            return;
        }

        if ((change.Property == EntryProperty || change.Property == ExplorerProperty) && this.IsAttachedToVisualTree())
        {
            ReleaseEditing();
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
        ReleaseEditing();
        DetachEntrySubscription();
        DetachChildInteractionSubscriptions();
        _currentProvider = null;
        Child = null;
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        UpdateEditingState();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        UpdateEditingState();
    }

    private bool IsChildInteracting()
    {
        return IsKeyboardFocusWithin ||
            Child is ComboBox { IsDropDownOpen: true } ||
            Child is FontFamilyPicker { IsEditingOrDropDownOpen: true };
    }

    private void UpdateEditingState()
    {
        var pane = Pane;
        var entry = Entry;
        if (IsChildInteracting() && pane is not null && entry is not null)
        {
            if (!ReferenceEquals(_activeEditingPane, pane) || !ReferenceEquals(_activeEditingEntry, entry))
            {
                ReleaseEditing();
                _activeEditingPane = pane;
                _activeEditingEntry = entry;
                pane.BeginEditing(entry);
            }

            return;
        }

        ReleaseEditing();
    }

    private void ReleaseEditing()
    {
        if (_activeEditingPane is not { } pane || _activeEditingEntry is not { } entry)
        {
            return;
        }

        _activeEditingPane = null;
        _activeEditingEntry = null;
        pane.EndEditing(entry);
    }

    private void AttachChildInteractionSubscriptions(Control? editor)
    {
        DetachChildInteractionSubscriptions();
        if (editor is ComboBox combo)
        {
            _subscribedCombo = combo;
            combo.DropDownOpened += OnChildInteractionChanged;
            combo.DropDownClosed += OnChildInteractionChanged;
        }
        else if (editor is FontFamilyPicker picker)
        {
            _subscribedFontPicker = picker;
            picker.DropDownOpened += OnChildInteractionChanged;
            picker.DropDownClosed += OnChildInteractionChanged;
        }
    }

    private void DetachChildInteractionSubscriptions()
    {
        if (_subscribedCombo is not null)
        {
            _subscribedCombo.DropDownOpened -= OnChildInteractionChanged;
            _subscribedCombo.DropDownClosed -= OnChildInteractionChanged;
            _subscribedCombo = null;
        }

        if (_subscribedFontPicker is not null)
        {
            _subscribedFontPicker.DropDownOpened -= OnChildInteractionChanged;
            _subscribedFontPicker.DropDownClosed -= OnChildInteractionChanged;
            _subscribedFontPicker = null;
        }
    }

    private void OnChildInteractionChanged(object? sender, EventArgs e)
    {
        UpdateEditingState();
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
        DetachChildInteractionSubscriptions();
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

        AttachChildInteractionSubscriptions(editor);
        Child = editor;
    }
}
