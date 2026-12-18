# PulseGuard — Website Uptime Monitoring

PulseGuard checks websites on a schedule, records latency and status, opens incidents after 3
consecutive failures, sends alerts, and shows a live dashboard plus optional public status pages.

- **Frontend:** React 18 + Vite + TypeScript + Tailwind CSS (`frontend/`) — Task 5 ✅
- **Backend:** C# .NET 10 Web API + EF Core + PostgreSQL + SignalR (`backend-csharp/`) — Tasks 1–5 ✅
- **ML service:** Python FastAPI + Pandas/NumPy/scikit-learn/Matplotlib (`ml-python/`) — Task 7–8
- **Docs:** `docs/architecture.md`, `docs/API.md`, `docs/HANDOFF.md`, `docs/DSA.md`, `docs/design/`

## Current status

Tasks 1–5 are complete: repo setup, PostgreSQL schema + migrations, JWT auth (register/login/me),
per-user monitor CRUD, the custom data structures (`CustomMinHeap`, `CircularBuffer`,
`DomainTrie`), the monitoring engine (heap-scheduled checks, SSRF-safe HTTP/DNS/ICMP/TLS probes,
incidents after 3 failures, 30-day log retention), the React frontend (register, login, dashboard
with status dots/latency bars/uptime, add/edit/delete monitor, monitor detail with latency chart,
check logs and incidents, loading/empty/error states, dark/light themes, mobile layout, backed by
`/api/monitors/overview` and `/api/monitors/{id}/detail` + CORS), and Task 5: SignalR live updates
on `/hubs/monitors` (`monitorChecked` per check, per-user groups, reconnection + resync, polling
fallback), incident open/close alerts through Gmail SMTP + Discord/Slack webhooks (send-once,
non-blocking, official webhook hosts only) and the `/alerts` settings page with per-channel test
button. See `docs/HANDOFF.md`, `docs/API.md`, `docs/DSA.md`, and `docs/architecture.md`.

Alert env vars (optional; blank = email alerts skipped): `Gmail__Email`, `Gmail__AppPassword`.
Discord/Slack webhook URLs are configured per user in the app, not env vars. Never commit `.env`,
app passwords or real webhook URLs.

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

SignalR live updates connect to `${VITE_API_URL}/hubs/monitors`; alert settings (email + Discord/Slack
webhooks) are managed per user at `/alerts`. Optional server env vars for incident emails:
`Gmail__Email` and `Gmail__AppPassword` (Gmail app password, not your normal password); leave blank
to skip email alerts. Webhook URLs are saved per user in the app, never in env files.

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
dotnet test backend-csharp      # → 218 passed, 0 failed

# Frontend typecheck + production build
cd frontend
npm run build                   # tsc --noEmit && vite build
```

Tests use `WebApplicationFactory` + SQLite in-memory for the API (monitoring disabled there), plus
monitoring-engine tests with a scripted checker and a temporary SQLite database. They cover
registration/login/JWT, password hashing, monitor CRUD, per-user isolation, validation, the EF
model/index, custom data structures, incidents, SSRF blocking, concurrency limiting, log retention,
the dashboard/detail rollups, query validation, 401/404 behaviour, CORS preflight, webhook host
validation, alert settings/test/delivery (send-once, per-channel failure isolation, non-blocking
queue) and SignalR hub auth/group isolation/reconnect over long polling. They do not need Docker or
a running PostgreSQL (and do not call real websites, SMTP or webhooks).

## Project layout

```
backend-csharp/          .NET 10 Web API
  Controllers/           thin REST controllers (/api/auth, /api/monitors, /api/alerts)
  Services/              AuthService, JwtTokenService, MonitorService, MonitorInsightsService, AlertSettingsService, AlertDeliveryService, AlertQueue/AlertDispatcher, WebhookUrlValidator
  Contracts/             request/response DTOs + realtime event contract
  Monitoring/            MonitoringEngine, WebsiteChecker, SsrfGuard, log retention, MonitorEventPublisher
  Hubs/                  MonitorHub (/hubs/monitors, per-user SignalR groups)
  Data/                  DbContext + entities (Users, Monitors, PingLogs, Incidents, AlertSettings)
  DataStructures/        CustomMinHeap, CircularBuffer, DomainTrie (Task 2)
  Migrations/            EF Core migrations (PostgreSQL)
  Tests/                 xUnit tests (+ Tests/Monitoring, Tests/Alerts, RealtimeTests for Task 5)
frontend/                React + Vite + TypeScript + Tailwind app
  src/pages/             Login, Register, Dashboard, MonitorDetail, AlertSettings, NotFound
  src/components/        layout, modals, latency chart, icons, shared UI
  src/lib/               API client, SignalR realtime hook, webhook validation, auth context, theme, formatting helpers
ml-python/               FastAPI ML service (placeholder until Task 7–8)
docs/                    architecture, API, handoff, DSA, design exports, team plan
docker-compose.yml       local PostgreSQL
```
