using Avalonia.Controls.Primitives;

namespace OpenDevTools.Avalonia.Controls;

/// <summary>
/// Persists user-dragged <see cref="GridSplitter"/> column/row sizes without writing back
/// on programmatic layout updates.
/// </summary>
internal static class SplitterPersistence
{
    public static IDisposable AttachColumnStarRatio(
        Grid grid,
        int leftColumnIndex,
        int rightColumnIndex,
        GridSplitter splitter,
        Func<double> readRatio,
        Action<double> writeRatio)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(splitter);
        ArgumentNullException.ThrowIfNull(readRatio);
        ArgumentNullException.ThrowIfNull(writeRatio);

        var ratio = ClampStarRatio(readRatio());
        grid.ColumnDefinitions[leftColumnIndex].Width = new GridLength(ratio, GridUnitType.Star);
        grid.ColumnDefinitions[rightColumnIndex].Width = new GridLength(1.0 - ratio, GridUnitType.Star);

        void OnDragCompleted(object? sender, VectorEventArgs e)
        {
            var left = grid.ColumnDefinitions[leftColumnIndex].ActualWidth;
            var right = grid.ColumnDefinitions[rightColumnIndex].ActualWidth;
            var total = left + right;
            if (total > 0 && double.IsFinite(total))
            {
                writeRatio(ClampStarRatio(left / total));
            }
        }

