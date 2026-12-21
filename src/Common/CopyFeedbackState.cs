using System.Diagnostics;
using Avalonia.Input.Platform;
using OpenDevTools.Avalonia.Controls;

namespace OpenDevTools.Avalonia.Common;

internal sealed class CopyFeedbackState : ObservableObject, IDisposable
{
    private readonly string _defaultLabel;
    private readonly string _copiedLabel;
    private readonly DebounceExecutor<DispatcherDebounceTimer> _resetDebouncer;
    private bool _isCopied;
    private bool _isDisposed;

    public CopyFeedbackState(string defaultLabel, string copiedLabel = "Copied", TimeSpan? feedbackDuration = null)
    {
        _defaultLabel = defaultLabel ?? throw new ArgumentNullException(nameof(defaultLabel));
        _copiedLabel = copiedLabel ?? throw new ArgumentNullException(nameof(copiedLabel));
        _resetDebouncer = new DebounceExecutor<DispatcherDebounceTimer>(
            ResetCore,
            feedbackDuration ?? TimeSpan.FromSeconds(1.5));
    }

    public bool IsCopied
    {
        get => _isCopied;
        private set
        {
            if (SetProperty(ref _isCopied, value))
            {
                RaisePropertyChanged(nameof(Label));
                RaisePropertyChanged(nameof(IconKind));
            }
        }
    }

    public string Label => _isCopied ? _copiedLabel : _defaultLabel;

    public DevIconKind IconKind => _isCopied ? DevIconKind.Check : DevIconKind.Copy;

    public void Trigger()
    {
        if (_isDisposed)
        {
            return;
        }

        IsCopied = true;
        _resetDebouncer.Trigger();
    }

    public void Reset()
    {
        _resetDebouncer.Cancel();
        IsCopied = false;
    }

    public Task<bool> CopyAsync(IClipboard? clipboard, string? text, string errorContext)
    {
        return clipboard is null
            ? Task.FromResult(false)
            : CopyAsync(clipboard.SetTextAsync, text, errorContext);
    }

    internal async Task<bool> CopyAsync(Func<string, Task> writeAction, string? text, string errorContext)
    {
        ArgumentNullException.ThrowIfNull(writeAction);
        if (_isDisposed || string.IsNullOrEmpty(text))
        {
            return false;
        }

        try
        {
            await writeAction(text);
            if (!_isDisposed)
            {
                Trigger();
            }

            return true;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[OpenDevTools.Avalonia] {errorContext}: {ex.Message}");
            return false;
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _resetDebouncer.Dispose();
    }

    private void ResetCore()
    {
        if (!_isDisposed)
        {
            IsCopied = false;
        }
    }
}
