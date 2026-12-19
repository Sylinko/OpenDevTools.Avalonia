using Avalonia.Interactivity;
using ClassicDiagnostics.Avalonia.Controls;

namespace ClassicDiagnostics.Avalonia.Views.Elements.Properties.Editors.Flyouts;

internal partial class BrushEditorView : DevUserControl<BrushEditorViewModel>
{
    public BrushEditorView()
    {
        InitializeComponent();
    }

    private void OnOpacityCommitRequested(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyOpacityText(e.Text) is false)
        {
            e.IsCancelled = true;
        }
    }

    private void OnAngleCommitRequested(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyAngleText(e.Text) is false)
        {
            e.IsCancelled = true;
        }
    }

    private void OnStartPointCommitRequested(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyStartPoint(e.Text) is false)
        {
            e.IsCancelled = true;
        }
    }

    private void OnEndPointCommitRequested(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyEndPoint(e.Text) is false)
        {
            e.IsCancelled = true;
        }
    }

    private void OnCenterCommitRequested(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyCenter(e.Text) is false)
        {
            e.IsCancelled = true;
        }
    }

    private void OnOriginCommitRequested(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyOrigin(e.Text) is false)
        {
            e.IsCancelled = true;
        }
    }

    private void OnRadiusXCommitRequested(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyRadiusX(e.Text) is false)
        {
            e.IsCancelled = true;
        }
    }

    private void OnRadiusYCommitRequested(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyRadiusY(e.Text) is false)
        {
            e.IsCancelled = true;
        }
    }

    private void OnStopSwatchClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: GradientStopItemViewModel stop } btn)
        {
            return;
        }

        var pickerVm = new DevColorPickerViewModel(stop.Color);
        pickerVm.UserColorChanged += color => stop.Color = color;
        var flyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            Content = new DevColorPicker { DataContext = pickerVm },
        };
        flyout.ShowAt(btn);
    }

    private void OnStopHexCommitRequested(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (sender is CommitTextBox { DataContext: GradientStopItemViewModel stop } && !stop.ApplyHex(e.Text))
        {
            e.IsCancelled = true;
        }
    }

    private void OnStopOffsetCommitRequested(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (sender is CommitTextBox { DataContext: GradientStopItemViewModel stop } && !stop.ApplyOffset(e.Text))
        {
            e.IsCancelled = true;
        }
    }
}
