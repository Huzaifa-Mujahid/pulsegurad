using System.Diagnostics.CodeAnalysis;

namespace PulseGuard.DataStructures;

/// <summary>
/// Fixed-capacity ring buffer that keeps the most recent items in insertion order.
/// The monitoring engine uses it to keep the last <see cref="DefaultCapacity"/> ping results per
/// monitor without growing memory. Thread-safe (background service writes, API reads).
/// </summary>
public sealed class CircularBuffer<T>
{
    public const int DefaultCapacity = 50;

    private readonly T[] _items;
    private readonly object _sync = new();
    private int _start;
    private int _count;

    public CircularBuffer(int capacity = DefaultCapacity)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be greater than zero.");
        }

        _items = new T[capacity];
    }

    public int Capacity => _items.Length;

    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _count;
            }
        }
    }

    public bool IsFull
    {
        get
        {
            lock (_sync)
            {
                return _count == _items.Length;
            }
        }
    }

    /// <summary>Appends an item. When full, the oldest item is overwritten (O(1)).</summary>
    public void Add(T item)
    {
        lock (_sync)
        {
            if (_count < _items.Length)
            {
                _items[(_start + _count) % _items.Length] = item;
                _count++;
                return;
            }

            _items[_start] = item;
            _start = (_start + 1) % _items.Length;
        }
    }

    public bool TryGetLatest([MaybeNullWhen(false)] out T item)
    {
        lock (_sync)
        {
            if (_count == 0)
            {
                item = default!;
                return false;
            }

            item = _items[(_start + _count - 1) % _items.Length];
            return true;
        }
    }

    /// <summary>Copy of the buffered items, oldest first.</summary>
    public IReadOnlyList<T> Snapshot()
    {
        lock (_sync)
        {
            var result = new T[_count];
            for (var i = 0; i < _count; i++)
            {
                result[i] = _items[(_start + i) % _items.Length];
            }

            return result;
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            Array.Clear(_items);
            _start = 0;
            _count = 0;
        }
    }
}
