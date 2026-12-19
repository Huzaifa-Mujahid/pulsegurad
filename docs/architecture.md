# PulseGuard Architecture

PulseGuard is a website uptime monitoring system. Users add URLs; the system checks them on a schedule, records results, opens incidents, sends alerts, shows a live dashboard and publishes optional public status pages.

This document describes the target design. Keep it updated when the code changes.

## 1. System overview

```mermaid
flowchart LR
    U[User browser] -->|HTTPS| FE[React frontend]
    V[Status page visitor] -->|HTTPS| FE
    FE -->|Supabase Auth| SA[Supabase Auth]
    FE -->|REST /api| API[C# .NET API]
    FE <-->|SignalR WebSocket| API
    API --> DB[(Supabase PostgreSQL)]
    API --> ENG[Monitoring engine - BackgroundService]
    ENG --> DB
    ENG -->|HTTP, DNS, ICMP, TLS| T[Monitored websites]
    API -->|internal API key| ML[Python FastAPI service]
    ML --> DB
    API -->|SMTP, webhooks| AL[Email, Discord, Slack]
```

| Part | Folder | Technology | Responsibility |
|---|---|---|---|
| Frontend | `/frontend` | React, Vite, TypeScript, Tailwind | Dashboard, forms, charts, public status page |
| Backend | `/backend-csharp` | .NET 10 Web API, EF Core, SignalR | CRUD, monitoring engine, alerts, plan limits |
| ML service | `/ml-python` | FastAPI, Pandas, NumPy, scikit-learn, Matplotlib | Anomaly detection and PDF/PNG reports |
| Database | Supabase | PostgreSQL | Users, monitors, logs, incidents |
| Docs | `/docs` | Markdown | API, DSA, ML, deployment, viva notes |

## 2. Backend structure

```
/backend-csharp
  /Controllers        REST endpoints (auth, monitors, insights, alerts)
  /Services           Auth, monitors, insights, alert settings/delivery, plan limits
  /Monitoring         BackgroundService, checkers, incident logic, SSRF guard, event publisher
  /DataStructures     CustomMinHeap, CircularBuffer, DomainTrie
  /Hubs               SignalR MonitorHub (/hubs/monitors, per-user groups)
  /Data               DbContext, entities, migrations
  /Tests
```

Controllers stay thin and call services. Only the monitoring engine writes `PingLogs` and `Incidents`.

## 3. Data model

| Table | Main columns |
|---|---|
| Users | Id (= Supabase `sub`), Email, Plan (Free or Pro), CreatedAt |
| Monitors | Id, UserId, Name, Url, IntervalSeconds, Status, IsPublic, Slug, CreatedAt |
| PingLogs | Id, MonitorId, Timestamp, LatencyMs, StatusCode, Success, Error, DnsMs, IcmpReachable, CertificateExpiresAt |
| Incidents | Id, MonitorId, StartedAt, EndedAt, Reason |
| AlertSettings | UserId (PK/FK), EmailEnabled, DiscordWebhookUrl, SlackWebhookUrl, UpdatedAt |

`DnsMs`, `IcmpReachable` and `CertificateExpiresAt` are nullable extra signals added in Task 3
(migration `AddPingCheckDetails`). Task 5 added `AlertSettings` (migration `AddAlertSettings`),
one row per user with cascade delete from `Users`. Task 6 (Supabase migration) removed the local
`Users.PasswordHash` column (and the local email uniqueness index): passwords live only in
Supabase Auth. `PingLogs` has an index on `(MonitorId, Timestamp)` and a 30-day
retention job, because a Pro user with 50 monitors checked every 30 seconds creates about 144,000
rows per day.

## 4. Monitoring engine

1. On startup, load all active monitors and push them into `CustomMinHeap` ordered by `NextCheckTime`.
2. A loop takes the earliest due monitor, runs the check, saves a `PingLog`, adds the result to its `CircularBuffer` and re-inserts the monitor with the next time.
3. Checks run with limited concurrency so slow sites do not stall the schedule.
4. A check combines:
   - `HttpClient` for status code and latency (the main signal)
   - `Dns` for resolution time
   - ICMP `Ping` as an extra signal only; a failed ping alone never means down
   - `SslStream` to read the certificate expiry date
