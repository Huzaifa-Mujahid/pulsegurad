# PulseGuard — Data Structures (Task 2)

Three custom structures live in `backend-csharp/DataStructures/`. They are written from scratch: no
`PriorityQueue`, `SortedSet`, `SortedDictionary` or similar built-ins are used for their core logic.

| Structure | Used for | Thread-safe |
|---|---|---|
| `CustomMinHeap` | Scheduling monitors by `NextCheckTime` | Yes (single lock) |
| `CircularBuffer<T>` | Last 50 ping results per monitor | Yes (single lock) |
| `DomainTrie` | Prefix search / autocomplete over names and domains | Yes (single lock) |

`n` = number of monitors, `L` = key/prefix length, `k` = buffer capacity (50 by default),
`S` = number of characters in the matching subtree, `m` = number of matches.

---

## 1. CustomMinHeap

**File:** `DataStructures/CustomMinHeap.cs`

A binary **min-heap** stored in a `List<MonitorScheduleItem>`, ordered by `NextCheckTime`. Equal times
are broken by `MonitorId`, so extraction is deterministic. `MonitorScheduleItem` is a small record:

```csharp
public sealed record MonitorScheduleItem(Guid MonitorId, DateTimeOffset NextCheckTime);
```

### Internal design

- Complete binary tree in an array:
  - parent of `i` = `(i - 1) / 2`
  - children of `i` = `2i + 1`, `2i + 2`
- `Dictionary<Guid, int> _indexById` maps a monitor id to its array index. This is what makes
  `Remove(id)` and `Upsert` possible in `O(log n)` instead of scanning the whole heap.