        splitter.AddHandler(Thumb.DragCompletedEvent, OnDragCompleted);
        return Disposable.Create(() => splitter.RemoveHandler(Thumb.DragCompletedEvent, OnDragCompleted));
    }

    public static IDisposable AttachColumnPixelWidth(
        Grid grid,
        int columnIndex,
        GridSplitter splitter,
        Func<double> readWidth,
        Action<double> writeWidth)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(splitter);
        ArgumentNullException.ThrowIfNull(readWidth);
        ArgumentNullException.ThrowIfNull(writeWidth);

        var targetColumn = grid.ColumnDefinitions[columnIndex];
        var desiredWidth = readWidth();
        if (desiredWidth <= 0 || !double.IsFinite(desiredWidth))
        {
            desiredWidth = targetColumn.Width.IsAbsolute && targetColumn.Width.Value > 0
                ? targetColumn.Width.Value
                : targetColumn.MinWidth;
        }

        void ApplyClampedWidth(double availableWidth)
        {
            if (desiredWidth <= 0 || !double.IsFinite(desiredWidth))
            {
                return;
            }

            var applied = ComputeClampedColumnWidth(grid, columnIndex, desiredWidth, availableWidth);
            if (!targetColumn.Width.IsAbsolute || Math.Abs(targetColumn.Width.Value - applied) > 0.5)
            {
                targetColumn.Width = new GridLength(applied, GridUnitType.Pixel);
            }
        }

        ApplyClampedWidth(grid.Bounds.Width);

        void OnGridSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            if (e.WidthChanged)
            {
                ApplyClampedWidth(e.NewSize.Width);
            }
        }

        void OnDragCompleted(object? sender, VectorEventArgs e)
        {
            var actual = targetColumn.ActualWidth;
            if (actual > 0 && double.IsFinite(actual))
            {
                desiredWidth = actual;
                writeWidth(actual);
            }
        }

        grid.SizeChanged += OnGridSizeChanged;
        splitter.AddHandler(Thumb.DragCompletedEvent, OnDragCompleted);
        return Disposable.Create(() =>
        {
            grid.SizeChanged -= OnGridSizeChanged;
            splitter.RemoveHandler(Thumb.DragCompletedEvent, OnDragCompleted);
        });
    }

    public static IDisposable AttachRowPixelHeight(
        Grid grid,
        int rowIndex,
        GridSplitter splitter,
        Func<double> readHeight,
        Action<double> writeHeight)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(splitter);
        ArgumentNullException.ThrowIfNull(readHeight);
        ArgumentNullException.ThrowIfNull(writeHeight);

        var targetRow = grid.RowDefinitions[rowIndex];
        var desiredHeight = readHeight();
        if (desiredHeight <= 0 || !double.IsFinite(desiredHeight))
        {
            desiredHeight = targetRow.Height.IsAbsolute && targetRow.Height.Value > 0
                ? targetRow.Height.Value
                : targetRow.MinHeight;
        }

        void ApplyClampedHeight(double availableHeight)
        {
            if (desiredHeight <= 0 || !double.IsFinite(desiredHeight))
            {
                return;
            }

            var applied = ComputeClampedRowHeight(grid, rowIndex, desiredHeight, availableHeight);
            if (!targetRow.Height.IsAbsolute || Math.Abs(targetRow.Height.Value - applied) > 0.5)
            {
                targetRow.Height = new GridLength(applied, GridUnitType.Pixel);
            }
        }

        ApplyClampedHeight(grid.Bounds.Height);

        void OnGridSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            if (e.HeightChanged)
            {
                ApplyClampedHeight(e.NewSize.Height);
            }
        }

        void OnDragCompleted(object? sender, VectorEventArgs e)
        {
            var actual = targetRow.ActualHeight;
            if (actual > 0 && double.IsFinite(actual))
            {
                desiredHeight = actual;
                writeHeight(actual);
            }
        }

        grid.SizeChanged += OnGridSizeChanged;
        splitter.AddHandler(Thumb.DragCompletedEvent, OnDragCompleted);
        return Disposable.Create(() =>
        {
            grid.SizeChanged -= OnGridSizeChanged;
            splitter.RemoveHandler(Thumb.DragCompletedEvent, OnDragCompleted);
        });
    }

    internal static double ComputeClampedColumnWidth(Grid grid, int columnIndex, double desiredWidth, double availableWidth)
    {
        var target = grid.ColumnDefinitions[columnIndex];
        var minWidth = Math.Max(0.0, target.MinWidth);
        var maxWidth = double.IsFinite(target.MaxWidth) ? target.MaxWidth : double.PositiveInfinity;
        var clamped = Math.Clamp(desiredWidth, minWidth, maxWidth);

        if (availableWidth <= 0 || !double.IsFinite(availableWidth))
        {
            return clamped;
        }

        var reservedOtherWidth = 0.0;
        for (var i = 0; i < grid.ColumnDefinitions.Count; i++)
        {
            if (i == columnIndex)
            {
                continue;
            }

            var col = grid.ColumnDefinitions[i];
            if (col.Width.IsAbsolute)
            {
                reservedOtherWidth += Math.Max(col.MinWidth, col.Width.Value);
            }
            else if (col.Width.IsAuto)
            {
                reservedOtherWidth += Math.Max(col.MinWidth, col.ActualWidth);
            }
            else
            {
                reservedOtherWidth += col.MinWidth;
            }
        }

        var maxAllowed = Math.Max(minWidth, availableWidth - reservedOtherWidth);
        return Math.Min(clamped, maxAllowed);
    }

    internal static double ComputeClampedRowHeight(Grid grid, int rowIndex, double desiredHeight, double availableHeight)
    {
        var target = grid.RowDefinitions[rowIndex];
        var minHeight = Math.Max(0.0, target.MinHeight);
        var maxHeight = double.IsFinite(target.MaxHeight) ? target.MaxHeight : double.PositiveInfinity;
        var clamped = Math.Clamp(desiredHeight, minHeight, maxHeight);

        if (availableHeight <= 0 || !double.IsFinite(availableHeight))
        {
            return clamped;
        }

        var reservedOtherHeight = 0.0;
        for (var i = 0; i < grid.RowDefinitions.Count; i++)
        {
            if (i == rowIndex)
            {
                continue;
            }

            var row = grid.RowDefinitions[i];
            if (row.Height.IsAbsolute)
            {
                reservedOtherHeight += Math.Max(row.MinHeight, row.Height.Value);
            }
            else if (row.Height.IsAuto)
            {
                reservedOtherHeight += Math.Max(row.MinHeight, row.ActualHeight);
            }
            else
            {
                reservedOtherHeight += row.MinHeight;
            }
        }

        var maxAllowed = Math.Max(minHeight, availableHeight - reservedOtherHeight);
        return Math.Min(clamped, maxAllowed);
    }

    private static double ClampStarRatio(double ratio) =>
        double.IsFinite(ratio) ? Math.Clamp(ratio, 0.05, 0.95) : 0.5;
}
