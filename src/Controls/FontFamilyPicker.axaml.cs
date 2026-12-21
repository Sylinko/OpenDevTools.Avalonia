using System.Collections.ObjectModel;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Inspection.Properties;

namespace OpenDevTools.Avalonia.Controls;

/// <summary>
/// Selects a system, embedded, or fallback <see cref="FontFamily"/> with lazy preview rendering
/// and alias-aware filtering, keeping unconfirmed search text out of the bound property.
/// </summary>
[TemplatePart(AutoCompleteBoxPartName, typeof(AutoCompleteBox), IsRequired = true)]
internal sealed class FontFamilyPicker : TemplatedControl
{
    private const string AutoCompleteBoxPartName = "PART_AutoCompleteBox";

    public static readonly StyledProperty<FontFamily?> SelectedFontFamilyProperty =
        AvaloniaProperty.Register<FontFamilyPicker, FontFamily?>(
            nameof(SelectedFontFamily),
            defaultBindingMode: BindingMode.TwoWay,
            enableDataValidation: true);

    public static readonly StyledProperty<bool> AllowNullProperty =
        AvaloniaProperty.Register<FontFamilyPicker, bool>(nameof(AllowNull));

    public static readonly DirectProperty<FontFamilyPicker, bool> HasExplicitFontFamilyProperty =
        AvaloniaProperty.RegisterDirect<FontFamilyPicker, bool>(
            nameof(HasExplicitFontFamily),
            o => o.HasExplicitFontFamily);

    public FontFamily? SelectedFontFamily
    {
        get => GetValue(SelectedFontFamilyProperty);
        set => SetValue(SelectedFontFamilyProperty, value);
    }

    public bool AllowNull
    {
        get => GetValue(AllowNullProperty);
        set => SetValue(AllowNullProperty, value);
    }

    public bool HasExplicitFontFamily
    {
        get;
        private set => SetAndRaise(HasExplicitFontFamilyProperty, ref field, value);
    }

    public RelayCommand ExpandCommand { get; }

    public RelayCommand ToggleDropDownCommand { get; }

    public RelayCommand ResetCommand { get; }

    private readonly FontFamilyCatalog _catalog;
    private readonly ObservableCollection<FontFamilyCatalog.Item> _items;
    private AutoCompleteBox? _autoCompleteBox;
    private ListBox? _dropDownListBox;
    private FontFamilyCatalog.Item? _committedItem;
    private FontFamilyCatalog.Item? _pendingDropDownItem;
    private FontFamilyCatalog.Item? _transientItem;
    private string? _lastFilterText;
    private string _normalizedFilterText = string.Empty;
    private string? _bypassFilterText;
    private bool _bypassFilterOnOpen;
    private bool _isSynchronizing;
    private bool _cancelPendingSelection;

    internal bool IsEditingOrDropDownOpen => IsKeyboardFocusWithin || _autoCompleteBox?.IsDropDownOpen == true;

    internal event EventHandler? DropDownOpened;

    internal event EventHandler? DropDownClosed;

    public FontFamilyPicker() : this(FontFamilyCatalog.Shared)
    {
    }

