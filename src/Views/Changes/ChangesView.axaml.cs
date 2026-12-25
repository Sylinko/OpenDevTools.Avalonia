using Avalonia.Controls.Primitives;
using OpenDevTools.Avalonia.Controls;

namespace OpenDevTools.Avalonia.Views.Changes;

internal partial class ChangesView : DevUserControl<ChangesViewModel>
{
    public ChangesView()
    {
        InitializeComponent();
    }

    protected override void OnViewModelAttached(ChangesViewModel viewModel, CompositeDisposable subscriptions)
    {
        if (ChangesSplitGrid is not null && ChangesSplitter is not null)
        {
            subscriptions.Add(SplitterPersistence.AttachColumnPixelWidth(
                ChangesSplitGrid,
                columnIndex: 2,
                ChangesSplitter,
                () => viewModel.Settings.ChangesPreviewPaneWidth,
                width => viewModel.Settings.ChangesPreviewPaneWidth = width));
        }
    }

    public void FocusFilterBox()
    {
        ChangesFilterBox?.Focus();
        ChangesFilterBox?.SelectAll();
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
            e.GetCurrentPoint(host).Properties.IsLeftButtonPressed &&
            !IsInteractiveChild(e.Source, host) &&
            host.DataContext is ChangeGroupViewModel group)
        {
            group.FocusGroupCommand.Execute(null);
            group.ToggleExpandCommand.Execute(null);
            e.Handled = true;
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
