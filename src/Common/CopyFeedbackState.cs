using System.Diagnostics;
using Avalonia.Input.Platform;
using OpenDevTools.Avalonia.Controls;
using OpenDevTools.Avalonia.Services.AiExport;

namespace OpenDevTools.Avalonia.Common;

internal sealed class CopyFeedbackState : ObservableObject, IDisposable
{
    private readonly string _defaultLabel;
    private readonly string _copiedLabel;
    private readonly DevIconKind _defaultIconKind;
    private readonly DebounceExecutor<DispatcherDebounceTimer> _resetDebouncer;
    private string? _copiedLabelOverride;
    private object? _feedbackToolTip;
    private bool _isWarning;
    private bool _isCopied;
    private bool _isDisposed;

    public CopyFeedbackState(
        string defaultLabel,
        string copiedLabel = "Copied",
        TimeSpan? feedbackDuration = null,
        DevIconKind defaultIconKind = DevIconKind.Copy)
    {
        _defaultLabel = defaultLabel ?? throw new ArgumentNullException(nameof(defaultLabel));
        _copiedLabel = copiedLabel ?? throw new ArgumentNullException(nameof(copiedLabel));
        _defaultIconKind = defaultIconKind;
        _resetDebouncer = new DebounceExecutor<DispatcherDebounceTimer>(ResetCore, feedbackDuration ?? TimeSpan.FromSeconds(1.5));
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

    public bool IsWarning
    {
        get => _isWarning;
        private set => SetProperty(ref _isWarning, value);
    }

    public object? FeedbackToolTip
    {
        get => _feedbackToolTip;
        private set => SetProperty(ref _feedbackToolTip, value);
    }

    public string Label => _isCopied ? _copiedLabelOverride ?? _copiedLabel : _defaultLabel;

    public DevIconKind IconKind => _isCopied ? (_isWarning ? DevIconKind.AlertTriangle : DevIconKind.Check) : _defaultIconKind;

    public void Trigger()
    {
        if (_isDisposed)
        {
            return;
        }

        IsCopied = true;
        _resetDebouncer.Trigger();
    }

    public void TriggerCustom(string label, object? toolTip = null, bool isWarning = false)
    {
        if (_isDisposed)
        {
            return;
        }

        _copiedLabelOverride = label;
        FeedbackToolTip = toolTip;
        IsWarning = isWarning;
        RaisePropertyChanged(nameof(Label));
        RaisePropertyChanged(nameof(IconKind));
        IsCopied = true;
        _resetDebouncer.Trigger();
    }

    public void Reset()
    {
        _resetDebouncer.Cancel();
        _copiedLabelOverride = null;
        FeedbackToolTip = null;
        IsWarning = false;
        IsCopied = false;
        RaisePropertyChanged(nameof(Label));
        RaisePropertyChanged(nameof(IconKind));
    }

    public Task<bool> CopyAsync(IClipboard? clipboard, string? text, string errorContext)
    {
        _copiedLabelOverride = null;
        FeedbackToolTip = null;
        IsWarning = false;
        return clipboard is null ? Task.FromResult(false) : CopyAsync(clipboard.SetTextAsync, text, errorContext);
    }

    public Task<bool> CopyAiResultAsync(IClipboard? clipboard, AiExportResult result, string errorContext)
    {
        ArgumentNullException.ThrowIfNull(result);
        return clipboard is null ? Task.FromResult(false) : CopyAiResultAsync(clipboard.SetTextAsync, result, errorContext);
    }

    internal async Task<bool> CopyAiResultAsync(Func<string, Task> writeAction, AiExportResult result, string errorContext)
    {
        ArgumentNullException.ThrowIfNull(writeAction);
        ArgumentNullException.ThrowIfNull(result);
        if (_isDisposed || string.IsNullOrEmpty(result.Markdown))
        {
            return false;
        }

        try
        {
            await writeAction(result.Markdown);
            if (!_isDisposed)
            {
                TriggerCustom(result.FormatFeedbackLabel(), result.BuildFeedbackToolTip(), result.WasTruncated);
            }

            return true;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[OpenDevTools.Avalonia] {errorContext}: {ex.Message}");
            return false;
        }
    }

    public Task<bool> CopyFileExportPathAsync(IClipboard? clipboard, DiagnosticFileExportResult result, string errorContext)
    {
        ArgumentNullException.ThrowIfNull(result);
        return clipboard is null ? Task.FromResult(false) : CopyFileExportPathAsync(clipboard.SetTextAsync, result, errorContext);
    }

    internal async Task<bool> CopyFileExportPathAsync(Func<string, Task> writeAction, DiagnosticFileExportResult result, string errorContext)
    {
        ArgumentNullException.ThrowIfNull(writeAction);
        ArgumentNullException.ThrowIfNull(result);
        if (_isDisposed || string.IsNullOrEmpty(result.FilePath))
        {
            return false;
        }

        try
        {
            await writeAction(result.FilePath);
            if (!_isDisposed)
            {
                TriggerCustom("Path copied", result.BuildFeedbackToolTip(), isWarning: false);
            }

            return true;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[OpenDevTools.Avalonia] {errorContext}: {ex.Message}");
            return false;
        }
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
            _copiedLabelOverride = null;
            FeedbackToolTip = null;
            IsWarning = false;
            IsCopied = false;
            RaisePropertyChanged(nameof(Label));
            RaisePropertyChanged(nameof(IconKind));
        }
    }
}
