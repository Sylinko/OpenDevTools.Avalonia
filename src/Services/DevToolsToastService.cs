using System.Collections.ObjectModel;
using OpenDevTools.Avalonia.Controls;

namespace OpenDevTools.Avalonia.Services;

internal enum DevToolsToastSeverity
{
    Info,
    Success,
    Warning,
    Error,
}

internal sealed class DevToolsToastItem : ObservableObject
{
    public DevToolsToastItem(
        string message,
        DevToolsToastSeverity severity,
        Action<DevToolsToastItem> dismiss,
        string? actionLabel = null,
        Action? action = null)
    {
        Message = message;
        Severity = severity;
        ActionLabel = actionLabel;

        DismissCommand = new RelayCommand(() => dismiss(this));
        ActionCommand = action is not null && !string.IsNullOrWhiteSpace(actionLabel)
            ? new RelayCommand(() =>
            {
                dismiss(this);
                action();
            })
            : null;
    }

    public string Message { get; }

    public DevToolsToastSeverity Severity { get; }

    public string? ActionLabel { get; }

    public bool HasAction => ActionCommand is not null;

    public bool IsInfo => Severity == DevToolsToastSeverity.Info;

    public bool IsSuccess => Severity == DevToolsToastSeverity.Success;

    public bool IsWarning => Severity == DevToolsToastSeverity.Warning;

    public bool IsError => Severity == DevToolsToastSeverity.Error;

    public DevIconKind IconKind => Severity switch
    {
        DevToolsToastSeverity.Success => DevIconKind.Check,
        DevToolsToastSeverity.Warning => DevIconKind.AlertTriangle,
        DevToolsToastSeverity.Error => DevIconKind.Ban,
        _ => DevIconKind.Origin,
    };

    public RelayCommand? ActionCommand { get; }

    public RelayCommand DismissCommand { get; }
}

/// <summary>
/// Thread-safe, non-blocking toast notification bus scoped to a <see cref="DevToolsSession"/>.
/// Caps visible stacked notifications at 3 and auto-dismisses each after its configured duration.
/// </summary>
internal sealed class DevToolsToastService : IDisposable
{
    private const int MaxVisibleToasts = 3;
    private static readonly TimeSpan DefaultDuration = TimeSpan.FromSeconds(3.5);
    private static readonly TimeSpan DefaultActionDuration = TimeSpan.FromSeconds(5);

    private readonly Dictionary<DevToolsToastItem, DispatcherTimer> _timers = [];
    private int _isDisposed;

    private bool IsDisposed => Volatile.Read(ref _isDisposed) != 0;

    public ObservableCollection<DevToolsToastItem> Toasts { get; } = [];

    public DevToolsToastItem? Show(
        string message,
        DevToolsToastSeverity severity = DevToolsToastSeverity.Info,
        TimeSpan? duration = null,
        string? actionLabel = null,
        Action? action = null)
    {
        if (IsDisposed || string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Show(message, severity, duration, actionLabel, action));
            return null;
        }

        return ShowCore(message, severity, duration, actionLabel, action);
    }

    public void Dismiss(DevToolsToastItem item)
    {
        if (IsDisposed)
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Dismiss(item));
            return;
        }

        if (_timers.Remove(item, out var timer))
        {
            timer.Stop();
        }

        Toasts.Remove(item);
    }

    public void Clear()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(Clear);
            return;
        }

        ClearTimersAndItemsOnUiThread();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0)
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(ClearTimersAndItemsOnUiThread);
            return;
        }

        ClearTimersAndItemsOnUiThread();
    }

    private void ClearTimersAndItemsOnUiThread()
    {
        foreach (var timer in _timers.Values)
        {
            timer.Stop();
        }

        _timers.Clear();
        Toasts.Clear();
    }

    private DevToolsToastItem ShowCore(
        string message,
        DevToolsToastSeverity severity,
        TimeSpan? duration,
        string? actionLabel,
        Action? action)
    {
        while (Toasts.Count >= MaxVisibleToasts)
        {
            Dismiss(Toasts[0]);
        }

        var item = new DevToolsToastItem(message, severity, Dismiss, actionLabel, action);
        Toasts.Add(item);

        var timeout = duration ?? (item.HasAction ? DefaultActionDuration : DefaultDuration);
        if (timeout > TimeSpan.Zero)
        {
            var timer = new DispatcherTimer { Interval = timeout };
            timer.Tick += (_, _) => Dismiss(item);
            _timers[item] = timer;
            timer.Start();
        }

        return item;
    }
}
