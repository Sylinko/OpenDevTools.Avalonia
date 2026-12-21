using System.Collections;
using System.Collections.Specialized;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace OpenDevTools.Avalonia.Common;

/// <summary>
/// Caches common <see cref="PropertyChangedEventArgs"/> and <see cref="NotifyCollectionChangedEventArgs"/> instances to reduce allocations,
/// and prevents them from defined in the generic <see cref="BulkObservableCollection{T}"/> type, which would otherwise create a new static field for each closed generic type.
/// </summary>
file static class PropertyChangedEventArgsCache
{
    public static readonly PropertyChangedEventArgs CountPropertyChanged = new("Count");
    public static readonly PropertyChangedEventArgs IndexerPropertyChanged = new("Item[]");
    public static readonly NotifyCollectionChangedEventArgs ResetCollectionChanged = new(NotifyCollectionChangedAction.Reset);
}

/// <summary>
/// A circular-deque-backed observable list aligned with Avalonia's <c>VirtualizingStackPanel</c>:
/// <see cref="RemoveFirst"/> is O(k) with zero trailing memmove, <see cref="RemoveRange"/> shifts the
/// shorter side of the ring, <see cref="AddRange"/> and <see cref="RemoveRange"/> always emit a single
/// multi-item <see cref="NotifyCollectionChangedAction.Add"/> / <see cref="NotifyCollectionChangedAction.Remove"/>
/// so visible containers and selection stay intact, and <see cref="ReplaceAll"/> emits a single atomic
/// <see cref="NotifyCollectionChangedAction.Reset"/>.
/// </summary>
internal sealed class BulkObservableCollection<T> : IList<T>, IList, IReadOnlyList<T>, INotifyCollectionChanged, INotifyPropertyChanged
{
    private const int MinCapacity = 8;
    private const int MaxPowerOfTwoCapacity = 0x4000_0000;

    private static readonly T DefaultValue = CreateDefaultValue();

    private T[] _buffer = [];
    private int _head;
    private int _count;
    private int _version;
    private int _reentrancyCount;

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Count => _count;

    public bool IsReadOnly => false;

    bool IList.IsFixedSize => false;

    bool ICollection.IsSynchronized => false;

    object ICollection.SyncRoot => this;