5. After 3 consecutive failures an incident opens and alerts are sent. The first success closes it.
   A slow successful check (`SlowThresholdMs`, default 2000 ms) or 1–2 failures show `Degraded`;
   3 consecutive failures show `Down`; the first success returns to `Operational`/`Degraded` and
   resets the failure streak.
6. Create, update and delete requests update the heap and the trie. Updates queue an immediate
   re-check; an in-flight check for the old URL is discarded.
7. After a restart, buffers and trailing failure streaks are rebuilt from recent `PingLogs` and
   open incidents are restored. Checks run on a bounded concurrency semaphore.
8. SSRF protection re-validates DNS and the resolved IP at socket connection time (including every
   manual redirect hop); blocked ranges include loopback, private, link-local, CGNAT/metadata,
   multicast and reserved/documentation ranges for IPv4, IPv6 and IPv4-mapped IPv6.
9. `PingLogRetentionService` sweeps `PingLogs` older than 30 days (configurable) every hour.

## 5. Custom data structures

| Structure | Used for | Main operations |
|---|---|---|
| `CustomMinHeap` | Scheduling by next check time | Insert O(log n), extract-min O(log n), peek O(1) |
| `CircularBuffer` | Last 50 results per monitor | Add O(1), read recent O(k) |
| `DomainTrie` | Autocomplete search | Insert O(L), prefix search O(L) plus the matches returned |

n is the number of monitors and L is the length of the text. The shared structures must be thread-safe. Details live in `docs/DSA.md`.

## 6. Real-time updates

SignalR groups connections by user. After each check the backend sends the status and latency of that monitor only to its owner. The frontend also handles reconnection and loads the latest values over REST when it connects.

**Current state (Task 5):** `MonitorHub` at `/hubs/monitors` requires a Supabase access token (query `access_token` accepted only on the hub path) and puts every connection into its owner's group `user:{userId:D}`. `MonitoringEngine` publishes one `monitorChecked` event per check (`monitorId`, `status`, `success`, `latencyMs`, `statusCode`, `error`, `checkedAt`) through `IMonitorEventPublisher`; publish failures are swallowed and never affect checks. The React app (`frontend/src/lib/realtime.ts`) applies the event optimistically, debounces a silent reload of `/api/monitors/overview` or `/api/monitors/{id}/detail` to refresh rollups/charts, auto-reconnects with jittered backoff and resyncs on (re)connect, and falls back to the 15s visible-tab polling only while the hub is not live.

## 7. Alerts

When an incident opens or closes, or an anomaly is reported, the alert service sends:

- email through Gmail SMTP with an app password (until a domain is verified for a mail provider)
- Discord and Slack webhooks, accepted only from official hosts

Each event is sent once. A failing alert channel is logged and never stops monitoring.

**Current state (Task 5):** incident open/close is implemented; anomaly alerts wait for Task 7–8.

- **Queue:** `MonitoringEngine` enqueues one open alert when an incident opens and one close alert when the open incident closes into `AlertQueue` (bounded in-memory `Channel`, capacity 1000, drop-if-full). `AlertDispatcher` (`BackgroundService`) drains it and calls `AlertDeliveryService` off the monitoring path, so slow email/webhook calls cannot block checks.
- **Channels:** per-user `AlertSettings` (`GET/PUT /api/alerts/settings`, `POST /api/alerts/test`). Email goes to the account email via `smtp.gmail.com:587` using server config `Gmail__Email` / `Gmail__AppPassword`; if unset, email is skipped and logged. Discord/Slack use the user's saved incoming webhook URLs with an `HttpClient` (10s timeout, no redirects).
- **Official hosts only:** `WebhookUrlValidator` accepts HTTPS default-port URLs on exact hosts `discord.com`/`discordapp.com` (`/api/webhooks/{digits}/{token}` or `/api/v{n}/webhooks/...`) and `hooks.slack.com` (`/services/{token}/{token}/{token}`), rejecting userinfo, queries, fragments, look-alike suffixes and encoded separators; URLs are re-validated before every send.
- **Send once, isolate failures:** each enabled/configured channel is attempted once per alert with no retries; failures are caught and logged per channel. Secrets and webhook URLs are never logged.
- **Alert settings page:** `/alerts` in the React app configures email/webhooks, validates URLs client-side with the same rules, saves via the API and can send a per-channel test.

