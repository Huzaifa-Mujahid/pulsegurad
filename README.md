# PulseGuard — Website Uptime Monitoring

PulseGuard checks websites on a schedule, records latency and status, opens incidents after 3
consecutive failures, sends alerts, and shows a live dashboard plus optional public status pages.

- **Frontend:** React 18 + Vite + TypeScript + Tailwind CSS (`frontend/`) — Tasks 4–6, 9 UI ✅
- **Backend:** C# .NET 10 Web API + EF Core + Supabase PostgreSQL + SignalR (`backend-csharp/`) — Tasks 1–3, 5–9 ✅
- **ML service:** Python FastAPI + Pandas/NumPy/scikit-learn/Matplotlib (`ml-python/`) — Tasks 7–8 ✅
- **Docs:** `docs/architecture.md`, `docs/API.md`, `docs/HANDOFF.md`, `docs/DSA.md`, `docs/ML.md`, `docs/design/`

## Current status

Tasks 1–5 are complete (plus the Supabase requirement change): Supabase hosted PostgreSQL for the
database and Supabase Auth (email/password on the frontend) for sign-in; local register/login/password
storage was removed. Per-user monitor CRUD, the custom data structures (`CustomMinHeap`,
`CircularBuffer`, `DomainTrie`), the monitoring engine (heap-scheduled checks, SSRF-safe HTTP/DNS/ICMP/TLS
probes, incidents after 3 failures, 30-day log retention), the React frontend (login/register via
Supabase, dashboard with status dots/latency bars/uptime, add/edit/delete monitor, monitor detail with
latency chart, check logs and incidents, loading/empty/error states, dark/light themes, mobile layout,
backed by `/api/monitors/overview` and `/api/monitors/{id}/detail` + CORS), and Task 5: SignalR live
updates on `/hubs/monitors` (`monitorChecked` per check, per-user groups, reconnection + resync,
polling fallback), incident open/close alerts through Gmail SMTP + Discord/Slack webhooks (send-once,
non-blocking, official webhook hosts only) and the `/alerts` settings page with per-channel test
button.

Task 6: monitor `slug` (globally unique, auto-generated URL-safe from the name, migration
`AddMonitorSlug`) and user-scoped prefix search (`GET /api/monitors/search?q=...`) via
`DomainTrie`; unauthenticated `GET /api/status/{slug}` public status page endpoint (public
monitors only, `404` otherwise, trailing 30-day uptime/latency, 30 daily buckets and recent
incidents, no emails/webhooks/private monitors); frontend public `/status/:slug` page
(status banner, 30-day uptime bars, incident history, loading/404/error states, theme toggle),
debounced server-backed search on the dashboard with local fallback, optional custom status slug
in the monitor form and a "View status page" menu link for public monitors. Task 9 backend: plan
limits enforced (`Free` 5 monitors / 300s min interval; `Pro` 50 / 30s). Task 7: Python FastAPI ML service
(`ml-python/`) with `IsolationForest` + z-score latency anomaly detection behind an internal API
key, called by `GET /api/monitors/{id}/anomalies?hours=24`; when the service is unconfigured or
offline the endpoint returns `available: false` and monitoring keeps working. Task 8: weekly
uptime and response-time reports rendered by the same Python service (Matplotlib → PDF/PNG) via
`GET /api/reports/weekly?format=pdf|png` (user-scoped, trailing 7 UTC days including today,
`503 { "error": "..." }` when the ML service is unavailable). See `docs/HANDOFF.md`,
`docs/API.md`, `docs/DSA.md`, `docs/ML.md`, and `docs/architecture.md`.

Alert env vars (optional; blank = email alerts skipped): `Gmail__Email`, `Gmail__AppPassword`.
Discord/Slack webhook URLs are configured per user in the app, not env vars. Never commit `.env`,
app passwords or real webhook URLs.

Plan limits are enforced: Free = max 5 monitors / minimum interval 300 seconds; Pro = max 50
monitors / minimum interval 30 seconds. The protected `/pricing` page (sidebar → Pricing) shows
the current plan, monitor usage and a Free/Pro comparison; Pro is assigned manually for now (no
checkout or payment flow). The monitor form's interval choices follow the user's plan (Free
minimum 5 minutes, Pro minimum 30 seconds) while the API remains authoritative.

## Prerequisites

- **.NET 10 SDK** (the API targets `net10.0`)
- **Supabase project** (hosted PostgreSQL + Auth; no local Docker needed)
- **Node.js 20+ and npm** (frontend)
- Python 3.11+ (ML service, Task 7+)

## Run locally

```powershell
# 1. Environment file (never commit .env)
Copy-Item .env.example .env
# edit .env → set ConnectionStrings__Default and Supabase__Url (Supabase project values)

# 2. Load .env into this shell
Get-Content .env | ForEach-Object {
  if ($_ -match '^\s*([^#][^=]*)=(.*)$') { Set-Item "Env:$($Matches[1].Trim())" $Matches[2].Trim() }
}

# 3. Apply database migrations (uses the Supabase PostgreSQL)
dotnet tool restore
dotnet ef database update --project backend-csharp

# 4. Start the API → http://localhost:5080
dotnet run --project backend-csharp
```