    public T this[int index]
    {
        get
        {
            ThrowIfIndexOutOfRange(index, _count);
            return _buffer[PhysicalIndex(index)];
        }
        set
        {
            ThrowIfIndexOutOfRange(index, _count);
            CheckReentrancy();
            var physical = PhysicalIndex(index);
            var oldItem = _buffer[physical];
            _buffer[physical] = value;
            _version++;
            OnPropertyChanged(PropertyChangedEventArgsCache.IndexerPropertyChanged);
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Replace, value, oldItem, index));
        }
    }

    object? IList.this[int index]
    {
        get => this[index];
        set
        {
            VerifyCompatibleValue(value);
            this[index] = value is T typed ? typed : DefaultValue;
        }
    }

    public void Add(T item)
    {
        CheckReentrancy();
        EnsureCapacity(_count + 1);
        var startIndex = _count;
        _buffer[PhysicalIndex(_count)] = item;
        _count++;
        _version++;
        OnPropertyChanged(PropertyChangedEventArgsCache.CountPropertyChanged);
        OnPropertyChanged(PropertyChangedEventArgsCache.IndexerPropertyChanged);
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, item, startIndex));
    }

    int IList.Add(object? value)
    {
        VerifyCompatibleValue(value);
        Add(value is T typed ? typed : DefaultValue);
        return _count - 1;
    }

    public void AddRange(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            return;
        }

        if (items.Count == 1)
        {
            Add(items[0]);
            return;
        }

        CheckReentrancy();
        var startIndex = _count;
        var addCount = items.Count;
        EnsureCapacity(_count + addCount);

        var mask = _buffer.Length - 1;
        var added = new T[addCount];
        for (var i = 0; i < addCount; i++)
        {
            var item = items[i];
            _buffer[(_head + startIndex + i) & mask] = item;
            added[i] = item;
        }

        _count += addCount;
        _version++;
        OnPropertyChanged(PropertyChangedEventArgsCache.CountPropertyChanged);
        OnPropertyChanged(PropertyChangedEventArgsCache.IndexerPropertyChanged);
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, added, startIndex));
    }

    public void ReplaceAll(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CheckReentrancy();

        if (_count > 0)
        {
            ClearCircularRange(_head, _count);
        }

        var newCount = items.Count;
        if (newCount > _buffer.Length)
        {
            var newCapacity = ComputePowerOfTwoCapacity(newCount);
            _buffer = new T[newCapacity];
        }

        for (var i = 0; i < newCount; i++)
        {
            _buffer[i] = items[i];
        }

        _head = 0;
        _count = newCount;
        _version++;
        RaiseReset();
    }

    public void RemoveFirst(int count)
    {
        RemoveRange(0, count);
    }

    public void RemoveRange(int index, int count)
    {
        if (count <= 0 || index >= _count)
        {
            return;
        }

        if (index < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        var actualCount = Math.Min(count, _count - index);
        if (index == 0 && actualCount == _count)
        {
            Clear();
            return;
        }

        CheckReentrancy();
        var removed = new T[actualCount];
        CopyLogicalSliceTo(index, removed, actualCount);

        var mask = _buffer.Length - 1;
        var leftCount = index;
        var rightCount = _count - (index + actualCount);

        if (leftCount <= rightCount)
        {
            for (var i = leftCount - 1; i >= 0; i--)
            {
                _buffer[(_head + i + actualCount) & mask] = _buffer[(_head + i) & mask];
            }

            ClearCircularRange(_head, actualCount);
            _head = (_head + actualCount) & mask;
        }
        else
        {
            for (var i = 0; i < rightCount; i++)
            {
                _buffer[(_head + index + i) & mask] = _buffer[(_head + index + actualCount + i) & mask];
            }

            ClearCircularRange((_head + _count - actualCount) & mask, actualCount);
        }

        _count -= actualCount;
        if (_count == 0)
        {
            _head = 0;
        }

        _version++;
        OnPropertyChanged(PropertyChangedEventArgsCache.CountPropertyChanged);
        OnPropertyChanged(PropertyChangedEventArgsCache.IndexerPropertyChanged);
        OnCollectionChanged(
            actualCount == 1 ?
                new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, removed[0], index) :
                new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, removed, index));
    }

    public void Clear()
    {
        CheckReentrancy();
        if (_count > 0)
        {
            ClearCircularRange(_head, _count);
            _head = 0;
            _count = 0;
        }

        _version++;
        RaiseReset();
    }

    public void Insert(int index, T item)
    {
        if ((uint)index > (uint)_count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        CheckReentrancy();
        EnsureCapacity(_count + 1);
        var mask = _buffer.Length - 1;

        if (index == _count)
        {
            _buffer[(_head + _count) & mask] = item;
        }
        else if (index == 0)
        {
            _head = (_head - 1) & mask;
            _buffer[_head] = item;
        }
        else if (index <= _count - index)
        {
            var newHead = (_head - 1) & mask;
            for (var i = 0; i < index; i++)
            {
                _buffer[(newHead + i) & mask] = _buffer[(_head + i) & mask];
            }

            _head = newHead;
            _buffer[(_head + index) & mask] = item;
        }
        else
        {
            for (var i = _count; i > index; i--)
            {
                _buffer[(_head + i) & mask] = _buffer[(_head + i - 1) & mask];
            }

            _buffer[(_head + index) & mask] = item;
        }

        _count++;
        _version++;
        OnPropertyChanged(PropertyChangedEventArgsCache.CountPropertyChanged);
        OnPropertyChanged(PropertyChangedEventArgsCache.IndexerPropertyChanged);
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, item, index));
    }

    void IList.Insert(int index, object? value)
    {
        VerifyCompatibleValue(value);
        Insert(index, value is T typed ? typed : DefaultValue);
    }

    public bool Remove(T item)
    {
        var index = IndexOf(item);
        if (index < 0)
        {
            return false;
        }

        RemoveRange(index, 1);
        return true;
    }

    void IList.Remove(object? value)
    {
        if (IsCompatibleObject(value))
        {
            Remove(value is T typed ? typed : DefaultValue);
        }
    }

    public void RemoveAt(int index)
    {
        ThrowIfIndexOutOfRange(index, _count);
        RemoveRange(index, 1);
    }

    public bool Contains(T item) => IndexOf(item) >= 0;

    bool IList.Contains(object? value) => IsCompatibleObject(value) && Contains(value is T typed ? typed : DefaultValue);

    public int IndexOf(T item)
    {
        if (_count == 0)
        {
            return -1;
        }

        var comparer = EqualityComparer<T>.Default;
        var mask = _buffer.Length - 1;
        for (var i = 0; i < _count; i++)
        {
            if (comparer.Equals(_buffer[(_head + i) & mask], item))
            {
                return i;
            }
        }

        return -1;
    }

    int IList.IndexOf(object? value) => IsCompatibleObject(value) ? IndexOf(value is T typed ? typed : DefaultValue) : -1;

    public void CopyTo(T[] array, int arrayIndex)
    {
        ArgumentNullException.ThrowIfNull(array);
        if ((uint)arrayIndex > (uint)array.Length || array.Length - arrayIndex < _count)
        {
            throw new ArgumentOutOfRangeException(nameof(arrayIndex));
        }

        if (_count == 0)
        {
            return;
        }

        var firstPart = Math.Min(_count, _buffer.Length - _head);
        Array.Copy(_buffer, _head, array, arrayIndex, firstPart);
        var remaining = _count - firstPart;
        if (remaining > 0)
        {
            Array.Copy(_buffer, 0, array, arrayIndex + firstPart, remaining);
        }
    }

    void ICollection.CopyTo(Array array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        if (array.Rank != 1)
        {
            throw new ArgumentException("Multidimensional arrays are not supported.", nameof(array));
        }

        if ((uint)index > (uint)array.Length || array.Length - index < _count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        if (_count == 0)
        {
            return;
        }

        if (array is T[] typed)
        {
            CopyTo(typed, index);
            return;
        }

        var mask = _buffer.Length - 1;
        for (var i = 0; i < _count; i++)
        {
            array.SetValue(_buffer[(_head + i) & mask], index + i);
        }
    }

    public Enumerator GetEnumerator() => new(this);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private int PhysicalIndex(int logicalIndex) => (_head + logicalIndex) & (_buffer.Length - 1);

    private void EnsureCapacity(int required)
    {
        if (required <= _buffer.Length)
        {
            return;
        }

        var newCapacity = ComputePowerOfTwoCapacity(Math.Max(required, _buffer.Length == 0 ? MinCapacity : _buffer.Length * 2));
        var newBuffer = new T[newCapacity];
        if (_count > 0)
        {
            var firstPart = Math.Min(_count, _buffer.Length - _head);
            Array.Copy(_buffer, _head, newBuffer, 0, firstPart);
            var remaining = _count - firstPart;
            if (remaining > 0)
            {
                Array.Copy(_buffer, 0, newBuffer, firstPart, remaining);
            }
        }

        _buffer = newBuffer;
        _head = 0;
    }

    private void CopyLogicalSliceTo(int logicalStart, T[] destination, int length)
    {
        if (length <= 0)
        {
            return;
        }

        var startPhysical = PhysicalIndex(logicalStart);
        var firstPart = Math.Min(length, _buffer.Length - startPhysical);
        Array.Copy(_buffer, startPhysical, destination, 0, firstPart);
        var remaining = length - firstPart;
        if (remaining > 0)
        {
            Array.Copy(_buffer, 0, destination, firstPart, remaining);
        }
    }

    private void ClearCircularRange(int startPhysical, int length)
    {
        if (length <= 0 || !RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            return;
        }

        var firstPart = Math.Min(length, _buffer.Length - startPhysical);
        Array.Clear(_buffer, startPhysical, firstPart);
        var remaining = length - firstPart;
        if (remaining > 0)
        {
            Array.Clear(_buffer, 0, remaining);
        }
    }

    private void RaiseReset()
    {
        OnPropertyChanged(PropertyChangedEventArgsCache.CountPropertyChanged);
        OnPropertyChanged(PropertyChangedEventArgsCache.IndexerPropertyChanged);
        OnCollectionChanged(PropertyChangedEventArgsCache.ResetCollectionChanged);
    }

    private void CheckReentrancy()
    {
        if (_reentrancyCount > 0 && CollectionChanged?.GetInvocationList().Length > 1)
        {
            throw new InvalidOperationException("Cannot modify BulkObservableCollection during a CollectionChanged event.");
        }
    }

    private void OnPropertyChanged(PropertyChangedEventArgs args)
    {
        PropertyChanged?.Invoke(this, args);
    }

    private void OnCollectionChanged(NotifyCollectionChangedEventArgs args)
    {
        if (CollectionChanged is not { } handler)
        {
            return;
        }

        _reentrancyCount++;
        try
        {
            handler(this, args);
        }
        finally
        {
            _reentrancyCount--;
        }
    }

    private static int ComputePowerOfTwoCapacity(int required)
    {
        if ((uint)required > MaxPowerOfTwoCapacity)
        {
            throw new InvalidOperationException($"Collection capacity cannot exceed {MaxPowerOfTwoCapacity}.");
        }

        var clamped = Math.Max(MinCapacity, required);
        return (int)BitOperations.RoundUpToPowerOf2((uint)clamped);
    }

    private static void ThrowIfIndexOutOfRange(int index, int count)
    {
        if ((uint)index >= (uint)count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
    }

    private static bool IsCompatibleObject(object? value) =>
        value is T || (value is null && default(T) is null);

    private static void VerifyCompatibleValue(object? value)
    {
        if (!IsCompatibleObject(value))
        {
            throw new ArgumentException($"Value of type '{value?.GetType()}' is not assignable to '{typeof(T)}'.", nameof(value));
        }
    }

    private static T CreateDefaultValue() => new T[1].AsSpan()[0];

    public struct Enumerator : IEnumerator<T>
    {
        private readonly BulkObservableCollection<T> _owner;
        private readonly int _version;
        private int _index;
        private T _current;

        internal Enumerator(BulkObservableCollection<T> owner)
        {
            _owner = owner;
            _version = owner._version;
            _index = 0;
            _current = DefaultValue;
        }

        public T Current => _current;

        object? IEnumerator.Current => _current;

        public bool MoveNext()
        {
            if (_version != _owner._version)
            {
                throw new InvalidOperationException("Collection was modified during enumeration.");
            }

            if (_index < _owner._count)
            {
                _current = _owner._buffer[_owner.PhysicalIndex(_index)];
                _index++;
                return true;
            }

            _index = _owner._count + 1;
            _current = DefaultValue;
            return false;
        }

        public void Reset()
        {
            if (_version != _owner._version)
            {
                throw new InvalidOperationException("Collection was modified during enumeration.");
            }

            _index = 0;
            _current = DefaultValue;
        }

        public void Dispose()
        {
        }
    }
}