## 8. ML service

The C# backend calls the FastAPI service for anomaly queries and report requests.

- **Anomaly detection:** clean latency data with Pandas and NumPy, then score it with `IsolationForest`. A minimum amount of data per monitor is required, and results are compared with a z-score baseline in `docs/ML.md`.
- **Reports:** Matplotlib creates weekly uptime and response-time charts as PDF or PNG (Task 8).
- The service is not public. Requests need an internal API key (`X-Internal-Api-Key`); an unset key on the service fails closed with `503`, a missing/wrong key is `401`.
- If it is offline, monitoring and alerts continue; anomaly requests report `available: false` and weekly report requests return a safe `503`.

**Current state (Tasks 7–8, `ml-python/`):** `GET /health` (no key), `POST /anomalies/detect` and
`POST /reports/weekly` (`X-Internal-Api-Key`; unset server key fails closed with `503`). The detector keeps `success = true` latencies, requires at
least 20 successful samples per monitor, fits `IsolationForest` (`n_estimators=100`,
`random_state=42`, `contamination="auto"`) and compares with a population z-score baseline
(default 3σ). z-score outliers are always reported; IsolationForest-only outliers must also reach
`|z| >= 2`. The response carries `baseline` (count/mean/stdDev/median/p95) and each anomaly's
`score`, `zScore`, `flaggedBy` and human-readable `reason`. Every field is camelCase.

The C# backend exposes `GET /api/monitors/{id}/anomalies?hours=24` (user-scoped, foreign monitor →
`404`, `hours` 1–720). `MlAnomalyService` loads the window's `PingLogs` (same SQLite-safe cutoff as
the insights service, capped at the newest 5,000 checks) and `MlAnomalyClient` calls the ML service
with `Ml:ServiceUrl` / `Ml:InternalApiKey` (or raw env `ML_SERVICE_URL` / `ML_INTERNAL_API_KEY`), a
5 second timeout and no retries. Unconfigured, offline, timed-out or invalid responses all return
`200 OK` with `available: false` and a message — a failing ML service never breaks monitoring or
other endpoints. The internal key is never logged. Details, request/response examples and the
algorithm live in `docs/ML.md`.

Weekly reports: `GET /api/reports/weekly?format=pdf|png` (auth required, `format` defaults to
`pdf` and is case-insensitive; invalid values → `400`). `WeeklyReportService` builds a user-scoped
rollup of the trailing 7 UTC days including today (7 daily buckets per monitor, uptime over all
checks with 2 decimals, average response time over successful checks only with 1 decimal; foreign
monitors/logs and checks outside the window are excluded). `MlReportClient` posts the camelCase
rollup to `POST /reports/weekly` on the Python service with the internal key and a longer
`Ml:ReportTimeoutSeconds` (default 20s, max 120s; no retries). The service renders with
Matplotlib: a monochrome summary page (metrics, aggregate daily uptime bars, aggregate daily
response-time line, monitor table) plus one page per monitor in PDF, or the summary page as PNG.
The endpoint streams the file (`application/pdf` / `image/png`, attachment filename
`pulseguard-weekly-report-YYYY-MM-DD.{ext}`); if the ML service is unconfigured, offline, times
out or returns an empty/failed response it answers `503 Service Unavailable` with
`{ "error": "..." }`. Reports are available to any authenticated plan.

The service detects unusual latency. It does not predict crashes.

## 9. Public status pages

Implemented in Task 6:

