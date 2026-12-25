using OpenDevTools.Avalonia.Services;

namespace OpenDevTools.Avalonia.Controls.DetachableInspector;

/// <summary>
/// Owns the lifecycle of a single pin-able floating inspector window.
/// Opens unpinned (auto-closes on focus loss via <see cref="WindowBase.IsActive"/>)
/// and transitions seamlessly to pinned (persistent, movable, resizable) in place with zero reparenting.
/// </summary>
internal sealed class DetachableInspectorHost
{
    private readonly DevToolsSession _session;
    private readonly DetachableInspectorDescriptor _descriptor;
    private DetachableInspectorWindow? _window;
    private bool _isClosed;

    private DetachableInspectorHost(DevToolsSession session, DetachableInspectorDescriptor descriptor)
    {
        _session = session;
        _descriptor = descriptor;
    }

    public bool IsPinned => _window?.IsPinned is true;

    public bool IsClosed => _isClosed;

    public DetachableInspectorWindow? Window => _window;

    public static DetachableInspectorHost Show(DevToolsSession session, DetachableInspectorDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(descriptor);

        session.DetachedInspectors.CloseUnpinned();

        var host = new DetachableInspectorHost(session, descriptor);
        host.OpenWindow();
        return host;
    }

    public void SetPinned(bool pinned) => _window?.SetPinned(pinned);

    public void CloseIfUnpinned()
    {
        if (!_isClosed && !IsPinned)
        {
            Close();
        }
    }

    public void Close()
    {
        if (_isClosed)
        {
            return;
        }

        if (_window is { } window)
        {
            window.Close();
            return;
        }

        FinalizeClose();
    }

    private void OpenWindow()
    {
        var owner = _session.ActiveWindow;
        var scaling = owner?.DesktopScaling ?? 1.0;

        var anchorTopLeftPx = new PixelPoint(80, 80);
        var anchorSizeDip = new Size(0, 0);
        if (_descriptor.Anchor is { } anchor)
        {
            anchorSizeDip = anchor.Bounds.Size;
            try
            {
                anchorTopLeftPx = anchor.PointToScreen(default);
            }
            catch
            {
                // Headless or unattached hosts fall back to default position.
            }
        }

        PixelRect? workingArea = null;
        try
        {
            workingArea = owner?.Screens.ScreenFromPoint(anchorTopLeftPx)?.WorkingArea;
        }
        catch
        {
            // Ignore screen lookup failures in headless tests.
        }

        var estimatedBodyHeight = Math.Min(360.0, _descriptor.MaxAutoHeight);
        var (position, widthDip) = DetachableInspectorWindow.CalculateInitialBounds(
            anchorTopLeftPx,
            anchorSizeDip,
            _descriptor.Placement,
            _descriptor.DefaultWidth,
            estimatedBodyHeight,
            scaling,
            workingArea);

        var shadow = DetachableInspectorWindow.ShadowMargin;
        var window = new DetachableInspectorWindow(_session, _descriptor)
        {
            Width = widthDip,
            SizeToContent = SizeToContent.Height,
            MaxHeight = _descriptor.MaxAutoHeight + DetachableInspectorWindow.TitlebarHeightDip + shadow.Top + shadow.Bottom,
            MinWidth = _descriptor.MinSize.Width + shadow.Left + shadow.Right,
            MinHeight = _descriptor.MinSize.Height + shadow.Top + shadow.Bottom,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = position,
        };

        window.AttachBody(_descriptor.Content, _descriptor.UseScrollableBody);
        window.PinnedStateChanged += OnPinnedStateChanged;
        window.Closed += OnWindowClosed;

        _window = window;
        _session.DetachedInspectors.Register(this);

        if (owner is { IsVisible: true })
        {
            window.Show(owner);
        }
        else
        {
            window.Show();
        }
    }

    private void OnPinnedStateChanged(object? sender, bool pinned)
    {
        _descriptor.OnPinnedStateChanged?.Invoke(pinned);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (sender is DetachableInspectorWindow window)
        {
            window.PinnedStateChanged -= OnPinnedStateChanged;
            window.Closed -= OnWindowClosed;
        }

        _window = null;
        _session.DetachedInspectors.Unregister(this);
        FinalizeClose();
    }

    private void FinalizeClose()
    {
        if (_isClosed)
        {
            return;
        }

        _isClosed = true;
        _window = null;
        _descriptor.OnClosed?.Invoke();
    }
}
