using System.Collections.Concurrent;
using PulseGuard.DataStructures;

namespace PulseGuard.Tests;

public class DomainTrieTests
{
    [Fact]
    public void EmptyTrie_ReturnsNoMatches()
    {
        var trie = new DomainTrie();

        Assert.Equal(0, trie.Count);
        Assert.Empty(trie.Search(""));
        Assert.Empty(trie.Search("   "));
        Assert.Empty(trie.Search("zoverex"));
        Assert.False(trie.Contains(Guid.NewGuid()));
        Assert.False(trie.Remove(Guid.NewGuid()));
    }

    [Fact]
    public void InsertAndSearch_MatchesNamesAndDomains_CaseInsensitively()
    {
        var trie = new DomainTrie();
        var id = Guid.NewGuid();
        trie.Insert(id, "Zoverex Production API", "API.Zoverex.com");

        Assert.Equal(1, trie.Count);
        Assert.True(trie.Contains(id));

        // Name prefixes.
        Assert.Equal(new[] { id }, trie.Search("zov"));
        Assert.Equal(new[] { id }, trie.Search("  ZOVEREX PROD  "));

        // Domain prefix.
        Assert.Equal(new[] { id }, trie.Search("api.zov"));
        Assert.Equal(new[] { id }, trie.Search("API.ZOVEREX.COM"));

        // Prefix only — not substring matches.
        Assert.Empty(trie.Search("production"));
        Assert.Empty(trie.Search("zoverex.com"));
        Assert.Empty(trie.Search("missing"));
    }

    [Fact]
    public void SeveralMonitors_CanShareTheSameName()
    {
        var trie = new DomainTrie();
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var id3 = Guid.NewGuid();

        trie.Insert(id1, "Zoverex");
        trie.Insert(id2, "Zoverex");
        trie.Insert(id3, "Zoverex Billing");

        var matches = trie.Search("zov");
        Assert.Equal(3, matches.Count);
        Assert.Contains(id1, matches);
        Assert.Contains(id2, matches);
        Assert.Contains(id3, matches);

        Assert.True(trie.Remove(id1));
        var remaining = trie.Search("zov");
        Assert.Equal(2, remaining.Count);
        Assert.DoesNotContain(id1, remaining);
        Assert.Contains(id2, remaining);
        Assert.Contains(id3, remaining);
        Assert.Equal(2, trie.Count);

        Assert.True(trie.Remove(id2));
        Assert.Equal(new[] { id3 }, trie.Search("zov"));
        Assert.False(trie.Remove(id2));
    }

    [Fact]
    public void InsertSameMonitorAgain_ReplacesOldKeys()
    {
        var trie = new DomainTrie();
        var id = Guid.NewGuid();

        trie.Insert(id, "Old Name", "old.example.com");
        Assert.Equal(new[] { id }, trie.Search("old"));

        trie.Insert(id, "New Name", "new.example.com");

        Assert.Equal(1, trie.Count);
        Assert.Empty(trie.Search("old"));
        Assert.Equal(new[] { id }, trie.Search("new n"));
        Assert.Equal(new[] { id }, trie.Search("new.example"));
    }

    [Fact]
    public void Remove_PrunesNodesWithoutBreakingSharedPrefixes()
    {
        var trie = new DomainTrie();
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();

        trie.Insert(id1, "api.zoverex.com", "api.zoverex.com");
        trie.Insert(id2, "api.other.com", "api.other.com");

        Assert.True(trie.Remove(id1));
        Assert.False(trie.Contains(id1));
        Assert.True(trie.Contains(id2));

        Assert.Empty(trie.Search("api.zoverex"));
        Assert.Equal(new[] { id2 }, trie.Search("api.other"));
        Assert.Equal(new[] { id2 }, trie.Search("api."));

        // Removed monitor can be inserted again.
        trie.Insert(id1, "api.zoverex.com");
        Assert.Equal(new[] { id1 }, trie.Search("api.zoverex"));
        Assert.Equal(2, trie.Count);
    }

