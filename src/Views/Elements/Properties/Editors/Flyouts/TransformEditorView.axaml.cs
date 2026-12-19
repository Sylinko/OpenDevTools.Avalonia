using ClassicDiagnostics.Avalonia.Controls;

namespace ClassicDiagnostics.Avalonia.Views.Elements.Properties.Editors.Flyouts;

internal partial class TransformEditorView : DevUserControl<TransformEditorViewModel>
{
    public TransformEditorView()
    {
        InitializeComponent();
    }

    private void OnTranslateXCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.TranslateX = v, nameof(TransformEditorViewModel.TranslateXText)) is false) e.IsCancelled = true;
    }

    private void OnTranslateYCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.TranslateY = v, nameof(TransformEditorViewModel.TranslateYText)) is false) e.IsCancelled = true;
    }

    private void OnAngleCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.Angle = v, nameof(TransformEditorViewModel.AngleText)) is false) e.IsCancelled = true;
    }

    private void OnCenterXCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.CenterX = v, nameof(TransformEditorViewModel.CenterXText)) is false) e.IsCancelled = true;
    }

    private void OnCenterYCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.CenterY = v, nameof(TransformEditorViewModel.CenterYText)) is false) e.IsCancelled = true;
    }

    private void OnScaleXCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.ScaleX = v, nameof(TransformEditorViewModel.ScaleXText)) is false) e.IsCancelled = true;
    }

    private void OnScaleYCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.ScaleY = v, nameof(TransformEditorViewModel.ScaleYText)) is false) e.IsCancelled = true;
    }

    private void OnSkewAngleXCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.SkewAngleX = v, nameof(TransformEditorViewModel.SkewAngleXText)) is false) e.IsCancelled = true;
    }

    private void OnSkewAngleYCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.SkewAngleY = v, nameof(TransformEditorViewModel.SkewAngleYText)) is false) e.IsCancelled = true;
    }

    private void OnMatrixCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyMatrixText(e.Text) is false) e.IsCancelled = true;
    }
}
