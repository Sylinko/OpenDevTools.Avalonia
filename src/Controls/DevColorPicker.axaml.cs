using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using ClassicDiagnostics.Avalonia.Common;
using ClassicDiagnostics.Avalonia.Views;

namespace ClassicDiagnostics.Avalonia.Controls;

internal partial class DevColorPicker : DevUserControl<DevColorPickerViewModel>
{
    public DevColorPicker()
    {
        InitializeComponent();
    }

    private void OnHexCommitRequested(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyHexText(e.Text) is false)
        {
            e.IsCancelled = true;
        }
    }

    private void OnChannel1CommitRequested(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyChannelText(0, e.Text) is false)
        {
            e.IsCancelled = true;
        }
    }

    private void OnChannel2CommitRequested(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyChannelText(1, e.Text) is false)
        {
            e.IsCancelled = true;
        }
    }

    private void OnChannel3CommitRequested(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyChannelText(2, e.Text) is false)
        {
            e.IsCancelled = true;
        }
    }

    private void OnAlphaChannelCommitRequested(object? sender, CommitTextBoxCommitEventArgs e)
    {
        if (ViewModel?.ApplyChannelText(3, e.Text) is false)
        {
            e.IsCancelled = true;
        }
    }

    private void OnCopyHexClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        clipboard?.SetTextAsync(vm.HexText).Detach("Failed to copy color hex value.");
    }
}
