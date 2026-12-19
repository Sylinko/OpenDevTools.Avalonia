using System.Collections.Specialized;

namespace ClassicDiagnostics.Avalonia.Common;

internal sealed class CompositeDisposable : IDisposable
{
    private readonly List<IDisposable> _items = [];
    private bool _isDisposed;

    public void Add(IDisposable item)
    {
        if (_isDisposed)
        {
            item.Dispose();
            return;
        }

        _items.Add(item);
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
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            _items[i].Dispose();
        }

        _items.Clear();
    }
}