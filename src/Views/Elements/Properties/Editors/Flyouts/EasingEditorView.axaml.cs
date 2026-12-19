using ClassicDiagnostics.Avalonia.Controls;

namespace ClassicDiagnostics.Avalonia.Views.Elements.Properties.Editors.Flyouts;

internal partial class EasingEditorView : DevUserControl<EasingEditorViewModel>
{
    public EasingEditorView()
    {
        InitializeComponent();
    }

    private void OnX1Commit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.X1 = v, nameof(EasingEditorViewModel.X1Text)) is false) e.IsCancelled = true;
    }

    private void OnY1Commit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.Y1 = v, nameof(EasingEditorViewModel.Y1Text)) is false) e.IsCancelled = true;
    }

    private void OnX2Commit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.X2 = v, nameof(EasingEditorViewModel.X2Text)) is false) e.IsCancelled = true;
    }

    private void OnY2Commit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.Y2 = v, nameof(EasingEditorViewModel.Y2Text)) is false) e.IsCancelled = true;
    }

    private void OnMassCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.Mass = v, nameof(EasingEditorViewModel.MassText)) is false) e.IsCancelled = true;
    }

    private void OnStiffnessCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.Stiffness = v, nameof(EasingEditorViewModel.StiffnessText)) is false) e.IsCancelled = true;
    }

    private void OnDampingCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.Damping = v, nameof(EasingEditorViewModel.DampingText)) is false) e.IsCancelled = true;
    }

    private void OnVelocityCommit(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyNumeric(e.Text, static (vm, v) => vm.InitialVelocity = v, nameof(EasingEditorViewModel.InitialVelocityText)) is false) e.IsCancelled = true;
    }
}
