# PulseGuard — Handoff

> Update this file at the end of every task. Newest entry on top.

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
