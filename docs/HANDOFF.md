# PulseGuard — Handoff

> Update this file at the end of every task. Newest entry on top.

## Task 3 — Monitoring engine ✅ (Abdullah)

**Branch:** `main` (user asked to commit/push directly to `main` instead of creating `task-3-engine`)
**Owner:** Abdullah (`imabdullah-dev` / `imabdullahzahid1@gmail.com`)

### What was done

- `backend-csharp/Monitoring/MonitoringEngine.cs` — singleton `BackgroundService`:
  - On startup/reload (`InitializeAsync`): loads every monitor from the database, pushes all into
    `CustomMinHeap` (`NextCheckTime = now`), restores each monitor's last 50 `PingLogs` into its
    `CircularBuffer<CheckResult>`, restores trailing consecutive-failure count and any open incident.
  - `MonitorService` calls `NotifyMonitorCreated` / `NotifyMonitorUpdated` / `NotifyMonitorDeleted`
    after save, so the heap and runtime state follow API changes immediately. Updates queue an
    immediate re-check; an in-flight check for the old URL is discarded via a runtime version.
  - Checks run through `IWebsiteChecker`; `SemaphoreSlim` limits concurrency
    (`Monitoring:MaxConcurrentChecks`, default 10). `CheckMonitorAsync` saves `PingLogs`, updates
    `Monitor.Status`, opens/closes incidents, adds the result to the 50-item ring buffer and
    re-inserts the next check time into the heap.
  - **Status rules:** `Pending` until first result; success below `SlowThresholdMs` (default 2000)
    → `Operational`; slow success or 1–2 consecutive failures → `Degraded`; 3 consecutive failures
    → `Down` + one open incident; first success resets the streak, closes the open incident and
    sets `Operational`/`Degraded` (slow). Existing open incidents are never duplicated.
- `backend-csharp/Monitoring/SsrfGuard.cs` — SSRF protection:
  - only `http`/`https`, host required, no embedded credentials, blocks `localhost`/`*.localhost`
    and known metadata hostnames;
  - blocks loopback, private, link-local, CGNAT/metadata (`169.254.169.254`, `100.100.100.200`,
    `fd00:ec2::254`), multicast/reserved/documentation ranges for IPv4, IPv6 and IPv4-mapped IPv6;
  - `ResolveAllowedAddressesAsync` rejects a host if **any** resolved address is blocked;
  - `ConnectAsync` resolves and validates, then opens the socket only to the vetted IP.
    `SocketsHttpHandler.ConnectCallback` calls it at **connection time**, so DNS rebinding is
    blocked; redirects are followed manually and every hop is re-validated before sending.
- `backend-csharp/Monitoring/WebsiteChecker.cs` — one check = DNS timing + HTTP GET:
  - `HttpClient` (SocketsHttpHandler, no auto-redirect, no proxy/cookies) with whole-check timeout
    (`Monitoring:RequestTimeoutSeconds`, default 10s), up to `Monitoring:MaxRedirects` (default 5),
    measures latency to response headers and final status code (`2xx/3xx` = success, `4xx/5xx` = failure);
  - `DnsMs` records resolution time (also persisted);
  - optional ICMP `Ping` (`Monitoring:EnableIcmp`, default true) is informational only — a failed or
    unavailable ping never makes a check fail; result stored in nullable `IcmpReachable`;
  - for `https`, a separate `SslStream` probe (through the SSRF guard) reads the leaf certificate
    expiry → nullable `CertificateExpiresAt`; probe failure is ignored and never fails the check.
- `backend-csharp/Monitoring/PingLogRetentionService.cs` — hosted service that deletes `PingLogs`
  older than `Monitoring:LogRetentionDays` (default **30**) with a set-based SQL `DELETE`
  (`DeleteExpiredAsync` is public/static so it is unit-tested); sweep interval default 60 minutes.
- `PingLog` model + migration `20261216181737_AddPingCheckDetails`: three nullable columns
  `DnsMs` (int?), `IcmpReachable` (bool?), `CertificateExpiresAt` (DateTimeOffset?).
