using Avalonia.Layout;

namespace OpenDevTools.Avalonia.Controls;

internal interface IOverflowTabItem : INotifyPropertyChanged
{
    string Title { get; }

    DevIconKind IconKind { get; }

    bool IsSelected { get; }

    int BadgeCount { get; }

    bool IsDangerBadge => false;

    ICommand SelectCommand { get; }
}

/// <summary>
/// Toolbar-style tab strip that keeps visible tabs at full <c>Icon + Title</c> width and overflows
/// trailing tabs that no longer fit into a trailing <c>»</c> <see cref="MenuFlyout"/>.
/// </summary>
internal sealed class OverflowTabBar : Panel
{
    public static readonly StyledProperty<IReadOnlyList<IOverflowTabItem>?> ItemsSourceProperty =
        AvaloniaProperty.Register<OverflowTabBar, IReadOnlyList<IOverflowTabItem>?>(nameof(ItemsSource));

    private readonly List<TabSlot> _slots = [];
    private readonly List<IOverflowTabItem> _overflowItems = [];
    private readonly Button _overflowButton;
    private int _visibleCount;
    private bool _hasSelectedInOverflow;

    public OverflowTabBar()
    {
        ClipToBounds = true;

        _overflowButton = new Button
        {
            Classes = { "dev-icon-btn" },
            Width = 24,
            Height = 22,
            VerticalAlignment = VerticalAlignment.Center,
            Content = new DevIcon { Kind = DevIconKind.ChevronsRight, Size = 13 },
        };
        ToolTip.SetTip(_overflowButton, "More tabs");
        _overflowButton.Click += OnOverflowButtonClick;
        Children.Add(_overflowButton);
    }

    public IReadOnlyList<IOverflowTabItem>? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    internal int VisibleTabCount => _visibleCount;

    internal IReadOnlyList<IOverflowTabItem> OverflowItems => _overflowItems;

