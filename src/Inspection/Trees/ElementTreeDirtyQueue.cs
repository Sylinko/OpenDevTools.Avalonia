using OpenDevTools.Avalonia.Services;

namespace OpenDevTools.Avalonia.Inspection.Trees;

/// <summary>
/// Coalesces child reconciliation and style-class updates across an entire
/// <see cref="ElementTreeNode"/> hierarchy onto a single <see cref="LiveRefreshScheduler"/>.
/// </summary>
internal sealed class ElementTreeDirtyQueue : IDisposable
{
    private const int MaxFlushPasses = 16;

    private readonly HashSet<ElementTreeNode> _dirtyChildren = [];
    private readonly HashSet<ElementTreeNode> _dirtyClasses = [];
    private readonly LiveRefreshScheduler _scheduler;
    private bool _isFlushing;
    private bool _isDisposed;

    public ElementTreeDirtyQueue(LiveRefreshHoldService? refreshHold)
    {
        _scheduler = new LiveRefreshScheduler(
            FlushAll,
            refreshHold,
            postToDispatcher: false,
            canRefresh: () => !_isDisposed);
    }

    internal int PendingReconcileCount => _dirtyChildren.Count;

    internal int PendingClassesCount => _dirtyClasses.Count;

    public void RequestReconcile(ElementTreeNode node)
    {
        if (_isDisposed || node.IsDisposed)
        {
            return;
        }

        _dirtyChildren.Add(node);
        _scheduler.Request();
    }

    public void RequestClasses(ElementTreeNode node)
    {
        if (_isDisposed || node.IsDisposed)
        {
            return;
        }

        _dirtyClasses.Add(node);
        _scheduler.Request();
    }

    public void FlushReconcileForNode(ElementTreeNode node)
    {
        if (_isDisposed || node.IsDisposed)
        {
            return;
        }

        if (_dirtyChildren.Remove(node))
        {
            node.ReconcileChildrenNow();
        }
    }

    public void Unregister(ElementTreeNode node)
    {
        _dirtyChildren.Remove(node);
        _dirtyClasses.Remove(node);
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _dirtyChildren.Clear();
        _dirtyClasses.Clear();
        _scheduler.Dispose();
    }

    private void FlushAll()
    {
        if (_isDisposed || _isFlushing)
        {
            return;
        }

        _isFlushing = true;
        try
        {
            var pass = 0;
            while (!_isDisposed && (_dirtyClasses.Count > 0 || _dirtyChildren.Count > 0) && pass++ < MaxFlushPasses)
            {
                if (_dirtyClasses.Count > 0)
                {
                    var classesBatch = _dirtyClasses.ToArray();
                    _dirtyClasses.Clear();
                    foreach (var node in classesBatch)
                    {
                        if (_isDisposed)
                        {
                            return;
                        }

                        if (!node.IsDisposed)
                        {
                            node.RefreshClassesNow();
                        }
                    }
                }

                if (!_isDisposed && _dirtyChildren.Count > 0)
                {
                    var childrenBatch = _dirtyChildren.ToArray();
                    _dirtyChildren.Clear();
                    foreach (var node in childrenBatch)
                    {
                        if (_isDisposed)
                        {
                            return;
                        }

                        if (!node.IsDisposed)
                        {
                            node.ReconcileChildrenNow();
                        }
                    }
                }
            }
        }
        finally
        {
            _isFlushing = false;
        }
    }
}
