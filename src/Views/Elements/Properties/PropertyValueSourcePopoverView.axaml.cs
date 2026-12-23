using OpenDevTools.Avalonia.Inspection.Properties.ValueSource;

namespace OpenDevTools.Avalonia.Views.Elements.Properties;

internal partial class PropertyValueSourcePopoverView : DevUserControl<PropertyValueSourcePopoverViewModel>
{
    public PropertyValueSourcePopoverView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnPopoverKeyDown, RoutingStrategies.Bubble, handledEventsToo: false);
    }

    private void OnPopoverKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        if (e.Source is Visual sourceVisual &&
            sourceVisual.GetSelfAndVisualAncestors().Any(static v =>
                v is ComboBox { IsDropDownOpen: true } or AutoCompleteBox { IsDropDownOpen: true }))
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                vm.CloseCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Enter when vm is { IsEditTab: true, CanEdit: true } && e.Source is TextBox { Tag: not "FilterOnly" }:
                vm.ApplyExpressionCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void OnScopedResourceDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ViewModel is not { } vm || e.Source is not Visual sourceVisual)
        {
            return;
        }

        if (sourceVisual.GetSelfAndVisualAncestors().Any(static v => v is Button))
        {
            return;
        }

        if (sourceVisual.GetSelfAndVisualAncestors()
                .OfType<ListBoxItem>()
                .Select(static item => item.DataContext as ScopedResourceDisplayItem)
                .FirstOrDefault(static item => item is not null) is { } selected)
        {
            vm.DynamicResourceEditor.SelectAndApplyCommand.Execute(selected);
            e.Handled = true;
        }
    }
}