    [Fact]
    public void BlankNameAndDomain_Throws_AndEmptyMonitorIdThrows()
    {
        var trie = new DomainTrie();

        Assert.Throws<ArgumentException>(() => trie.Insert(Guid.NewGuid(), "   ", "  "));
        Assert.Throws<ArgumentException>(() => trie.Insert(Guid.NewGuid(), null, null));
        Assert.Throws<ArgumentException>(() => trie.Insert(Guid.Empty, "Zoverex"));
        Assert.Equal(0, trie.Count);

        // A valid domain alone is enough.
        var id = Guid.NewGuid();
        trie.Insert(id, null, "example.com");
        Assert.Equal(new[] { id }, trie.Search("exam"));
    }

    [Fact]
    public void Search_ReturnsDistinctMonitorIds_RespectsMaxResults()
    {
        var trie = new DomainTrie();
        var ids = Enumerable.Range(0, 25).Select(_ => Guid.NewGuid()).ToArray();
        for (var i = 0; i < ids.Length; i++)
        {
            trie.Insert(ids[i], $"Monitor {i:D2}", $"monitor{i:D2}.example.com");
        }

        var limited = trie.Search("monitor", 10);
        Assert.Equal(10, limited.Count);
        Assert.Equal(10, limited.Distinct().Count());
        Assert.All(limited, id => Assert.Contains(id, ids));

        var all = trie.Search("monitor", 100);
        Assert.Equal(25, all.Count);
        Assert.Equal(25, all.Distinct().Count());

        Assert.Throws<ArgumentOutOfRangeException>(() => trie.Search("monitor", 0));
    }

    [Fact]
    public void MonitorMatchingByNameAndDomain_AppearsOnlyOnce()
    {
        var trie = new DomainTrie();
        var id = Guid.NewGuid();
        trie.Insert(id, "zoverex", "zoverex.com");

        Assert.Equal(new[] { id }, trie.Search("zoverex"));
        Assert.Equal(new[] { id }, trie.Search("zoverex.com"));
    }

    [Fact]
    public void Clear_RemovesEverything()
    {
        var trie = new DomainTrie();
        trie.Insert(Guid.NewGuid(), "Zoverex", "zoverex.com");
        trie.Insert(Guid.NewGuid(), "Example", "example.com");
        Assert.Equal(2, trie.Count);

        trie.Clear();

        Assert.Equal(0, trie.Count);
        Assert.Empty(trie.Search("z"));
        Assert.Empty(trie.Search("e"));
    }

    [Fact]
    public void ConcurrentInsertSearchRemove_RemainsConsistent()
    {
        var trie = new DomainTrie();
        var ids = Enumerable.Range(0, 300).Select(_ => Guid.NewGuid()).ToArray();
        var errors = new ConcurrentBag<Exception>();

        // Inserts and searches run at the same time.
        Parallel.Invoke(
            () => Parallel.For(0, ids.Length, i =>
            {
                try
                {
                    trie.Insert(ids[i], $"site-{i:D4}", $"site{i:D4}.example.com");
                }
                catch (Exception ex)
                {
                    errors.Add(ex);
                }
            }),
            () => Parallel.For(0, 600, i =>
            {
                try
                {
                    trie.Search("site");
                    trie.Search($"site-{i % 300:D4}");
                }
                catch (Exception ex)
                {
                    errors.Add(ex);
                }
            }));

        Assert.Empty(errors);
        Assert.Equal(ids.Length, trie.Count);

        var allMatches = trie.Search("site", 1000);
        Assert.Equal(ids.Length, allMatches.Count);
        Assert.Equal(ids.OrderBy(i => i), allMatches.OrderBy(i => i));

        // Remove every even-indexed monitor concurrently.
        var removed = 0;
        Parallel.For(0, ids.Length, i =>
        {
            if (i % 2 == 0 && trie.Remove(ids[i]))
            {
                Interlocked.Increment(ref removed);
            }
        });

        Assert.Equal(ids.Length / 2, removed);
        Assert.Equal(ids.Length / 2, trie.Count);

        for (var i = 0; i < ids.Length; i++)
        {
            var fullName = $"site-{i:D4}";
            if (i % 2 == 0)
            {
                Assert.Empty(trie.Search(fullName));
                Assert.False(trie.Contains(ids[i]));
            }
            else
            {
                Assert.Equal(new[] { ids[i] }, trie.Search(fullName));
                Assert.True(trie.Contains(ids[i]));
            }
        }
    }
}