- `Program.cs` DI: `MonitoringOptions` bound from the `Monitoring` config section, singleton
  `SsrfGuard`, `IWebsiteChecker → WebsiteChecker`, `MonitoringEngine` + hosted service,
  `PingLogRetentionService`. `appsettings.json` has defaults; `.env.example` lists optional
  `Monitoring__*` variables.
- `TestWebAppFactory` sets `Monitoring:Enabled=false` so API tests do not run network checks;
  `MonitoringEngineWiringTests` verifies create/update/delete from the API notify the engine.
- Tests in `backend-csharp/Tests/Monitoring/` (63 new tests): SSRF address/URL/redirect/DNS-rebind
  blocking, checker behaviour (200/500/ICMP-only failure/redirects/too many redirects), incident
  open at 3 failures + close on first success + no duplicates + streak reset, slow-response
  `Degraded`, restart reload of buffer/streak/open incident, 50-item buffer bound, notification
  sync, stale in-flight update discard, concurrency limit (max 2), background loop startup check,
  retention deletion.

### Verification

```powershell
dotnet test backend-csharp
```
**116 passed, 0 failed** (53 existing Task 1–2 tests + 63 new Task 3 tests).

Also ran a temporary (not committed) real-network smoke test of `WebsiteChecker` against
`https://example.com`: success, HTTP 200, DNS ms present, certificate expiry read. Migration was
generated with Npgsql; as with Task 1, **Docker is not installed on this machine**, so the new
migration was not applied to a live PostgreSQL (it is exercised by SQLite `EnsureCreated` in tests).
ICMP against a real host and live PostgreSQL/SQLite-independent behaviour are untested.

### Notes for the next person (Task 4 — Aimen, frontend)

- No REST endpoints were added or changed in Task 3. `MonitorResponse` is unchanged; engine results
  live in `PingLogs` (now also with nullable `DnsMs`, `IcmpReachable`, `CertificateExpiresAt`) and
  `Incidents`. There is still no REST endpoint to list a monitor's ping logs/incidents — Task 4
  will likely need to add one (scoped to the logged-in user, `404` for others) and document it in
  `docs/API.md`.
- Statuses the UI can show: `Pending`, `Operational`, `Degraded`, `Down` (see status rules above).
- Run `dotnet ef database update --project backend-csharp` on a machine with Docker/PostgreSQL to
  apply both migrations (`InitialCreate` + `AddPingCheckDetails`).
- Integration tests use `Monitoring:Enabled=false`; if the frontend/backend work adds API tests
  that touch monitors, they inherit that setting. Engine tests live in `Tests/Monitoring/` and use
  a scripted `IWebsiteChecker` + temp SQLite file.
- Alerts on incident open/close are **not** implemented yet (Task 5).

### Next up — Task 4 (Aimen): React frontend

Read `CLAUDE.md`, this file, `docs/API.md` first. Build the React/Vite/TS/Tailwind app in
`frontend/` following `docs/design/` (black/white minimalist, Inter, `#09090B` / `#FFFFFF`):
register, login, dashboard (status dots, latency bars, uptime), add/edit/delete monitor, monitor
detail with latency chart and incidents; loading/empty/error states + mobile; API base URL from env.
Add any missing backend endpoint with tests and update docs. Commit on `task-4-frontend` (or as the
user directs) and push.

---

## Task 2 — Custom data structures ✅ (Aliyan)

