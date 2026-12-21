using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Views;

namespace OpenDevTools.Avalonia.Controls;

internal partial class DevColorPicker : DevUserControl<DevColorPickerViewModel>
{
    public static readonly DirectProperty<DevColorPicker, DevColorPickerViewModel?> ViewModelProperty =
        AvaloniaProperty.RegisterDirect<DevColorPicker, DevColorPickerViewModel?>(
            nameof(ViewModel),
            o => o.ViewModel);

    protected override DirectPropertyBase<DevColorPickerViewModel?>? ViewModelPropertyCore => ViewModelProperty;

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
