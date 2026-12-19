using Avalonia.Interactivity;
using ClassicDiagnostics.Avalonia.Controls;

namespace ClassicDiagnostics.Avalonia.Views.Elements.Properties.Editors.Flyouts;

internal partial class EffectEditorView : DevUserControl<EffectEditorViewModel>
{
    public EffectEditorView()
    {
        InitializeComponent();
    }

    private void OnRadiusCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.Radius = v, nameof(EffectEditorViewModel.RadiusText)) is false) e.IsCancelled = true;
    }

    private void OnOffsetXCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.OffsetX = v, nameof(EffectEditorViewModel.OffsetXText)) is false) e.IsCancelled = true;
    }

    private void OnOffsetYCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.OffsetY = v, nameof(EffectEditorViewModel.OffsetYText)) is false) e.IsCancelled = true;
    }

    private void OnBlurRadiusCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.BlurRadius = v, nameof(EffectEditorViewModel.BlurRadiusText)) is false) e.IsCancelled = true;
    }

    private void OnOpacityCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.Opacity = v, nameof(EffectEditorViewModel.OpacityText)) is false) e.IsCancelled = true;
    }

    private void OnColorHexCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyHexColor(e.Text) is false) e.IsCancelled = true;
    }

    private void OnColorSwatchClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm || sender is not Button btn)
        {
            return;
        }

        var pickerVm = new DevColorPickerViewModel(vm.ShadowColor);
        pickerVm.UserColorChanged += color => vm.ShadowColor = color;
        var flyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            Content = new DevColorPicker { DataContext = pickerVm },
        };
        flyout.ShowAt(btn);
    }
}
