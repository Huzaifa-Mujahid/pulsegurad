using PulseGuard.DataStructures;

namespace PulseGuard.Tests;

public class CircularBufferTests
{
    [Fact]
    public void EmptyBuffer_ReturnsEmptySnapshot_AndTryGetLatestIsFalse()
    {
        var buffer = new CircularBuffer<int>();

        Assert.Equal(50, buffer.Capacity);
        Assert.Equal(0, buffer.Count);
        Assert.False(buffer.IsFull);
        Assert.Empty(buffer.Snapshot());
        Assert.False(buffer.TryGetLatest(out _));
    }

    [Fact]
    public void InvalidCapacity_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CircularBuffer<int>(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CircularBuffer<int>(-5));
    }

    [Fact]
    public void AddBelowCapacity_KeepsItemsInInsertionOrder()
    {
        var buffer = new CircularBuffer<int>(5);
        buffer.Add(10);
        buffer.Add(20);
        buffer.Add(30);

        Assert.Equal(3, buffer.Count);
        Assert.False(buffer.IsFull);
        Assert.Equal(new[] { 10, 20, 30 }, buffer.Snapshot());
        Assert.True(buffer.TryGetLatest(out var latest));
        Assert.Equal(30, latest);
    }

    [Fact]
    public void AddPastCapacity_OverwritesOldestItem()
    {
        var buffer = new CircularBuffer<int>(3);
        buffer.Add(1);
        buffer.Add(2);
        buffer.Add(3);

        Assert.True(buffer.IsFull);
        Assert.Equal(new[] { 1, 2, 3 }, buffer.Snapshot());

        buffer.Add(4);
        Assert.Equal(3, buffer.Count);
        Assert.True(buffer.IsFull);
        Assert.Equal(new[] { 2, 3, 4 }, buffer.Snapshot());

        buffer.Add(5);
        buffer.Add(6);
        Assert.Equal(new[] { 4, 5, 6 }, buffer.Snapshot());
        Assert.True(buffer.TryGetLatest(out var latest));
        Assert.Equal(6, latest);
    }

    [Fact]
    public void DuplicateValues_AreKeptAsSeparateEntries()
    {
        var buffer = new CircularBuffer<string>(3);
        buffer.Add("up");
        buffer.Add("up");
        buffer.Add("up");

        Assert.Equal(3, buffer.Count);
        Assert.Equal(new[] { "up", "up", "up" }, buffer.Snapshot());

        buffer.Add("down");
        Assert.Equal(new[] { "up", "up", "down" }, buffer.Snapshot());
    }

    [Fact]
    public void ManyWrapArounds_KeepExactWindowInOrder()
    {
        var buffer = new CircularBuffer<int>(50);
        for (var i = 0; i < 1000; i++)
        {
            buffer.Add(i);
        }

        Assert.Equal(50, buffer.Count);
        Assert.True(buffer.IsFull);
        Assert.Equal(Enumerable.Range(950, 50), buffer.Snapshot());
        Assert.True(buffer.TryGetLatest(out var latest));
        Assert.Equal(999, latest);
    }

    [Fact]
    public void Clear_EmptiesBuffer_AndAllowsReuse()
    {
        var buffer = new CircularBuffer<int>(3);
        buffer.Add(1);
        buffer.Add(2);
        buffer.Add(3);
        buffer.Clear();

        Assert.Equal(0, buffer.Count);
        Assert.False(buffer.IsFull);
        Assert.False(buffer.TryGetLatest(out _));
        Assert.Empty(buffer.Snapshot());

        buffer.Add(9);
        Assert.Equal(new[] { 9 }, buffer.Snapshot());
    }

    [Fact]
    public void ConcurrentAdds_NeverExceedCapacity_AndKeepValidWindow()
    {
        var buffer = new CircularBuffer<int>(50);
        Parallel.For(0, 2000, i => buffer.Add(i));

        Assert.Equal(50, buffer.Count);
        Assert.True(buffer.IsFull);

        var snapshot = buffer.Snapshot();
        Assert.Equal(50, snapshot.Count);
        Assert.Equal(50, snapshot.Distinct().Count());
        Assert.All(snapshot, value => Assert.InRange(value, 0, 1999));
        Assert.True(buffer.TryGetLatest(out var latest));
        Assert.Contains(latest, snapshot);
    }
}
