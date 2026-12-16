namespace PulseGuard.DataStructures;

/// <summary>
/// Character trie for autocomplete over monitor names and domains. Each monitor is inserted under
/// its display name and (optionally) its domain; a terminal node keeps a set of monitor ids, so
/// several monitors may share a name. Matching is case-insensitive.
///
/// <para>
/// Thread-safe: the API updates it on monitor create/update/delete while search requests read it.
/// </para>
/// </summary>
public sealed class DomainTrie
{
    private sealed class Node
    {
        public Dictionary<char, Node> Children { get; } = [];

        public HashSet<Guid> MonitorIds { get; } = [];
    }

    private readonly Node _root = new();
    private readonly Dictionary<Guid, HashSet<string>> _keysByMonitor = [];
    private readonly object _sync = new();

    /// <summary>Number of monitors currently indexed.</summary>
    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _keysByMonitor.Count;
            }
        }
    }

    /// <summary>
    /// Adds or replaces a monitor's keys. Passing the same monitor id again removes its old keys
    /// first, so renames do not leave stale matches.
    /// </summary>
    public void Insert(Guid monitorId, string? name, string? domain = null)
    {
        if (monitorId == Guid.Empty)
        {
            throw new ArgumentException("A monitor id is required.", nameof(monitorId));
        }

        var keys = BuildKeys(name, domain);

        lock (_sync)
        {
            if (_keysByMonitor.TryGetValue(monitorId, out var previousKeys))
            {
                foreach (var key in previousKeys)
                {
                    RemoveKey(_root, key, 0, monitorId);
                }

                previousKeys.Clear();
            }
            else
            {
                previousKeys = new HashSet<string>(StringComparer.Ordinal);
                _keysByMonitor[monitorId] = previousKeys;
            }

            foreach (var key in keys)
            {
                AddKey(key, monitorId);
                previousKeys.Add(key);
            }
        }
    }

    /// <summary>Removes a monitor from every key. Returns false when the monitor is not indexed.</summary>
    public bool Remove(Guid monitorId)
    {
        lock (_sync)
        {
            if (!_keysByMonitor.TryGetValue(monitorId, out var keys))
            {
                return false;
            }

            foreach (var key in keys)
            {
                RemoveKey(_root, key, 0, monitorId);
            }

            _keysByMonitor.Remove(monitorId);
            return true;
        }
    }

    public bool Contains(Guid monitorId)
    {
        lock (_sync)
        {
            return _keysByMonitor.ContainsKey(monitorId);
        }
    }

    /// <summary>
    /// Returns up to <paramref name="maxResults"/> distinct monitor ids whose name or domain starts
    /// with <paramref name="prefix"/>. Results are ordered by the matched key (ordinal), then id.
    /// </summary>
    public IReadOnlyList<Guid> Search(string prefix, int maxResults = 20)
    {
        if (maxResults <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxResults), "maxResults must be greater than zero.");
        }

        var normalized = Normalize(prefix);
        if (normalized.Length == 0)
        {
            return [];
        }

        lock (_sync)
        {
            var node = _root;
            foreach (var c in normalized)
            {
                if (!node.Children.TryGetValue(c, out var next))
                {
                    return [];
                }

                node = next;
            }

            // A monitor can match via both name and domain; keep the lexicographically smallest key.
            var matches = new Dictionary<Guid, string>();
            var stack = new Stack<(Node Node, string Text)>();
            stack.Push((node, normalized));

            while (stack.Count > 0)
            {
                var (current, text) = stack.Pop();

                foreach (var id in current.MonitorIds)
                {
                    if (!matches.TryGetValue(id, out var existing) || string.CompareOrdinal(text, existing) < 0)
                    {
                        matches[id] = text;
                    }
                }

                foreach (var (character, child) in current.Children)
                {
                    stack.Push((child, text + character));
                }
            }

            return matches
                .OrderBy(m => m.Value, StringComparer.Ordinal)
                .ThenBy(m => m.Key)
                .Take(maxResults)
                .Select(m => m.Key)
                .ToArray();
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _root.Children.Clear();
            _root.MonitorIds.Clear();
            _keysByMonitor.Clear();
        }
    }

    private void AddKey(string key, Guid monitorId)
    {
        var node = _root;
        foreach (var c in key)
        {
            if (!node.Children.TryGetValue(c, out var child))
            {
                child = new Node();
                node.Children[c] = child;
            }

            node = child;
        }

        node.MonitorIds.Add(monitorId);
    }

    /// <summary>Removes the id and prunes nodes that become empty. Returns false if the key was absent.</summary>
    private static bool RemoveKey(Node node, string key, int depth, Guid monitorId)
    {
        if (depth == key.Length)
        {
            return node.MonitorIds.Remove(monitorId);
        }

        if (!node.Children.TryGetValue(key[depth], out var child))
        {
            return false;
        }

        if (!RemoveKey(child, key, depth + 1, monitorId))
        {
            return false;
        }

        if (child.MonitorIds.Count == 0 && child.Children.Count == 0)
        {
            node.Children.Remove(key[depth]);
        }

        return true;
    }

    private static HashSet<string> BuildKeys(string? name, string? domain)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);

        var normalizedName = Normalize(name);
        if (normalizedName.Length > 0)
        {
            keys.Add(normalizedName);
        }

        if (!string.IsNullOrWhiteSpace(domain))
        {
            var normalizedDomain = Normalize(domain).TrimEnd('.');
            if (normalizedDomain.Length > 0)
            {
                keys.Add(normalizedDomain);
            }
        }

        if (keys.Count == 0)
        {
            throw new ArgumentException("A monitor name or domain is required.", nameof(name));
        }

        return keys;
    }

    private static string Normalize(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant();
}
