namespace OpenDevTools.Avalonia.Controls;

/// <summary>
/// Attached helpers for virtualized <see cref="ItemsControl"/> / <see cref="ListBox"/> views.
/// </summary>
internal static class ListBoxAssist
{
    public static readonly AttachedProperty<bool> AlternateRowsProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, bool>("AlternateRows", typeof(ListBoxAssist));

    static ListBoxAssist()
    {
        AlternateRowsProperty.Changed.AddClassHandler<ItemsControl>(OnAlternateRowsChanged);
    }

    public static bool GetAlternateRows(ItemsControl control) => control.GetValue(AlternateRowsProperty);

    public static void SetAlternateRows(ItemsControl control, bool value) => control.SetValue(AlternateRowsProperty, value);

    private static void OnAlternateRowsChanged(ItemsControl control, AvaloniaPropertyChangedEventArgs e)
    {
        control.ContainerPrepared -= OnContainerPrepared;
        control.ContainerIndexChanged -= OnContainerIndexChanged;
        control.ContainerClearing -= OnContainerClearing;

        var enabled = GetAlternateRows(control);
        if (enabled)
        {
            control.ContainerPrepared += OnContainerPrepared;
            control.ContainerIndexChanged += OnContainerIndexChanged;
            control.ContainerClearing += OnContainerClearing;
        }

        foreach (var container in control.GetRealizedContainers())
        {
            var index = control.IndexFromContainer(container);
            container.Classes.Set("alt-row", enabled && index >= 0 && (index & 1) == 1);
        }
    }

    private static void OnContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        e.Container.Classes.Set("alt-row", (e.Index & 1) == 1);
    }

    private static void OnContainerIndexChanged(object? sender, ContainerIndexChangedEventArgs e)
    {
        e.Container.Classes.Set("alt-row", (e.NewIndex & 1) == 1);
    }

    private static void OnContainerClearing(object? sender, ContainerClearingEventArgs e)
    {
        e.Container.Classes.Set("alt-row", false);
    }
}
