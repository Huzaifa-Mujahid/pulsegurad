# PulseGuard — Website Uptime Monitoring

PulseGuard checks websites on a schedule, records latency and status, opens incidents after 3
consecutive failures, sends alerts, and shows a live dashboard plus optional public status pages.

- **Frontend:** React + Vite + TypeScript + Tailwind (`frontend/`) — Task 4+
- **Backend:** C# .NET 10 Web API + EF Core + PostgreSQL + SignalR (`backend-csharp/`)
- **ML service:** Python FastAPI + Pandas/NumPy/scikit-learn/Matplotlib (`ml-python/`) — Task 7–8
- **Docs:** `docs/architecture.md`, `docs/API.md`, `docs/HANDOFF.md`, `docs/design/`

## Current status

Tasks 1–2 are complete: repo setup, PostgreSQL schema + initial migration, JWT auth
(register/login/me), per-user monitor CRUD, and the custom data structures
(`CustomMinHeap`, `CircularBuffer`, `DomainTrie`). See `docs/HANDOFF.md`, `docs/API.md`, and
`docs/DSA.md`.

## Prerequisites

- **.NET 10 SDK** (the API targets `net10.0`)
- **Docker Desktop** (for local PostgreSQL)
- Node.js 20+ (frontend, Task 4+)
- Python 3.11+ (ML service, Task 7+)

## Run locally

```powershell
# 1. Environment file (never commit .env)
Copy-Item .env.example .env
# edit .env → set POSTGRES_PASSWORD, ConnectionStrings__Default (same password), Jwt__Secret (32+ chars)

# 2. Load .env into this shell
Get-Content .env | ForEach-Object {
  if ($_ -match '^\s*([^#][^=]*)=(.*)$') { Set-Item "Env:$($Matches[1].Trim())" $Matches[2].Trim() }
}

# 3. Start PostgreSQL
docker compose up -d db

# 4. Apply database migrations
dotnet tool restore
dotnet ef database update --project backend-csharp

# 5. Start the API → http://localhost:5080
dotnet run --project backend-csharp
```

Quick smoke test:

```powershell
Invoke-RestMethod http://localhost:5080/api/health

$body = @{ email = "test@example.com"; password = "Password123!" } | ConvertTo-Json
$auth = Invoke-RestMethod -Method Post -Uri http://localhost:5080/api/auth/register -ContentType application/json -Body $body
$headers = @{ Authorization = "Bearer $($auth.token)" }
Invoke-RestMethod http://localhost:5080/api/auth/me -Headers $headers
```

## Tests

```powershell
dotnet test backend-csharp
```

Tests use `WebApplicationFactory` + SQLite in-memory, so they do not need Docker or a running
PostgreSQL. They cover registration/login/JWT, password hashing, monitor CRUD, per-user isolation,
validation, and the EF model/index.

## Project layout

```
backend-csharp/          .NET 10 Web API
  Controllers/           thin REST controllers (/api/auth, /api/monitors)
  Services/              AuthService, JwtTokenService, MonitorService
  Contracts/             request/response DTOs
  Data/                  DbContext + entities
  DataStructures/        CustomMinHeap, CircularBuffer, DomainTrie (Task 2)
  Migrations/            EF Core migrations (PostgreSQL)
  Tests/                 xUnit tests
frontend/                React app (placeholder until Task 4)
ml-python/               FastAPI ML service (placeholder until Task 7)
docs/                    architecture, API, handoff, design exports, team plan
docker-compose.yml       local PostgreSQL
```