**Branch:** `task-2-dsa` · **Owner:** Aliyan (`muhammadaliyanshahid` / `jimastronaut@gmail.com`)
**Base:** branched from `task-1-setup` because Task 1 is not merged into `main` yet. Merge Task 1
first, then merge/rebase this branch (or merge this branch directly after Task 1's PR).

### What was done

- `backend-csharp/DataStructures/CustomMinHeap.cs` — binary min-heap of `MonitorScheduleItem`
  (`MonitorId`, `NextCheckTime`). Insert, upsert, peek, extract-min, remove-by-id (via id→index
  dictionary), contains, snapshot, clear. Ties broken by monitor id. Duplicate id insert throws.
- `backend-csharp/DataStructures/CircularBuffer.cs` — generic fixed-capacity ring buffer, default
  capacity **50**, oldest-first snapshot, latest lookup, clear. Overwrites the oldest item when full.
- `backend-csharp/DataStructures/DomainTrie.cs` — character trie over monitor **names and domains**,
  case-insensitive prefix search, multiple monitors per name/domain, upsert (re-insert replaces old
  keys), remove with node pruning, `maxResults` cap.
- All three are thread-safe (one private lock each) for the shared background-service + API usage.
- Tests in `backend-csharp/Tests/DataStructures/` (empty, full, duplicate, ordering, pruning,
  max-results, concurrent inserts/searches/removes/producers-consumers).
- `docs/DSA.md` — operations, time/space complexity, design notes and viva explanations.

### Verification

```powershell
dotnet test backend-csharp
```
**53 passed, 0 failed** (24 existing Task 1 tests + 29 new data-structure tests).

### Notes for the next person (Task 3 — Abdullah)

- Use `CustomMinHeap` for scheduling. `Insert` throws if a monitor id already exists; use `Upsert`
  when a monitor's interval changes, `Remove(id)` when a monitor is deleted, and `ExtractMin` for the
  next due check. `TryPeek`/`TryExtractMin` avoid exceptions when the heap is empty.
- Use `CircularBuffer<PingResult>` with the default capacity (50) per monitor for recent results.
- Use `DomainTrie` only when Task 6 adds search; it is not wired into the API yet.
- No database schema or REST endpoint changes in Task 2. Task 1's migration and endpoints are
  unchanged.
- The heap is not persisted; after a restart the engine should reload monitors from the database and
  re-insert them (Task 3 requirement).
- Keep new structures from using built-in `PriorityQueue`/`SortedSet`/`SortedDictionary` — that is a
  hard rule from the assignment and `CLAUDE.md`.

### Next up — Task 3 (Abdullah): Monitoring engine

Read `CLAUDE.md`, this file, `docs/DSA.md`, then build the `BackgroundService` that uses the heap,
buffer, HttpClient/DNS/ICMP/TLS checks, incidents after 3 failures, SSRF protection, and 30-day log
retention. Branch: `task-3-engine`.

---

## Task 1 — Setup, database, auth, monitor CRUD ✅ (Huzaifa)

**Branch:** `task-1-setup` · **Owner:** Huzaifa (`Huzaifa-Mujahid` / `huzaifa.official.dev@gmail.com`)

### What was done

- Created repo structure: `backend-csharp/`, `frontend/`, `ml-python/`, `docs/`.
- Moved the provided inputs into `docs/`: `docs/architecture.md`, `docs/design/` (Google Stitch
  exports + design system), `docs/team-plan.docx`.
- `CLAUDE.md` — shared team rules (stack, `/api` routes, UTC, secrets in env only, tests, handoff).
- `docker-compose.yml` (PostgreSQL 17) + `.env.example` + `.gitignore`.
- **.NET 10 Web API** in `backend-csharp/` (project root, namespace `PulseGuard`):
  - Entities + EF Core model (`Data/Entities`, `Data/PulseGuardDbContext.cs`):
    - `Users` (Id, Email unique, PasswordHash, Plan = Free/Pro, CreatedAt)
    - `Monitors` (Id, UserId, Name, Url, IntervalSeconds, Status, IsPublic, CreatedAt)
    - `PingLogs` (Id bigint identity, MonitorId, Timestamp, LatencyMs, StatusCode, Success, Error)
    - `Incidents` (Id, MonitorId, StartedAt, EndedAt, Reason)
    - Index `IX_PingLogs_MonitorId_Timestamp` on `PingLogs(MonitorId, Timestamp)`.
    - Cascade delete: User → Monitors → PingLogs / Incidents.
  - Initial EF Core migration `Migrations/*_InitialCreate.cs` (PostgreSQL/Npgsql).
  - `POST /api/auth/register`, `POST /api/auth/login`, `GET /api/auth/me`:
    hashed passwords (ASP.NET Core Identity `PasswordHasher<User>`), JWT HS256 (7-day default,
    claims `sub`, `email`, `plan`, `jti`).
  - Monitor CRUD `GET/POST /api/monitors`, `GET/PUT/DELETE /api/monitors/{id}` — all scoped to the
    logged-in user; other users get `404`.
  - `GET /api/health`.
  - Errors always `{ "error": "..." }`, enums serialized as strings, UTC timestamps.
- Docs: `docs/API.md` (all endpoints + shapes), `README.md` (how to run).
- Tests in `backend-csharp/Tests` (xUnit + WebApplicationFactory + SQLite in-memory):
  auth, JWT, CRUD, per-user isolation, validation, model/index checks.
- Verification: `dotnet test backend-csharp` → **24 passed, 0 failed**. API smoke-tested manually
  (started with env vars: `GET /api/health` → 200, `GET /api/monitors` without token → 401).

### How to run locally

```powershell
# 1. Copy env file and fill in real values (never commit .env)
Copy-Item .env.example .env

# 2. Start PostgreSQL (Docker Desktop required)
docker compose up -d db

# 3. Load env vars into the current shell and apply migrations
Get-Content .env | ForEach-Object {
  if ($_ -match '^\s*([^#][^=]*)=(.*)$') { Set-Item "Env:$($Matches[1].Trim())" $Matches[2].Trim() }
}
dotnet tool restore
dotnet ef database update --project backend-csharp

# 4. Run the API (http://localhost:5080)
dotnet run --project backend-csharp
```

```powershell
# Run all backend tests (no Docker needed — tests use SQLite in-memory)
dotnet test backend-csharp
```

### Required environment variables

| Variable | Used by | Notes |
|---|---|---|
| `ConnectionStrings__Default` | API + `dotnet ef` | e.g. `Host=localhost;Port=5432;Database=pulseguard;Username=pulseguard;Password=...` |
| `Jwt__Secret` | API | **At least 32 bytes**; API refuses to start without it |
| `Jwt__Issuer`, `Jwt__Audience` | API | Default `PulseGuard` (also in `appsettings.json`) |
| `Jwt__ExpiryMinutes` | API | Optional, default `10080` (7 days) |
| `POSTGRES_*` | docker compose | DB user/password/name/port |

### Not verified on this machine

- **Docker is not installed** on the machine where Task 1 was built, so `docker compose up -d db`
  and `dotnet ef database update` against a live PostgreSQL were **not** run. The migration
  (`20261216170057_InitialCreate`) was generated with Npgsql and inspected: all 4 tables, FKs,
  unique email index, and `IX_PingLogs_MonitorId_Timestamp` are present. Please run the two
  commands once on a machine with Docker Desktop and confirm.
- `Migrations/PulseGuardDbContextModelSnapshot.cs` and `20261216170057_InitialCreate.Designer.cs`
  are generated files — do not edit them by hand; add new migrations with `dotnet ef migrations add`.

### Notes / decisions for the next person

- **.NET 10 SDK is required** (`TargetFramework` is `net10.0`). This machine only had .NET 8
  globally; the SDK was installed to `C:\Users\ST\.dotnet10` for the build — add it to `PATH` or
  install .NET 10 normally before running `dotnet` commands.
- `PulseGuard.csproj` is at the `backend-csharp/` root, and `Tests/` is excluded from its compile
  globs. Solution file `backend-csharp/PulseGuard.sln` ties both projects together so
  `dotnet test backend-csharp` works from the repo root.
- Design-time factory `PulseGuardDbContextFactory` lets `dotnet ef migrations add ...` work without
  starting the API; runtime still requires `ConnectionStrings__Default`.
- `Monitors` does **not** have `Slug` yet — Task 6 adds the slug setting + migration as planned.
- `PingLogs` has the composite index and `Incidents`/`PingLogs` FKs are ready for the monitoring
  engine. Only the monitoring engine should write `PingLogs`/`Incidents` (Task 3).
- Plan limits are **not** enforced yet (Task 9): any Free user can currently create unlimited
  monitors with a minimum interval of 30s.
- Rate limiting on login/register and CORS are not added yet (planned in Task 9 / when frontend
  needs it).
- The remote repo was empty; `main` holds the baseline docs and `task-1-setup` holds Task 1.
  Open a PR from `task-1-setup` → `main` and have a teammate review before merging.

### Next up — Task 2 (Aliyan): Custom data structures

Read `CLAUDE.md`, this file, `docs/API.md`, then add `backend-csharp/DataStructures/` with
`CustomMinHeap`, `CircularBuffer`, `DomainTrie` (written from scratch, thread-safe, tested) and
`docs/DSA.md`. Branch: `task-2-dsa`.