- `Insert` rejects a duplicate monitor id (`InvalidOperationException`); `Upsert` replaces the
  existing schedule (used when a monitor's interval changes).
- `SiftUp` after insert / decrease-key, `SiftDown` after extract-min / increase-key.
- All public members lock a private `_sync` object.

### Operations

| Operation | Time | Space | Notes |
|---|---|---|---|
| `Insert(item)` | `O(log n)` | `O(1)` extra | Throws on duplicate monitor id |
| `Upsert(item)` | `O(log n)` | `O(1)` extra | Insert or replace, then restore heap order |
| `Peek()` / `TryPeek()` | `O(1)` | `O(1)` | Earliest schedule |
| `ExtractMin()` / `TryExtractMin()` | `O(log n)` | `O(1)` | Remove root, move last item to root, sift down |
| `Remove(monitorId)` | `O(log n)` | `O(1)` | Index lookup + sift |
| `Contains(monitorId)` | `O(1)` | `O(1)` | Dictionary lookup |
| `Snapshot()` | `O(n)` | `O(n)` | Copy in heap order (not sorted) |
| `Clear()` | `O(n)` | `O(1)` | Removes references |
| Overall space | — | `O(n)` | Array + index dictionary |

### Viva explanation

> The scheduler always needs the monitor that is due first. A sorted list would make insert `O(n)`
> because every new item shifts elements. A heap gives `O(log n)` insert and `O(log n)` extract-min,
> with `O(1)` peek. A dictionary from monitor id to array index lets us remove or update a monitor
> directly when the API edits or deletes it, instead of scanning the heap. Equal timestamps are
> broken by id so the order is repeatable. The lock is fine here because the critical sections are
> tiny and the engine performs a handful of operations per second, not millions.

---

## 2. CircularBuffer&lt;T&gt;

**File:** `DataStructures/CircularBuffer.cs`

A fixed-capacity ring buffer. The monitoring engine keeps the last `50` check results per monitor
(`DefaultCapacity = 50`) without allocating a growing list or shifting elements.

### Internal design

- Backing array `T[] _items` of fixed `Capacity`.
- `_start` points at the oldest element, `_count` is how many slots are used.
- While not full: write at `(_start + _count) % Capacity`, then increment `_count`.
- When full: overwrite the slot at `_start`, then advance `_start` (oldest is dropped).
- `Snapshot()` copies out `_count` items oldest-first.
- All public members lock a private `_sync` object.

### Operations

| Operation | Time | Space | Notes |
|---|---|---|---|
| `Add(item)` | `O(1)` | `O(1)` | Overwrites oldest when full |
| `TryGetLatest()` | `O(1)` | `O(1)` | Most recent item |
| `Snapshot()` | `O(k)` | `O(k)` | Oldest → newest copy |
| `Count` / `IsFull` / `Capacity` | `O(1)` | `O(1)` | |
| `Clear()` | `O(k)` | `O(1)` | Resets indexes |
| Overall space | — | `O(k)` | `k = 50` by default |

### Viva explanation

> We only need recent history for the dashboard and incident logic. A `List` would keep growing and
> removing the first element is `O(n)` because the rest shift. A circular buffer wraps around the
> same array, so adding is always `O(1)`, memory is bounded, and the oldest result is replaced
> automatically. Duplicate values are fine because every ping is a separate slot.

---

## 3. DomainTrie

**File:** `DataStructures/DomainTrie.cs`

A character trie for **prefix search** over monitor names and domains, used by the dashboard
search API (`GET /api/monitors/search?q=...`, Task 6).

### Internal design

- Each node has `Dictionary<char, Node> Children` and `HashSet<Guid> MonitorIds`.
- A monitor is inserted under **two keys**: its display name and its domain (domain optional).
- Terminal nodes store a **set** of monitor ids, so several monitors can share a name (or a domain).
- `_keysByMonitor` remembers every key inserted for each monitor. Re-inserting the same monitor id
  first removes its old keys, so renames do not leave stale matches.
- `Remove` walks each key, removes the id from the terminal set, and prunes empty nodes. A shared
  prefix used by another monitor is never removed.
- Matching is case-insensitive: keys and prefixes are trimmed and lowercased.
- Search is prefix-only (`zov` matches `zoverex`, `production` does not match `zoverex production`).
- All public members lock a private `_sync` object.

### Operations

| Operation | Time | Space | Notes |
|---|---|---|---|
| `Insert(id, name, domain)` | `O(L)` expected | `O(L)` | Upsert; two keys per monitor |
| `Remove(id)` | `O(L)` | `O(1)` extra | Removes both keys + prunes |
| `Search(prefix, maxResults)` | `O(L + S + m log m)` | `O(m)` | Walk prefix, collect subtree, sort, cap results |
| `Contains(id)` | `O(1)` | `O(1)` | Dictionary lookup |
| `Count` | `O(1)` | `O(1)` | Monitors indexed |
| `Clear()` | `O(total chars)` | `O(1)` | Drops the root's children |
| Overall space | — | `O(total characters)` | Shared prefixes stored once |

`Search` returns distinct monitor ids ordered by the matched key (ordinal), then id. A monitor that
matches by both name and domain appears once.

### Viva explanation

> A database `LIKE 'prefix%'` query or a linear scan over all monitors would work for a few rows but
> does not scale and cannot give instant autocomplete. A trie stores shared prefixes once: finding
> the prefix node is `O(prefix length)`, then we only visit the subtree below it. Each terminal node
> keeps a set of ids because two monitors can have the same name. Re-inserting a monitor replaces
> its old keys so editing a name does not leave a ghost result. Removal prunes only nodes that become
> empty, so other monitors sharing a prefix keep working.

---

## Thread safety

All three structures are shared between the ASP.NET Core request pipeline and the monitoring
`BackgroundService`. Each uses one private `lock` around every public operation:

- The heap's critical sections are tiny (`O(log n)`).
- The ring buffer writes are `O(1)`.
- Trie inserts/removes are `O(L)`; searches copy their results before returning.

Tests include concurrent cases:

- heap: concurrent inserts, upserts, removes, producers + consumers, final order/count checks;
- buffer: 2,000 concurrent adds keep exactly 50 distinct values;
- trie: concurrent inserts + searches, then concurrent removes, with per-monitor result checks.

---

## How these plug into later tasks

| Task | Usage |
|---|---|
| Task 3 (monitoring engine — implemented) | `CustomMinHeap` schedules `NextCheckTime`; `CircularBuffer<CheckResult>` keeps the last 50 results per monitor and is rebuilt from recent `PingLogs` on startup |
| Task 6 (search + status page — implemented) | `DomainTrie` backs `GET /api/monitors/search?q=...` (user-scoped, prefix-only, max 20); `MonitorService` keeps the trie in sync on create/update/delete. Public status pages use the unique monitor `slug` and unauthenticated `GET /api/status/{slug}` |

No EF entities or REST endpoints were changed in Task 2. Task 3 added nullable `PingLog` columns
(`DnsMs`, `IcmpReachable`, `CertificateExpiresAt`) and the monitoring engine, but no REST endpoints.