    internal FontFamilyPicker(FontFamilyCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
        _items = [.. catalog.Items];
        ExpandCommand = new RelayCommand(Expand);
        ToggleDropDownCommand = new RelayCommand(ToggleDropDown);
        ResetCommand = new RelayCommand(Reset);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        DetachDropDownListBox();
        if (_autoCompleteBox is not null)
        {
            _autoCompleteBox.SelectionChanged -= HandleSelectionChanged;
            _autoCompleteBox.DropDownOpened -= HandleDropDownOpened;
            _autoCompleteBox.DropDownClosed -= HandleDropDownClosed;
            _autoCompleteBox.KeyDown -= HandleKeyDown;
            _autoCompleteBox.LostFocus -= HandleLostFocus;
        }

        base.OnApplyTemplate(e);

        _autoCompleteBox = e.NameScope.Find<AutoCompleteBox>(AutoCompleteBoxPartName);
        if (_autoCompleteBox is null)
        {
            return;
        }

        _autoCompleteBox.ItemsSource = _items;
        _autoCompleteBox.ValueMemberBinding = CompiledBinding.Create((FontFamilyCatalog.Item i) => i.DisplayName);
        _autoCompleteBox.ItemFilter = FilterItem;
        _autoCompleteBox.SelectionChanged += HandleSelectionChanged;
        _autoCompleteBox.DropDownOpened += HandleDropDownOpened;
        _autoCompleteBox.DropDownClosed += HandleDropDownClosed;
        _autoCompleteBox.KeyDown += HandleKeyDown;
        _autoCompleteBox.LostFocus += HandleLostFocus;

        SynchronizeEditor();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DetachDropDownListBox();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedFontFamilyProperty && !_isSynchronizing)
        {
            ApplyExternalValue(change.GetNewValue<FontFamily?>());
        }
        else if (change.Property == AllowNullProperty)
        {
            UpdateHasExplicitFontFamily(SelectedFontFamily);
        }
    }

    protected override void UpdateDataValidation(AvaloniaProperty property, BindingValueType state, Exception? error)
    {
        if (property == SelectedFontFamilyProperty && _autoCompleteBox is not null)
        {
            DataValidationErrors.SetError(_autoCompleteBox, error);
        }
    }

    internal void ToggleDropDown()
    {
        if (_autoCompleteBox is null)
        {
            return;
        }

        if (_autoCompleteBox.IsDropDownOpen)
        {
            _autoCompleteBox.SetCurrentValue(AutoCompleteBox.IsDropDownOpenProperty, false);
        }
        else
        {
            Expand();
        }
    }

    internal void Expand()
    {
        if (_autoCompleteBox is not { IsDropDownOpen: false })
        {
            return;
        }

        // Preserve the committed display name so opening the list never flashes the placeholder.
        _bypassFilterText = _autoCompleteBox.Text;
        _bypassFilterOnOpen = true;
        _autoCompleteBox.SetCurrentValue(AutoCompleteBox.IsDropDownOpenProperty, true);
    }

    internal void Reset()
    {
        RemoveTransientItem();
        _cancelPendingSelection = false;
        _pendingDropDownItem = null;
        _bypassFilterOnOpen = false;
        _bypassFilterText = null;
        _autoCompleteBox?.SetCurrentValue(AutoCompleteBox.IsDropDownOpenProperty, false);

        var resetValue = AllowNull ? null : FontFamily.Default;
        _committedItem = resetValue is null ? null : ResolveItem(resetValue, insertIfTransient: true);

        _isSynchronizing = true;
        try
        {
            SetCurrentValue(SelectedFontFamilyProperty, resetValue);
            UpdateHasExplicitFontFamily(resetValue);
            SynchronizeEditorCore();
        }
        finally
        {
            _isSynchronizing = false;
        }
    }

    private bool FilterItem(string? searchText, object? value)
    {
        if (value is not FontFamilyCatalog.Item item)
        {
            return false;
        }

        if (_bypassFilterOnOpen)
        {
            if (string.Equals(searchText, _bypassFilterText, StringComparison.Ordinal))
            {
                return true;
            }

            _bypassFilterOnOpen = false;
            _bypassFilterText = null;
        }

        if (!string.Equals(searchText, _lastFilterText, StringComparison.Ordinal))
        {
            _lastFilterText = searchText;
            _normalizedFilterText = FontFamilyCatalog.NormalizeSearchText(searchText);
        }

        return item.Matches(_normalizedFilterText);
    }

    private void HandleSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isSynchronizing || _autoCompleteBox?.SelectedItem is not FontFamilyCatalog.Item item)
        {
            return;
        }

        _pendingDropDownItem = item;
        ToolTip.SetTip(_autoCompleteBox, item.ToolTip);

        if (!_autoCompleteBox.IsDropDownOpen)
        {
            Commit(item);
        }
    }

    private void HandleDropDownOpened(object? sender, EventArgs e)
    {
        DetachDropDownListBox();
        if (_autoCompleteBox is null)
        {
            return;
        }

        var popup = _autoCompleteBox.GetTemplateChildren().OfType<Popup>().FirstOrDefault(p => p.Name == "PART_Popup");
        if (popup?.Child?.FindDescendantOfType<ListBox>() is { } listBox)
        {
            _dropDownListBox = listBox;
            _dropDownListBox.AddHandler(PointerReleasedEvent, HandleDropDownListBoxPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        }

        DropDownOpened?.Invoke(this, EventArgs.Empty);
    }

    private void DetachDropDownListBox()
    {
        if (_dropDownListBox is not null)
        {
            _dropDownListBox.RemoveHandler(PointerReleasedEvent, HandleDropDownListBoxPointerReleased);
            _dropDownListBox = null;
        }
    }

    private void HandleDropDownListBoxPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left || _isSynchronizing)
        {
            return;
        }

        var itemContainer = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault();
        if (itemContainer?.DataContext is FontFamilyCatalog.Item clickedItem)
        {
            _pendingDropDownItem = clickedItem;
            Commit(clickedItem);
            _autoCompleteBox?.SetCurrentValue(AutoCompleteBox.IsDropDownOpenProperty, false);
        }
    }

    private void HandleDropDownClosed(object? sender, EventArgs e)
    {
        DetachDropDownListBox();
        _bypassFilterOnOpen = false;
        _bypassFilterText = null;
        if (_cancelPendingSelection)
        {
            _cancelPendingSelection = false;
            _pendingDropDownItem = null;
            RestoreCommittedSelection();
            DropDownClosed?.Invoke(this, EventArgs.Empty);
            return;
        }

        CommitCurrentSelectionOrRestore(allowCustomParse: false);
        DropDownClosed?.Invoke(this, EventArgs.Empty);
    }

    private void HandleKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape when _autoCompleteBox?.IsDropDownOpen == false:
                _cancelPendingSelection = false;
                _pendingDropDownItem = null;
                RestoreCommittedSelection();
                e.Handled = true;
                break;
            case Key.Escape:
                _cancelPendingSelection = true;
                break;
            case Key.Enter when _autoCompleteBox?.IsDropDownOpen == false:
                CommitCurrentSelectionOrRestore(allowCustomParse: true);
                e.Handled = true;
                break;
        }
    }

    private void HandleLostFocus(object? sender, FocusChangedEventArgs e)
    {
        if (!IsKeyboardFocusWithin)
        {
            CommitCurrentSelectionOrRestore(allowCustomParse: false);
        }
    }

    private void ApplyExternalValue(FontFamily? value)
    {
        RemoveTransientItem();
        _pendingDropDownItem = null;

        if (value is null)
        {
            _committedItem = null;
            UpdateHasExplicitFontFamily(null);
            SynchronizeEditor();
            return;
        }

        _committedItem = ResolveItem(value, insertIfTransient: true);
        UpdateHasExplicitFontFamily(value);
        SynchronizeEditor();
    }

    private FontFamilyCatalog.Item ResolveItem(FontFamily value, bool insertIfTransient)
    {
        var isDefault = Equals(value, FontFamily.Default) ||
            string.Equals(value.Name, FontFamily.DefaultFontFamilyName, StringComparison.OrdinalIgnoreCase);
        var isEmbeddedOrStack = value.Key is not null || value.Name.Contains(',');

        if (!isDefault && !isEmbeddedOrStack && _catalog.Find(value.Name) is { } installed)
        {
            return installed;
        }

        var item = isDefault || isEmbeddedOrStack
            ? FontFamilyCatalog.CreateCustomItem(value)
            : FontFamilyCatalog.CreateMissingItem(value.Name);

        if (insertIfTransient)
        {
            _transientItem = item;
            _items.Insert(0, item);
        }

        return item;
    }

    private void CommitCurrentSelectionOrRestore(bool allowCustomParse)
    {
        if (_isSynchronizing || _autoCompleteBox is null)
        {
            return;
        }

        var rawText = _autoCompleteBox.Text?.Trim() ?? string.Empty;

        // If nothing changed from the committed selection, do not re-emit or promote Unset/Style values.
        if (_committedItem is not null &&
            string.Equals(rawText, _committedItem.DisplayName, StringComparison.CurrentCultureIgnoreCase))
        {
            _pendingDropDownItem = null;
            RestoreCommittedSelection();
            return;
        }

        if (_committedItem is null && rawText.Length == 0)
        {
            _pendingDropDownItem = null;
            return;
        }

        if (_autoCompleteBox.SelectedItem is FontFamilyCatalog.Item item &&
            string.Equals(rawText, item.DisplayName, StringComparison.CurrentCultureIgnoreCase))
        {
            Commit(item);
            return;
        }

        if (_pendingDropDownItem is { } pendingItem &&
            string.Equals(rawText, pendingItem.DisplayName, StringComparison.CurrentCultureIgnoreCase))
        {
            Commit(pendingItem);
            return;
        }

        if (rawText.Length > 0 && _catalog.Find(rawText) is { } matchedInstalled)
        {
            Commit(matchedInstalled);
            return;
        }

        if (allowCustomParse && rawText.Length > 0 && LooksLikeExplicitFontExpression(rawText))
        {
            try
            {
                var parsed = FontFamily.Parse(rawText);
                RemoveTransientItem();
                var customItem = ResolveItem(parsed, insertIfTransient: true);
                Commit(customItem);
                return;
            }
            catch
            {
                // Fall through to restore committed selection on invalid syntax.
            }
        }

        _pendingDropDownItem = null;
        RestoreCommittedSelection();
    }

    private void Commit(FontFamilyCatalog.Item item)
    {
        _pendingDropDownItem = null;
        if (!ReferenceEquals(item, _transientItem))
        {
            RemoveTransientItem();
        }

        _committedItem = item;

        _isSynchronizing = true;
        try
        {
            SetCurrentValue(SelectedFontFamilyProperty, item.FontFamily);
            var actual = SelectedFontFamily;
            if (!Equals(actual, item.FontFamily))
            {
                RemoveTransientItem();
                _committedItem = actual is null ? null : ResolveItem(actual, insertIfTransient: true);
            }

            UpdateHasExplicitFontFamily(actual);
            SynchronizeEditorCore();
        }
        finally
        {
            _isSynchronizing = false;
        }
    }

    private void UpdateHasExplicitFontFamily(FontFamily? value)
    {
        if (value is null)
        {
            HasExplicitFontFamily = false;
            return;
        }

        if (AllowNull)
        {
            HasExplicitFontFamily = true;
            return;
        }

        HasExplicitFontFamily = !Equals(value, FontFamily.Default) &&
            !string.Equals(value.Name, FontFamily.DefaultFontFamilyName, StringComparison.OrdinalIgnoreCase);
    }

    private void RestoreCommittedSelection() => SynchronizeEditor();

    private void SynchronizeEditor()
    {
        _isSynchronizing = true;
        try
        {
            SynchronizeEditorCore();
        }
        finally
        {
            _isSynchronizing = false;
        }
    }

    private void SynchronizeEditorCore()
    {
        if (_autoCompleteBox is null)
        {
            return;
        }

        _autoCompleteBox.SetCurrentValue(AutoCompleteBox.SelectedItemProperty, _committedItem);
        _autoCompleteBox.SetCurrentValue(AutoCompleteBox.TextProperty, _committedItem?.DisplayName ?? string.Empty);
        ToolTip.SetTip(_autoCompleteBox, _committedItem?.ToolTip);
    }

    private void RemoveTransientItem()
    {
        if (_transientItem is null)
        {
            return;
        }

        _items.Remove(_transientItem);
        _transientItem = null;
    }

    private static bool LooksLikeExplicitFontExpression(string text)
    {
        return text.Contains('#') ||
            text.Contains(',') ||
            text.Contains("avares://", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(text, FontFamily.DefaultFontFamilyName, StringComparison.OrdinalIgnoreCase);
    }
}
