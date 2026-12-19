using Avalonia.Interactivity;
using ClassicDiagnostics.Avalonia.Controls;

namespace ClassicDiagnostics.Avalonia.Views.Elements.Properties.Editors.Flyouts;

internal partial class BoxShadowsEditorView : DevUserControl<BoxShadowsEditorViewModel>
{
    public BoxShadowsEditorView()
    {
        InitializeComponent();
    }

    private void OnColorSwatchClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: BoxShadowItemViewModel item } btn)
        {
            return;
        }

        var pickerVm = new DevColorPickerViewModel(item.Color);
        pickerVm.UserColorChanged += color => item.Color = color;
        var flyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            Content = new DevColorPicker { DataContext = pickerVm },
        };
        flyout.ShowAt(btn);
    }

    private void OnHexCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (sender is CommitTextBox { DataContext: BoxShadowItemViewModel item } && !item.ApplyHex(e.Text))
        {
            e.IsCancelled = true;
        }
    }

    private void OnOffsetXCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (sender is CommitTextBox { DataContext: BoxShadowItemViewModel item } &&
            !item.ApplyNumeric(e.Text, v => item.OffsetX = v, nameof(item.OffsetXText)))
        {
            e.IsCancelled = true;
        }
    }

    private void OnOffsetYCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (sender is CommitTextBox { DataContext: BoxShadowItemViewModel item } &&
            !item.ApplyNumeric(e.Text, v => item.OffsetY = v, nameof(item.OffsetYText)))
        {
            e.IsCancelled = true;
        }
    }

    private void OnBlurCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (sender is CommitTextBox { DataContext: BoxShadowItemViewModel item } &&
            !item.ApplyNumeric(e.Text, v => item.Blur = v, nameof(item.BlurText)))
        {
            e.IsCancelled = true;
        }
    }

    private void OnSpreadCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (sender is CommitTextBox { DataContext: BoxShadowItemViewModel item } &&
            !item.ApplyNumeric(e.Text, v => item.Spread = v, nameof(item.SpreadText)))
        {
            e.IsCancelled = true;
        }
    }
}
