using System.Diagnostics.CodeAnalysis;

namespace PulseGuard.DataStructures;

/// <summary>A monitor id paired with the UTC time it is next due for a check.</summary>
public sealed record MonitorScheduleItem(Guid MonitorId, DateTimeOffset NextCheckTime);

/// <summary>
/// Min-heap of monitor schedules ordered by <see cref="MonitorScheduleItem.NextCheckTime"/>.
/// Equal times are ordered by <see cref="MonitorScheduleItem.MonitorId"/> so extraction order is
/// deterministic. Implemented from scratch (no <c>PriorityQueue</c>/<c>SortedSet</c>).
///
/// <para>
/// Thread-safe: one instance is shared by the monitoring <c>BackgroundService</c> (extract-min) and
/// API requests (insert / upsert / remove). Every public operation takes a single short lock.
/// </para>
/// </summary>
public sealed class CustomMinHeap
{
    private readonly List<MonitorScheduleItem> _items = [];
    private readonly Dictionary<Guid, int> _indexById = [];
    private readonly object _sync = new();

    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _items.Count;
            }
        }
    }

    public bool IsEmpty
    {
        get
        {
            lock (_sync)
            {
                return _items.Count == 0;
            }
        }
    }

    /// <summary>Adds a schedule. Throws if the monitor is already scheduled (use <see cref="Upsert"/>).</summary>
    public void Insert(MonitorScheduleItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        lock (_sync)
        {
            if (_indexById.ContainsKey(item.MonitorId))
            {
                throw new InvalidOperationException(
                    $"Monitor {item.MonitorId} is already scheduled. Use Upsert to replace its next check time.");
            }

            AddCore(item);
        }
    }

    /// <summary>Adds a schedule, or replaces the existing schedule for the same monitor id.</summary>
    public void Upsert(MonitorScheduleItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        lock (_sync)
        {
            if (_indexById.TryGetValue(item.MonitorId, out var index))
            {
                _items[index] = item;
                if (index > 0 && Compare(item, _items[Parent(index)]) < 0)
                {
                    SiftUp(index);
                }
                else
                {
                    SiftDown(index);
                }
            }
            else
            {
                AddCore(item);
            }
        }
    }

    /// <summary>Returns the earliest schedule without removing it.</summary>
    public MonitorScheduleItem Peek()
    {
        lock (_sync)
        {
            if (_items.Count == 0)
            {
                throw new InvalidOperationException("The heap is empty.");
            }

            return _items[0];
        }
    }

    public bool TryPeek([MaybeNullWhen(false)] out MonitorScheduleItem item)
    {
        lock (_sync)
        {
            if (_items.Count == 0)
            {
                item = null;
                return false;
            }

            item = _items[0];
            return true;
        }
    }

    /// <summary>Removes and returns the earliest schedule.</summary>
    public MonitorScheduleItem ExtractMin()
    {
        lock (_sync)
        {
            if (_items.Count == 0)
            {
                throw new InvalidOperationException("The heap is empty.");
            }

            var min = _items[0];
            RemoveAtCore(0);
            return min;
        }
    }

    public bool TryExtractMin([MaybeNullWhen(false)] out MonitorScheduleItem item)
    {
        lock (_sync)
        {
            if (_items.Count == 0)
            {
                item = null;
                return false;
            }

            item = _items[0];
            RemoveAtCore(0);
            return true;
        }
    }

    /// <summary>Removes the schedule for a monitor. Returns false when it is not scheduled.</summary>
    public bool Remove(Guid monitorId)
    {
        lock (_sync)
        {
            if (!_indexById.TryGetValue(monitorId, out var index))
            {
                return false;
            }

            RemoveAtCore(index);
            return true;
        }
    }

    public bool Contains(Guid monitorId)
    {
        lock (_sync)
        {
            return _indexById.ContainsKey(monitorId);
        }
    }

    /// <summary>Copy of the internal heap order (not sorted) for diagnostics/tests.</summary>
    public IReadOnlyList<MonitorScheduleItem> Snapshot()
    {
        lock (_sync)
        {
            return _items.ToArray();
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _items.Clear();
            _indexById.Clear();
        }
    }

    private void AddCore(MonitorScheduleItem item)
    {
        _indexById[item.MonitorId] = _items.Count;
        _items.Add(item);
        SiftUp(_items.Count - 1);
    }

    private void RemoveAtCore(int index)
    {
        var removed = _items[index];
        var lastIndex = _items.Count - 1;

        if (index != lastIndex)
        {
            _items[index] = _items[lastIndex];
            _indexById[_items[index].MonitorId] = index;
        }

        _items.RemoveAt(lastIndex);
        _indexById.Remove(removed.MonitorId);

        if (index < _items.Count)
        {
            if (index > 0 && Compare(_items[index], _items[Parent(index)]) < 0)
            {
                SiftUp(index);
            }
            else
            {
                SiftDown(index);
            }
        }
    }

    private void SiftUp(int index)
    {
        while (index > 0)
        {
            var parent = Parent(index);
            if (Compare(_items[index], _items[parent]) >= 0)
            {
                break;
            }

            Swap(index, parent);
            index = parent;
        }
    }

    private void SiftDown(int index)
    {
        while (true)
        {
            var left = (2 * index) + 1;
            if (left >= _items.Count)
            {
                break;
            }

            var right = left + 1;
            var smallest = right < _items.Count && Compare(_items[right], _items[left]) < 0 ? right : left;

            if (Compare(_items[smallest], _items[index]) >= 0)
            {
                break;
            }

            Swap(index, smallest);
            index = smallest;
        }
    }

    private void Swap(int a, int b)
    {
        (_items[a], _items[b]) = (_items[b], _items[a]);
        _indexById[_items[a].MonitorId] = a;
        _indexById[_items[b].MonitorId] = b;
    }

    private static int Parent(int index) => (index - 1) / 2;

    private static int Compare(MonitorScheduleItem a, MonitorScheduleItem b)
    {
        var byTime = a.NextCheckTime.CompareTo(b.NextCheckTime);
        return byTime != 0 ? byTime : a.MonitorId.CompareTo(b.MonitorId);
    }
}
