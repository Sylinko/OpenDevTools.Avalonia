namespace OpenDevTools.Avalonia.Controls;

/// <summary>
/// Shared chrome helpers for grouped <see cref="ListBox"/> views with sticky section headers and jump menus.
/// </summary>
internal static class GroupedListChromeHelper
{
    public static void UpdateStickyGroupHeader<TEntry>(
        ListBox listBox,
        ScrollViewer? scrollViewer,
        Border stickyHeader,
        TextBlock stickyHeaderText,
        double fallbackStickyHeight,
        Func<TEntry, string?> getGroupHeaderText,
        Func<TEntry, bool> isFirstInGroup)
        where TEntry : class
    {
        if (scrollViewer is null || scrollViewer.Offset.Y <= 0.5)
        {
            stickyHeader.IsVisible = false;
            stickyHeader.RenderTransform = null;
            return;
        }

        string? topGroupTitle = null;
        var nextHeaderOffset = double.PositiveInfinity;
        var foundTop = false;
        var stickyHeight = stickyHeader.Bounds.Height > 0 ? stickyHeader.Bounds.Height : fallbackStickyHeight;

        foreach (var item in listBox.GetRealizedContainers()
                     .OfType<ListBoxItem>()
                     .OrderBy(i => i.TranslatePoint(default, scrollViewer)?.Y ?? double.MaxValue))
        {
            if (item.DataContext is not TEntry entry)
            {
                continue;
            }

            if (item.TranslatePoint(default, scrollViewer) is not { } point)
            {
                continue;
            }

            var bottom = point.Y + item.Bounds.Height;
            if (!foundTop && bottom > 1.0)
            {
                topGroupTitle = getGroupHeaderText(entry);
                foundTop = true;
                continue;
            }

            if (foundTop && isFirstInGroup(entry) && point.Y > 0 && point.Y < stickyHeight)
            {
                nextHeaderOffset = point.Y;
                break;
            }

            if (point.Y >= stickyHeight)
            {
                break;
            }
        }

        if (string.IsNullOrEmpty(topGroupTitle))
        {
            stickyHeader.IsVisible = false;
            stickyHeader.RenderTransform = null;
            return;
        }

        stickyHeaderText.Text = topGroupTitle;
        stickyHeader.IsVisible = true;
        stickyHeader.RenderTransform = nextHeaderOffset < stickyHeight
            ? new TranslateTransform(0, nextHeaderOffset - stickyHeight)
            : null;
    }

    public static void ShowGroupJumpMenu<TEntry>(
        Control anchor,
        IReadOnlyList<(string Title, int Count, TEntry FirstEntry)> groups,
        Action<TEntry> onJump)
        where TEntry : class
    {
        if (groups.Count == 0)
        {
            return;
        }

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        TEntry? pendingJumpTarget = null;
        foreach (var (title, count, firstEntry) in groups)
        {
            var captured = firstEntry;
            var menuItem = new MenuItem
            {
                Header = $"{title} ({count})",
            };
            menuItem.Click += (_, _) => pendingJumpTarget = captured;
            menu.Items.Add(menuItem);
        }

        menu.Closed += (_, _) =>
        {
            if (pendingJumpTarget is not { } target)
            {
                return;
            }

            pendingJumpTarget = null;
            onJump(target);
        };

        menu.ShowAt(anchor);
    }
}

/// <summary>
/// Tracks pointer drag state for an in-table column resizer grip.
/// </summary>
internal sealed class ColumnResizerDragHandler
{
    private bool _isDragging;
    private Point _dragStart;
    private double _startWidth;

    public void OnPointerPressed(
        Control coordinateSpace,
        Border resizer,
        PointerPressedEventArgs e,
        double currentWidth,
        Action resetToDefault)
    {
        if (!e.GetCurrentPoint(resizer).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            resetToDefault();
            e.Handled = true;
            return;
        }

        _isDragging = true;
        _dragStart = e.GetPosition(coordinateSpace);
        _startWidth = currentWidth;
        resizer.Classes.Add("dragging");
        e.Pointer.Capture(resizer);
        e.Handled = true;
    }

    public void OnPointerMoved(Control coordinateSpace, PointerEventArgs e, Action<double> applyWidth)
    {
        if (!_isDragging)
        {
            return;
        }

        applyWidth(_startWidth + (e.GetPosition(coordinateSpace).X - _dragStart.X));
        e.Handled = true;
    }

    public void OnPointerReleased(Border resizer, PointerReleasedEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        resizer.Classes.Remove("dragging");
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    public void OnPointerCaptureLost(Border resizer)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        resizer.Classes.Remove("dragging");
    }
}