Frontend sign-in uses the Supabase project (email/password). In `frontend/.env`, set
`VITE_SUPABASE_URL` and `VITE_SUPABASE_ANON_KEY` (or `VITE_SUPABASE_PUBLISHABLE_KEY`).

### Frontend (new terminal)

```powershell
cd frontend
Copy-Item .env.example .env    # optional: VITE_API_URL defaults to http://localhost:5080; add VITE_SUPABASE_URL and VITE_SUPABASE_ANON_KEY for Supabase sign-in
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

### ML service (new terminal, optional)

```powershell
cd ml-python
python -m pip install -r requirements.txt
$env:ML_INTERNAL_API_KEY = "change-me-internal-key"   # same value in the API process
python -m uvicorn app.main:app --host 127.0.0.1 --port 8000
```

The API finds it via `ML_SERVICE_URL` (e.g. `http://localhost:8000`, as in `.env.example`) and the
shared `ML_INTERNAL_API_KEY` (or `Ml__ServiceUrl` / `Ml__InternalApiKey`). Leave the key blank to
disable the ML features; `GET /api/monitors/{id}/anomalies` then returns `available: false`,
`GET /api/reports/weekly` returns `503` and nothing else changes. Optional timeouts:
`Ml__TimeoutSeconds` (default 5s for anomalies) and `Ml__ReportTimeoutSeconds` (default 20s for
reports). The ML service is internal-only — never expose it publicly. See `docs/ML.md`.

Quick smoke test (use a Supabase access token as the Bearer token; the frontend signs in via Supabase):

```powershell
Invoke-RestMethod http://localhost:5080/api/health

$headers = @{ Authorization = "Bearer <supabase-access-token>" }
Invoke-RestMethod http://localhost:5080/api/auth/me -Headers $headers
Invoke-RestMethod http://localhost:5080/api/monitors/overview -Headers $headers
```

## Tests

```powershell
dotnet test backend-csharp      # → 258 passed, 0 failed

# ML service tests (Tasks 7-8)
cd ml-python
python -m pytest -q             # → 16 passed

# Frontend typecheck + production build
cd frontend
npm run build                   # tsc --noEmit && vite build
```

Tests use `WebApplicationFactory` + SQLite in-memory for the API (monitoring disabled there), plus
monitoring-engine tests with a scripted checker and a temporary SQLite database. They cover Supabase
token validation (legacy HS256 test override and asymmetric JWKS ES256 tests), monitor CRUD,
per-user isolation, validation, the EF model/migrations (no local password column), custom data
structures, incidents, SSRF blocking, concurrency limiting, log retention, the dashboard/detail
rollups, query validation, 401/404 behaviour, CORS preflight, webhook host
validation, alert settings/test/delivery (send-once, per-channel failure isolation, non-blocking
queue), SignalR hub auth/group isolation/reconnect, Task 7 anomaly detection (fake ML client
mapping, unavailable/failing fallback `available: false`, HTTP client auth header and camelCase
JSON, plus Python pytest coverage of the detector), Task 8 weekly reports (user-scoped 7-day
rollup, foreign/old log exclusion, PDF/PNG downloads, `400` / `503` handling, report HTTP client
request/header/binary parsing, plus Python pytest coverage of PDF/PNG rendering) and Task 6
public status pages/search (unauthenticated public endpoint payload/30-day rollups, private and
unknown slugs `404`, no email/private data leakage, slug generation/normalization/collision,
prefix search user isolation). They do not need
Docker or a running Supabase project (and do not call real websites, SMTP, webhooks or the ML
service).

## Project layout

```
backend-csharp/          .NET 10 Web API
  Controllers/           thin REST controllers (/api/auth, /api/monitors, /api/status, /api/alerts, /api/reports)
  Services/              UserService, MonitorService, MonitorInsightsService, AlertSettingsService, AlertDeliveryService, AlertQueue/AlertDispatcher, WebhookUrlValidator, MlAnomalyClient/Service, MlReportClient/WeeklyReportService, Supabase auth/JWKS services
  Contracts/             request/response DTOs + realtime event contract
  Monitoring/            MonitoringEngine, WebsiteChecker, SsrfGuard, log retention, MonitorEventPublisher
  Hubs/                  MonitorHub (/hubs/monitors, per-user SignalR groups)
  Data/                  DbContext + entities (Users, Monitors, PingLogs, Incidents, AlertSettings)
  DataStructures/        CustomMinHeap, CircularBuffer, DomainTrie (Task 2)
  Migrations/            EF Core migrations (PostgreSQL)
  Tests/                 xUnit tests (+ Tests/Monitoring, Tests/Alerts, RealtimeTests for Task 5)
frontend/                React + Vite + TypeScript + Tailwind app
  src/pages/             Login, Register, Dashboard, MonitorDetail, AlertSettings, Pricing, PublicStatus, NotFound
  src/components/        layout, modals, latency chart, icons, shared UI
  src/lib/               API client, SignalR realtime hook, webhook validation, auth context, theme, formatting helpers
ml-python/               FastAPI ML service: anomaly detection (Task 7) + reports (Task 8)
docs/                    architecture, API, handoff, DSA, ML, design exports, team plan
docker-compose.yml       optional local PostgreSQL (or use the Supabase project instead)
```
