using System.Collections.ObjectModel;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Inspection.Properties;

namespace ClassicDiagnostics.Avalonia.Controls;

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

    public RelayCommand ResetCommand { get; }

    private readonly FontFamilyCatalog _catalog;
    private readonly ObservableCollection<FontFamilyCatalog.Item> _items;
    private AutoCompleteBox? _autoCompleteBox;
    private FontFamilyCatalog.Item? _committedItem;
    private FontFamilyCatalog.Item? _transientItem;
    private string? _lastFilterText;
    private string _normalizedFilterText = string.Empty;
    private bool _isSynchronizing;
    private bool _cancelPendingSelection;

    public FontFamilyPicker() : this(FontFamilyCatalog.Shared)
    {
    }

    internal FontFamilyPicker(FontFamilyCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
        _items = [.. catalog.Items];
        ExpandCommand = new RelayCommand(Expand);
        ResetCommand = new RelayCommand(Reset);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_autoCompleteBox is not null)
        {
            _autoCompleteBox.SelectionChanged -= HandleSelectionChanged;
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
        _autoCompleteBox.DropDownClosed += HandleDropDownClosed;
        _autoCompleteBox.KeyDown += HandleKeyDown;
        _autoCompleteBox.LostFocus += HandleLostFocus;

        SynchronizeEditor();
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

    internal void Expand()
    {
        if (_autoCompleteBox is not { IsDropDownOpen: false })
        {
            return;
        }

        _autoCompleteBox.SetCurrentValue(AutoCompleteBox.SelectedItemProperty, null);
        _autoCompleteBox.SetCurrentValue(AutoCompleteBox.TextProperty, string.Empty);
        _autoCompleteBox.SetCurrentValue(AutoCompleteBox.IsDropDownOpenProperty, true);
    }

    internal void Reset()
    {
        RemoveTransientItem();
        _cancelPendingSelection = false;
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

        ToolTip.SetTip(_autoCompleteBox, item.ToolTip);
    }

    private void HandleDropDownClosed(object? sender, EventArgs e)
    {
        if (_cancelPendingSelection)
        {
            _cancelPendingSelection = false;
            RestoreCommittedSelection();
            return;
        }

        CommitCurrentSelectionOrRestore(allowCustomParse: false);
    }

    private void HandleKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape when _autoCompleteBox?.IsDropDownOpen == false:
                _cancelPendingSelection = false;
                RestoreCommittedSelection();
                e.Handled = true;
                break;
            case Key.Escape:
                _cancelPendingSelection = true;
                break;
            case Key.Enter:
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
            RestoreCommittedSelection();
            return;
        }

        if (_committedItem is null && rawText.Length == 0)
        {
            return;
        }

        if (_autoCompleteBox.SelectedItem is FontFamilyCatalog.Item item &&
            string.Equals(rawText, item.DisplayName, StringComparison.CurrentCultureIgnoreCase))
        {
            Commit(item);
            return;
        }

        if (allowCustomParse && rawText.Length > 0)
        {
            var matchedInstalled = _catalog.Find(rawText);
            if (matchedInstalled is not null)
            {
                Commit(matchedInstalled);
                return;
            }

            if (LooksLikeExplicitFontExpression(rawText))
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
        }

        RestoreCommittedSelection();
    }

    private void Commit(FontFamilyCatalog.Item item)
    {
        if (!ReferenceEquals(item, _transientItem))
        {
            RemoveTransientItem();
        }

        _committedItem = item;

        _isSynchronizing = true;
        try
        {
            SetCurrentValue(SelectedFontFamilyProperty, item.FontFamily);
            UpdateHasExplicitFontFamily(item.FontFamily);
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
