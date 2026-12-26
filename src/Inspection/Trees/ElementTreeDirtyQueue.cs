using OpenDevTools.Avalonia.Services;

namespace OpenDevTools.Avalonia.Inspection.Trees;

/// <summary>
/// Coalesces child reconciliation and style-class updates across an entire
/// <see cref="ElementTreeNode"/> hierarchy onto a single <see cref="LiveRefreshScheduler"/>.
/// </summary>
internal sealed class ElementTreeDirtyQueue : IDisposable
{
    private readonly HashSet<ElementTreeNode> _dirtyChildren = [];
    private readonly HashSet<ElementTreeNode> _dirtyClasses = [];
    private readonly LiveRefreshScheduler _scheduler;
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
        if (_isDisposed)
        {
            return;
        }

        if (_dirtyClasses.Count > 0)
        {
            var classesBatch = _dirtyClasses.ToArray();
            _dirtyClasses.Clear();
            foreach (var node in classesBatch)
            {
                if (!node.IsDisposed)
                {
                    node.RefreshClassesNow();
                }
            }
        }

        if (_dirtyChildren.Count > 0)
        {
            var childrenBatch = _dirtyChildren.ToArray();
            _dirtyChildren.Clear();
            foreach (var node in childrenBatch)
            {
                if (!node.IsDisposed)
                {
                    node.ReconcileChildrenNow();
                }
            }
        }
    }
}
