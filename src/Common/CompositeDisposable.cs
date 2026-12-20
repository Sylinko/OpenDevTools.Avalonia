using System.Collections.Specialized;

namespace OpenDevTools.Avalonia.Common;

internal sealed class CompositeDisposable : IDisposable
{
    private readonly object _sync = new();
    private readonly List<IDisposable> _items = [];
    private bool _isDisposed;

    public void Add(IDisposable item)
    {
        bool disposeImmediately;
        lock (_sync)
        {
            disposeImmediately = _isDisposed;
            if (!disposeImmediately)
            {
                _items.Add(item);
            }
        }

        if (disposeImmediately)
        {
            item.Dispose();
        }
    }

    public void Add(Action onDispose)
    {
        Add(new ActionDisposable(onDispose));
    }

    public void SubscribePropertyChanged(INotifyPropertyChanged source, PropertyChangedEventHandler handler)
    {
        source.PropertyChanged += handler;
        Add(() => source.PropertyChanged -= handler);
    }

    public void SubscribeCollectionChanged(INotifyCollectionChanged source, NotifyCollectionChangedEventHandler handler)
    {
        source.CollectionChanged += handler;
        Add(() => source.CollectionChanged -= handler);
    }

    public void Dispose()
    {
        IDisposable[] itemsToDispose;
        lock (_sync)
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            itemsToDispose = [.. _items];
            _items.Clear();
        }

        List<Exception>? exceptions = null;
        for (var i = itemsToDispose.Length - 1; i >= 0; i--)
        {
            try
            {
                itemsToDispose[i].Dispose();
            }
            catch (Exception ex)
            {
                exceptions ??= [];
                exceptions.Add(ex);
            }
        }

        if (exceptions is { Count: 1 })
        {
            throw exceptions[0];
        }

        if (exceptions is { Count: > 1 })
        {
            throw new AggregateException(exceptions);
        }
    }
}