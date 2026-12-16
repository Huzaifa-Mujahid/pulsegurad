using System.Collections.Concurrent;
using PulseGuard.DataStructures;

namespace PulseGuard.Tests;

public class CustomMinHeapTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

    private static MonitorScheduleItem Item(int seconds, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), BaseTime.AddSeconds(seconds));

    [Fact]
    public void EmptyHeap_PeekAndExtractThrow_TryMethodsReturnFalse()
    {
        var heap = new CustomMinHeap();

        Assert.Equal(0, heap.Count);
        Assert.True(heap.IsEmpty);
        Assert.Empty(heap.Snapshot());
        Assert.Throws<InvalidOperationException>(() => heap.Peek());
        Assert.Throws<InvalidOperationException>(() => heap.ExtractMin());
        Assert.False(heap.TryPeek(out _));
        Assert.False(heap.TryExtractMin(out _));
        Assert.False(heap.Remove(Guid.NewGuid()));
        Assert.False(heap.Contains(Guid.NewGuid()));
    }

    [Fact]
    public void InsertAndExtract_ReturnsItemsInNextCheckOrder()
    {
        var heap = new CustomMinHeap();
        heap.Insert(Item(50));
        heap.Insert(Item(10));
        heap.Insert(Item(40));
        heap.Insert(Item(20));
        heap.Insert(Item(30));

        Assert.Equal(5, heap.Count);

        var extracted = new List<int>();
        while (heap.TryExtractMin(out var item))
        {
            extracted.Add((int)(item.NextCheckTime - BaseTime).TotalSeconds);
        }

        Assert.Equal(new[] { 10, 20, 30, 40, 50 }, extracted);
        Assert.True(heap.IsEmpty);
    }

    [Fact]
    public void Peek_ReturnsEarliestWithoutRemoving()
    {
        var heap = new CustomMinHeap();
        var earliest = Item(5);
        heap.Insert(Item(30));
        heap.Insert(earliest);
        heap.Insert(Item(20));

        Assert.Equal(earliest, heap.Peek());
        Assert.True(heap.TryPeek(out var peeked));
        Assert.Equal(earliest, peeked);
        Assert.Equal(3, heap.Count);
        Assert.Equal(earliest, heap.ExtractMin());
        Assert.Equal(2, heap.Count);
    }

    [Fact]
    public void Remove_ByMonitorId_RemovesItemFromMiddle()
    {
        var heap = new CustomMinHeap();
        var first = Item(10);
        var middle = Item(20);
        var last = Item(30);
        heap.Insert(first);
        heap.Insert(middle);
        heap.Insert(last);

        Assert.True(heap.Contains(middle.MonitorId));
        Assert.True(heap.Remove(middle.MonitorId));
        Assert.False(heap.Remove(middle.MonitorId));
        Assert.False(heap.Contains(middle.MonitorId));
        Assert.Equal(2, heap.Count);

        Assert.Equal(first, heap.ExtractMin());
        Assert.Equal(last, heap.ExtractMin());
        Assert.True(heap.IsEmpty);
    }

    [Fact]
    public void Insert_DuplicateMonitorId_Throws_AndHeapIsUnchanged()
    {
        var heap = new CustomMinHeap();
        var original = Item(30);
        heap.Insert(original);

        var duplicate = new MonitorScheduleItem(original.MonitorId, BaseTime.AddSeconds(1));
        Assert.Throws<InvalidOperationException>(() => heap.Insert(duplicate));

        Assert.Equal(1, heap.Count);
        Assert.Equal(original, heap.Peek());
    }

    [Fact]
    public void Upsert_ReplacesExistingSchedule_AndRestoresHeapOrder()
    {
        var heap = new CustomMinHeap();
        var a = Item(5, Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var b = Item(10, Guid.Parse("00000000-0000-0000-0000-000000000002"));
        var c = Item(15, Guid.Parse("00000000-0000-0000-0000-000000000003"));
        heap.Insert(a);
        heap.Insert(b);
        heap.Insert(c);

        // Move A later than everything else.
        var aLater = a with { NextCheckTime = BaseTime.AddSeconds(30) };
        heap.Upsert(aLater);
        Assert.Equal(3, heap.Count);
        Assert.Equal(b, heap.ExtractMin());
        Assert.Equal(c, heap.ExtractMin());
        Assert.Equal(aLater, heap.ExtractMin());

        // Move an item earlier than the root.
        heap.Insert(b);
        heap.Insert(c);
        var cEarliest = c with { NextCheckTime = BaseTime.AddSeconds(1) };
        heap.Upsert(cEarliest);
        Assert.Equal(cEarliest, heap.Peek());
        Assert.Equal(cEarliest, heap.ExtractMin());
        Assert.Equal(1, heap.Count);
        Assert.Equal(b, heap.ExtractMin());
    }

    [Fact]
    public void Upsert_NewMonitor_InsertsIt()
    {
        var heap = new CustomMinHeap();
        heap.Upsert(Item(10));
        heap.Upsert(Item(5));

        Assert.Equal(2, heap.Count);
        Assert.Equal(5, (int)(heap.Peek().NextCheckTime - BaseTime).TotalSeconds);
    }

    [Fact]
    public void DuplicateTimes_AreAllowed_AndOrderedDeterministicallyById()
    {
        var heap = new CustomMinHeap();
        var id1 = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var id2 = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var id3 = Guid.Parse("00000000-0000-0000-0000-000000000003");

        heap.Insert(Item(10, id3));
        heap.Insert(Item(10, id1));
        heap.Insert(Item(10, id2));

        Assert.Equal(id1, heap.ExtractMin().MonitorId);
        Assert.Equal(id2, heap.ExtractMin().MonitorId);
        Assert.Equal(id3, heap.ExtractMin().MonitorId);
    }

    [Fact]
    public void Snapshot_ReturnsAllItems_AndClearResetsHeap()
    {
        var heap = new CustomMinHeap();
        var items = Enumerable.Range(0, 20).Select(i => Item(i)).ToArray();
        foreach (var item in items)
        {
            heap.Insert(item);
        }

        var snapshot = heap.Snapshot();
        Assert.Equal(items.Length, snapshot.Count);
        Assert.Equal(items.OrderBy(i => i.MonitorId), snapshot.OrderBy(i => i.MonitorId));

        heap.Clear();
        Assert.Equal(0, heap.Count);
        Assert.True(heap.IsEmpty);
        Assert.False(heap.TryExtractMin(out _));
    }

    [Fact]
    public void ConcurrentInsertUpsertExtractRemove_KeepsHeapConsistent()
    {
        var heap = new CustomMinHeap();
        var ids = Enumerable.Range(0, 400).Select(_ => Guid.NewGuid()).ToArray();

        // Concurrent inserts of distinct monitors.
        Parallel.For(0, ids.Length, i => heap.Insert(new MonitorScheduleItem(ids[i], BaseTime.AddSeconds(i * 2))));
        Assert.Equal(ids.Length, heap.Count);

        // Concurrent upserts of the same 50 monitors (each monitor updated from several threads).
        Parallel.For(0, 500, i =>
            heap.Upsert(new MonitorScheduleItem(ids[i % 50], BaseTime.AddSeconds((i % 50) * 2 + (i % 7)))));
        Assert.Equal(ids.Length, heap.Count);

        // Concurrent removes of half the monitors.
        var removed = 0;
        Parallel.For(0, ids.Length, i =>
        {
            if (i % 2 == 0 && heap.Remove(ids[i]))
            {
                Interlocked.Increment(ref removed);
            }
        });
        Assert.Equal(ids.Length / 2, removed);
        Assert.Equal(ids.Length / 2, heap.Count);

        // Remaining items extract in non-decreasing NextCheckTime order, with no duplicates.
        var extracted = new List<MonitorScheduleItem>();
        while (heap.TryExtractMin(out var item))
        {
            extracted.Add(item);
        }

        Assert.Equal(ids.Length / 2, extracted.Count);
        Assert.Equal(extracted.Count, extracted.Select(e => e.MonitorId).Distinct().Count());
        Assert.Equal(
            extracted.OrderBy(e => e.NextCheckTime).ThenBy(e => e.MonitorId).Select(e => e.MonitorId),
            extracted.Select(e => e.MonitorId));
        Assert.All(ids.Where((_, i) => i % 2 == 1), id => Assert.Contains(id, extracted.Select(e => e.MonitorId)));
    }

    [Fact]
    public void ConcurrentProducersAndConsumers_NeverLoseOrDuplicateItems()
    {
        var heap = new CustomMinHeap();
        var produced = new ConcurrentDictionary<Guid, byte>();
        var consumed = new ConcurrentBag<Guid>();

        Parallel.Invoke(
            () => Parallel.For(0, 300, i =>
            {
                var id = Guid.NewGuid();
                produced[id] = 0;
                heap.Upsert(new MonitorScheduleItem(id, BaseTime.AddSeconds(i)));
            }),
            () =>
            {
                for (var spin = 0; spin < 2000; spin++)
                {
                    if (heap.TryExtractMin(out var item))
                    {
                        consumed.Add(item.MonitorId);
                    }
                }
            });

        while (heap.TryExtractMin(out var item))
        {
            consumed.Add(item.MonitorId);
        }

        Assert.Equal(300, produced.Count);
        Assert.Equal(produced.Keys.OrderBy(k => k), consumed.OrderBy(k => k));
    }
}