- **Data:** `Monitors.Slug` (nullable `varchar(128)` + unique index, migration `AddMonitorSlug`).
  Every monitor gets a globally unique URL-safe slug: supplied `slug` is normalized lowercase and
  validated (`a-z`, `0-9`, single hyphens, no leading/trailing hyphen); otherwise it is generated
  from the monitor name (`Zoverex Production API` → `zoverex-production-api`). A collision returns
  `400 { "error": "A monitor with slug '...' already exists." }`.
- **API:** `GET /api/status/{slug}` is unauthenticated and returns `PublicStatusResponse` only when
  the monitor has `isPublic = true`; unknown slugs and private monitors return the same `404`
  (`{ "error": "Status page not found." }`). It exposes the public monitor's name/URL/current
  status, trailing 30-day uptime (all checks) and average latency (successful checks only), 30
  daily buckets, recent incidents (newest first, max 20) and `generatedAt`. It never exposes owner
  emails, webhooks, alert settings or private monitors.
- **Frontend:** public `/status/:slug` page (centered 760px layout, brand header + theme toggle,
  status banner, 30-day uptime bars, incident history, "Powered by PulseGuard" / UTC footer) with
  loading skeleton, 404 and error/retry states; polls every 60 seconds while visible. The monitor
  form accepts an optional custom slug when "Public monitor" is on, and the dashboard monitor
  menu links to the public page when the monitor is public.
- Without a purchased domain the address is `your-app.vercel.app/status/{slug}`.

## 10. Plans and limits

| Plan | Monitors | Minimum interval | Anomaly alerts |
|---|---|---|---|
| Free | 5 | 5 minutes | No |
| Pro | 50 | 30 seconds | Yes |

Limits are enforced in the backend, never only in the UI. Pro is assigned manually until a payment provider is added.

- **Backend (Task 9):** `MonitorService.PlanLimits` resolves `(maxMonitors, minIntervalSeconds)`
  from the stored `User.Plan` (`Free`: 5 monitors / 300s; `Pro`: 50 monitors / 30s). Creating a
  monitor over the cap or setting an interval below the plan minimum returns
  `400 { "error": "..." }`.
- **Frontend (Task 9):** protected `/pricing` page linked from the sidebar (Pricing nav item and
  the plan label in the sidebar footer) shows the current plan and monitor usage
  (`X / max` from `/api/monitors/overview`), side-by-side Free/Pro comparison cards with the
  current plan highlighted, and a plain note that Pro is assigned manually (no checkout or
  invented prices). `MonitorFormModal` is plan-aware: Free exposes 5m/15m/30m/Custom with a 300s
  minimum and default; Pro exposes 30s/1m/5m/Custom with a 30s minimum and default. Server-side
  validation remains authoritative.

## 11. Security

- Supabase Auth is the login (email/password on the frontend). The backend validates the Supabase
  access token on every protected endpoint and on SignalR, then ensures the local `Users` profile
  row exists for the `sub` claim (JIT provisioning, `Plan = Free`).
- Every query is scoped to the logged-in user.
- **SSRF protection:** only `http` and `https`; block loopback, private, link-local and cloud metadata addresses when connecting, including after redirects.
- Rate limiting on login and registration; restricted CORS.
- Secrets come from environment variables and are never committed.
- PostgreSQL and the ML service are not exposed to the internet.

## 12. Deployment

```mermaid
flowchart LR
    B[Browser] --> VE[Vercel - React app]
    B --> RP[Reverse proxy with HTTPS on VPS]
    RP --> API[C# API container]
    API --> DB[(PostgreSQL container)]
    API --> ML[Python container]
```

- The React app is on Vercel. The free Hobby plan is for non-commercial use, so move to a paid plan or the VPS when the product is commercial.
- The API, ML service, PostgreSQL and reverse proxy run with Docker Compose on one VPS.
- A free subdomain and automatic certificates provide HTTPS until a domain is purchased.
- A scheduled backup script dumps the database.

## 13. Known limitations

- One server and one region, so a regional network problem can look like downtime.
- Check intervals are limited by VPS capacity; load-test before promising 30 seconds to many users.
- The anomaly model needs history, so new monitors do not get warnings at first.
- There is no billing until a payment provider is added.
- A restart can delay a few checks while the engine reloads.