    internal bool HasSelectedInOverflow => _hasSelectedInOverflow;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsSourceProperty)
        {
            RebuildTabs();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        foreach (var slot in _slots)
        {
            slot.Item.PropertyChanged -= OnItemPropertyChanged;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        foreach (var slot in _slots)
        {
            slot.Item.PropertyChanged -= OnItemPropertyChanged;
            slot.Item.PropertyChanged += OnItemPropertyChanged;
            slot.SyncSelected();
            slot.SyncBadge();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var infinite = new Size(double.PositiveInfinity, availableSize.Height);
        var maxHeight = 0.0;
        var totalWidth = 0.0;

        foreach (var slot in _slots)
        {
            slot.Button.Measure(infinite);
            totalWidth += slot.Button.DesiredSize.Width;
            maxHeight = Math.Max(maxHeight, slot.Button.DesiredSize.Height);
        }

        _overflowButton.Measure(infinite);
        maxHeight = Math.Max(maxHeight, _overflowButton.DesiredSize.Height);

        var finalWidth = double.IsInfinity(availableSize.Width)
            ? totalWidth
            : Math.Min(totalWidth, availableSize.Width);

        return new Size(finalWidth, maxHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _overflowItems.Clear();
        var overflowWidth = _overflowButton.DesiredSize.Width;
        var count = _slots.Count;

        // First check if all tabs fit without the overflow button.
        var totalWidth = 0.0;
        foreach (var slot in _slots)
        {
            totalWidth += slot.Button.DesiredSize.Width;
        }

        var needsOverflow = totalWidth > finalSize.Width + 0.5;
        var budget = needsOverflow ? Math.Max(0, finalSize.Width - overflowWidth) : finalSize.Width;

        var x = 0.0;
        var visibleCount = 0;
        var selectedInOverflow = false;

        for (var i = 0; i < count; i++)
        {
            var slot = _slots[i];
            var width = slot.Button.DesiredSize.Width;
            if (visibleCount == i && x + width <= budget + 0.5)
            {
                slot.Button.Opacity = 1;
                slot.Button.IsHitTestVisible = true;
                slot.Button.Focusable = true;
                slot.Button.Arrange(new Rect(x, (finalSize.Height - slot.Button.DesiredSize.Height) * 0.5, width, slot.Button.DesiredSize.Height));
                x += width;
                visibleCount++;
            }
            else
            {
                slot.Button.Opacity = 0;
                slot.Button.IsHitTestVisible = false;
                slot.Button.Focusable = false;
                slot.Button.Arrange(new Rect(0, 0, 0, 0));
                _overflowItems.Add(slot.Item);
                if (slot.Item.IsSelected)
                {
                    selectedInOverflow = true;
                }
            }
        }

        _visibleCount = visibleCount;
        _hasSelectedInOverflow = selectedInOverflow;

        if (_overflowItems.Count > 0)
        {
            _overflowButton.Opacity = 1;
            _overflowButton.IsHitTestVisible = true;
            _overflowButton.Focusable = true;
            _overflowButton.Classes.Set("active", selectedInOverflow);
            _overflowButton.Arrange(new Rect(
                Math.Min(x + 2, Math.Max(0, finalSize.Width - overflowWidth)),
                (finalSize.Height - _overflowButton.DesiredSize.Height) * 0.5,
                overflowWidth,
                _overflowButton.DesiredSize.Height));
        }
        else
        {
            _overflowButton.Opacity = 0;
            _overflowButton.IsHitTestVisible = false;
            _overflowButton.Focusable = false;
            _overflowButton.Classes.Set("active", false);
            _overflowButton.Arrange(new Rect(0, 0, 0, 0));
        }

        return finalSize;
    }

    private void RebuildTabs()
    {
        foreach (var slot in _slots)
        {
            slot.Item.PropertyChanged -= OnItemPropertyChanged;
            Children.Remove(slot.Button);
        }

        _slots.Clear();
        _overflowItems.Clear();

        if (ItemsSource is { } items)
        {
            foreach (var item in items)
            {
                var badgeText = new TextBlock
                {
                    Classes = { "dev-tab-badge-text" },
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var badge = new Border
                {
                    Classes = { "dev-tab-badge" },
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = badgeText,
                };
                var content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 5,
                    Children =
                    {
                        new DevIcon { Kind = item.IconKind, Size = 13 },
                        new TextBlock { VerticalAlignment = VerticalAlignment.Center, Text = item.Title },
                        badge,
                    },
                };

                var button = new Button
                {
                    Classes = { "dev-tab" },
                    Command = item.SelectCommand,
                    Content = content,
                };

                var slot = new TabSlot(item, button, badge, badgeText);
                slot.SyncSelected();
                slot.SyncBadge();
                if (this.IsAttachedToVisualTree())
                {
                    item.PropertyChanged += OnItemPropertyChanged;
                }

                _slots.Add(slot);
                Children.Insert(Children.Count - 1, button);
            }
        }

        InvalidateMeasure();
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IOverflowTabItem.BadgeCount) or nameof(IOverflowTabItem.IsDangerBadge))
        {
            foreach (var slot in _slots)
            {
                if (ReferenceEquals(slot.Item, sender))
                {
                    slot.SyncBadge();
                }
            }

            InvalidateMeasure();
            return;
        }

        if (e.PropertyName != nameof(IOverflowTabItem.IsSelected))
        {
            return;
        }

        var selectedInOverflow = false;
        foreach (var slot in _slots)
        {
            slot.SyncSelected();
            if (_overflowItems.Contains(slot.Item) && slot.Item.IsSelected)
            {
                selectedInOverflow = true;
            }
        }

        _hasSelectedInOverflow = selectedInOverflow;
        _overflowButton.Classes.Set("active", selectedInOverflow);
    }

    private void OnOverflowButtonClick(object? sender, RoutedEventArgs e)
    {
        if (_overflowItems.Count == 0)
        {
            return;
        }

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var item in _overflowItems)
        {
            var menuItem = new MenuItem
            {
                Header = item.BadgeCount > 0 ? $"{item.Title} ({item.BadgeCount})" : item.Title,
                Command = item.SelectCommand,
                Icon = new DevIcon { Kind = item.IconKind, Size = 13 },
                FontWeight = item.IsSelected ? FontWeight.SemiBold : FontWeight.Normal,
            };
            menu.Items.Add(menuItem);
        }

        menu.ShowAt(_overflowButton);
    }

    private sealed record TabSlot(IOverflowTabItem Item, Button Button, Border Badge, TextBlock BadgeText)
    {
        public void SyncSelected()
        {
            Button.Classes.Set("active", Item.IsSelected);
        }

        public void SyncBadge()
        {
            var count = Item.BadgeCount;
            Badge.IsVisible = count > 0;
            Badge.Classes.Set("danger", Item.IsDangerBadge);
            BadgeText.Text = count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);
        }
    }
}
