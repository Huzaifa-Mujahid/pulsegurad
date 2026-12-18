# PulseGuard — Website Uptime Monitoring

PulseGuard checks websites on a schedule, records latency and status, opens incidents after 3
consecutive failures, sends alerts, and shows a live dashboard plus optional public status pages.

- **Frontend:** React 18 + Vite + TypeScript + Tailwind CSS (`frontend/`) — Task 4 ✅
- **Backend:** C# .NET 10 Web API + EF Core + PostgreSQL + SignalR (`backend-csharp/`)
- **ML service:** Python FastAPI + Pandas/NumPy/scikit-learn/Matplotlib (`ml-python/`) — Task 7–8
- **Docs:** `docs/architecture.md`, `docs/API.md`, `docs/HANDOFF.md`, `docs/DSA.md`, `docs/design/`

## Current status

Tasks 1–4 are complete: repo setup, PostgreSQL schema + migrations, JWT auth (register/login/me),
per-user monitor CRUD, the custom data structures (`CustomMinHeap`, `CircularBuffer`,
`DomainTrie`), the monitoring engine (heap-scheduled checks, SSRF-safe HTTP/DNS/ICMP/TLS probes,
incidents after 3 failures, 30-day log retention), and the React frontend (register, login,
dashboard with status dots/latency bars/uptime, add/edit/delete monitor, monitor detail with
latency chart, check logs and incidents, loading/empty/error states, dark/light themes, mobile
layout) backed by two new read endpoints (`/api/monitors/overview`, `/api/monitors/{id}/detail`)
and CORS. See `docs/HANDOFF.md`, `docs/API.md`, `docs/DSA.md`, and `docs/architecture.md`.

## Prerequisites

- **.NET 10 SDK** (the API targets `net10.0`)
- **Docker Desktop** (for local PostgreSQL)
- **Node.js 20+ and npm** (frontend, Task 4)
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

### Frontend (new terminal)

```powershell
cd frontend
Copy-Item .env.example .env    # optional: VITE_API_URL defaults to http://localhost:5080
npm install
npm run dev                    # → http://localhost:5173
```

`npm run build` runs `tsc --noEmit && vite build` (output in `frontend/dist/`); `npm run preview`
serves the production build on `http://localhost:4173`. Both origins are allowed by the backend
CORS policy (`Cors:AllowedOrigins` in `backend-csharp/appsettings.json`, overridable with
`Cors__AllowedOrigins__0`, etc. — see `.env.example`). See `frontend/README.md` for the UI details.

Quick smoke test:

```powershell
Invoke-RestMethod http://localhost:5080/api/health

$body = @{ email = "test@example.com"; password = "Password123!" } | ConvertTo-Json
$auth = Invoke-RestMethod -Method Post -Uri http://localhost:5080/api/auth/register -ContentType application/json -Body $body
$headers = @{ Authorization = "Bearer $($auth.token)" }
Invoke-RestMethod http://localhost:5080/api/auth/me -Headers $headers
Invoke-RestMethod http://localhost:5080/api/monitors/overview -Headers $headers
```

## Tests

```powershell
dotnet test backend-csharp

# Frontend typecheck + production build
cd frontend
npm run build
```

Tests use `WebApplicationFactory` + SQLite in-memory for the API (monitoring disabled there), plus
monitoring-engine tests with a scripted checker and a temporary SQLite database. They cover
registration/login/JWT, password hashing, monitor CRUD, per-user isolation, validation, the EF
model/index, custom data structures, incidents, SSRF blocking, concurrency limiting, log retention,
the dashboard/detail rollups, query validation, 401/404 behaviour and CORS preflight. They do not
need Docker or a running PostgreSQL (and do not call real websites).

## Project layout

```
backend-csharp/          .NET 10 Web API
  Controllers/           thin REST controllers (/api/auth, /api/monitors, /api/monitors/overview, /api/monitors/{id}/detail)
  Services/              AuthService, JwtTokenService, MonitorService, MonitorInsightsService
  Contracts/             request/response DTOs
  Monitoring/            MonitoringEngine, WebsiteChecker, SsrfGuard, log retention (Task 3)
  Data/                  DbContext + entities
  DataStructures/        CustomMinHeap, CircularBuffer, DomainTrie (Task 2)
  Migrations/            EF Core migrations (PostgreSQL)
  Tests/                 xUnit tests (+ Tests/Monitoring for Task 3)
frontend/                React + Vite + TypeScript + Tailwind app (Task 4)
  src/pages/             Login, Register, Dashboard, MonitorDetail, NotFound
  src/components/        layout, modals, latency chart, icons, shared UI
  src/lib/               API client, auth context, theme, formatting helpers
ml-python/               FastAPI ML service (placeholder until Task 7–8)
docs/                    architecture, API, handoff, DSA, design exports, team plan
docker-compose.yml       local PostgreSQL
```
