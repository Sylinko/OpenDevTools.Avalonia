using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;

namespace OpenDevTools.Avalonia.Controls;

/// <summary>
/// Lightweight single-selection segmented switcher without ScrollViewer or virtualization overhead.
/// Supports two-way binding via <see cref="SelectedOption"/> against <see cref="SegmentedControlItem.Value"/>
/// (or raw data items when bound via <see cref="ItemsControl.ItemsSource"/>).
/// </summary>
internal sealed class SegmentedControl : SelectingItemsControl
{
    public static readonly StyledProperty<object?> SelectedOptionProperty =
        AvaloniaProperty.Register<SegmentedControl, object?>(
            nameof(SelectedOption),
            defaultBindingMode: BindingMode.TwoWay);

    private bool _isSyncing;

    static SegmentedControl()
    {
        SelectionModeProperty.OverrideDefaultValue<SegmentedControl>(SelectionMode.Single);
        SelectedOptionProperty.Changed.AddClassHandler<SegmentedControl>((control, _) => control.SyncSelectionFromOption());
        ItemsSourceProperty.Changed.AddClassHandler<SegmentedControl>((control, _) => control.SyncSelectionFromOption());
    }

    public SegmentedControl()
    {
        SelectionChanged += OnSelectionChanged;
        Items.CollectionChanged += (_, _) => SyncSelectionFromOption();
    }

    public object? SelectedOption
    {
        get => GetValue(SelectedOptionProperty);
        set => SetValue(SelectedOptionProperty, value);
    }

    internal void SelectContainer(SegmentedControlItem container)
    {
        var index = IndexFromContainer(container);
        if (index >= 0)
        {
            SelectedIndex = index;
        }
    }

    public override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey)
    {
        return new SegmentedControlItem();
    }

    public override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
    {
        recycleKey = null;
        return item is not SegmentedControlItem;
    }

    public override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        base.PrepareContainerForItemOverride(container, item, index);
        if (container is SegmentedControlItem segItem)
        {
            var effectiveValue = segItem.Value ?? (ReferenceEquals(segItem, item) ? segItem.Content : item);
            if (SelectedOption is not null && Equals(effectiveValue, SelectedOption))
            {
                _isSyncing = true;
                try
                {
                    SelectedIndex = index;
                }
                finally
                {
                    _isSyncing = false;
                }
            }
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SyncSelectionFromOption();
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        SyncSelectionFromOption();
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isSyncing)
        {
            return;
        }

        object? nextOption;
        if (SelectedItem is SegmentedControlItem segItem)
        {
            nextOption = segItem.Value ?? segItem.Content;
        }
        else if (SelectedIndex >= 0 && ContainerFromIndex(SelectedIndex) is SegmentedControlItem { Value: { } containerVal })
        {
            nextOption = containerVal;
        }
        else
        {
            nextOption = SelectedItem;
        }

        _isSyncing = true;
        try
        {
            SetCurrentValue(SelectedOptionProperty, nextOption);
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void SyncSelectionFromOption()
    {
        if (_isSyncing)
        {
            return;
        }

        var target = SelectedOption;
        _isSyncing = true;
        try
        {
            if (target is null)
            {
                SelectedIndex = -1;
                return;
            }

            var count = ItemCount;
            for (var i = 0; i < count; i++)
            {
                var rawItem = Items.Count > i ? Items[i] : null;
                if (rawItem is SegmentedControlItem directItem)
                {
                    if (Equals(directItem.Value ?? directItem.Content, target))
                    {
                        SelectedIndex = i;
                        return;
                    }
                }
                else if (Equals(rawItem, target))
                {
                    SelectedIndex = i;
                    return;
                }
                else if (ContainerFromIndex(i) is SegmentedControlItem container &&
                         Equals(container.Value ?? rawItem, target))
                {
                    SelectedIndex = i;
                    return;
                }
            }

            if (count > 0)
            {
                SelectedIndex = -1;
            }
        }
        finally
        {
            _isSyncing = false;
        }
    }
}

[PseudoClasses(":selected")]
internal sealed class SegmentedControlItem : ContentControl, ISelectable
{
    public static readonly StyledProperty<bool> IsSelectedProperty =
        SelectingItemsControl.IsSelectedProperty.AddOwner<SegmentedControlItem>();

    public static readonly StyledProperty<object?> ValueProperty =
        AvaloniaProperty.Register<SegmentedControlItem, object?>(nameof(Value));

    static SegmentedControlItem()
    {
        IsSelectedProperty.Changed.AddClassHandler<SegmentedControlItem>((item, e) =>
            item.PseudoClasses.Set(":selected", e.GetNewValue<bool>()));
    }

    public bool IsSelected
    {
        get => GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    public object? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed &&
            ItemsControl.ItemsControlFromItemContainer(this) is SegmentedControl parent)
        {
            parent.SelectContainer(this);
            e.Handled = true;
        }
    }
}
