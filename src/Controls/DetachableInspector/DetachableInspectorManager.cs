namespace OpenDevTools.Avalonia.Controls.DetachableInspector;

/// <summary>
/// Tracks open floating inspector windows for a <see cref="Services.DevToolsSession"/>
/// so opening a new unpinned inspector dismisses prior unpinned ones and closing DevTools
/// cleans up every floating window.
/// </summary>
internal sealed class DetachableInspectorManager : IDisposable
{
    private readonly List<DetachableInspectorHost> _openHosts = [];
    private bool _isDisposed;

    public int OpenCount => _openHosts.Count;

    public void Register(DetachableInspectorHost host)
    {
        if (_isDisposed || _openHosts.Contains(host))
        {
            return;
        }

        _openHosts.Add(host);
    }

    public void Unregister(DetachableInspectorHost host)
    {
        _openHosts.Remove(host);
    }

    public void CloseUnpinned()
    {
        if (_openHosts.Count == 0)
        {
            return;
        }

        var snapshot = _openHosts.ToArray();
        foreach (var host in snapshot)
        {
            if (!host.IsPinned)
            {
                host.Close();
            }
        }
    }

    public void CloseAll()
    {
        if (_openHosts.Count == 0)
        {
            return;
        }

        var snapshot = _openHosts.ToArray();
        _openHosts.Clear();
        foreach (var host in snapshot)
        {
            host.Close();
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        CloseAll();
    }
}
