using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace ClassicDiagnostics.Avalonia.Views.Changes;

internal partial class ChangesView : UserControl
{
    public ChangesView()
    {
        InitializeComponent();
    }

    private static bool IsInteractiveChild(object? source, Visual stopAt)
    {
        var current = source as Visual;
        while (current is not null && !ReferenceEquals(current, stopAt))
        {
            if (current is Button or ToggleButton or CheckBox)
            {
                return true;
            }

            current = current.GetVisualParent();
        }

        return false;
    }

    private void OnGroupHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Visual host &&
            !IsInteractiveChild(e.Source, host) &&
            host.DataContext is ChangeGroupViewModel group)
        {
            group.FocusGroupCommand.Execute(null);
        }
    }

    private void OnRowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Visual host &&
            !IsInteractiveChild(e.Source, host) &&
            host.DataContext is ChangeItemViewModel item)
        {
            item.FocusCommand.Execute(null);
        }
    }
}
