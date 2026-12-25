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

        var initial = readWidth();
        if (initial > 0 && double.IsFinite(initial))
        {
            grid.ColumnDefinitions[columnIndex].Width = new GridLength(initial, GridUnitType.Pixel);
        }

        void OnDragCompleted(object? sender, VectorEventArgs e)
        {
            var actual = grid.ColumnDefinitions[columnIndex].ActualWidth;
            if (actual > 0 && double.IsFinite(actual))
            {
                writeWidth(actual);
            }
        }

        splitter.AddHandler(Thumb.DragCompletedEvent, OnDragCompleted);
        return Disposable.Create(() => splitter.RemoveHandler(Thumb.DragCompletedEvent, OnDragCompleted));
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

        var initial = readHeight();
        if (initial > 0 && double.IsFinite(initial))
        {
            grid.RowDefinitions[rowIndex].Height = new GridLength(initial, GridUnitType.Pixel);
        }

        void OnDragCompleted(object? sender, VectorEventArgs e)
        {
            var actual = grid.RowDefinitions[rowIndex].ActualHeight;
            if (actual > 0 && double.IsFinite(actual))
            {
                writeHeight(actual);
            }
        }

        splitter.AddHandler(Thumb.DragCompletedEvent, OnDragCompleted);
        return Disposable.Create(() => splitter.RemoveHandler(Thumb.DragCompletedEvent, OnDragCompleted));
    }

    private static double ClampStarRatio(double ratio) =>
        double.IsFinite(ratio) ? Math.Clamp(ratio, 0.05, 0.95) : 0.5;
}
