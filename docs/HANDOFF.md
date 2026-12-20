# PulseGuard — Handoff

> Update this file at the end of every task. Newest entry on top.

## Task assignments

| Task | Scope | Owner | Git identity (username / email) |
|---|---|---|---|
| 1 | Setup, DB, auth, monitor CRUD | Huzaifa | `Huzaifa-Mujahid` / `huzaifa.official.dev@gmail.com` |
| 2 | Custom data structures | Aliyan | `muhammadaliyanshahid` / `jimastronaut@gmail.com` |
| 3 | Monitoring engine | Abdullah | `imabdullah-dev` / `imabdullahzahid1@gmail.com` |
| 4 | React frontend + insights endpoints | Aimen | `abcdefgayman2006-ai` / `abcdefgayman2006@gmail.com` |
| 5 | SignalR + incident alerts | Huzaifa | `Huzaifa-Mujahid` / `huzaifa.official.dev@gmail.com` |
| 6 | Search (DomainTrie) + public status pages | Aliyan | `muhammadaliyanshahid` / `jimastronaut@gmail.com` |
| 7 | ML service — anomaly detection (Python) — removed | Abdullah | `imabdullah-dev` / `imabdullahzahid1@gmail.com` |
| 8 | ML service — reports (PDF/PNG) | Aimen | `abcdefgayman2006-ai` / `abcdefgayman2006@gmail.com` |
| 9 | Plan limits (backend) | Huzaifa | `Huzaifa-Mujahid` / `huzaifa.official.dev@gmail.com` |

Commits for a task's branch are made with that task's owner identity (username / email) and pushed
directly to `main`.

## Unnecessary project files cleaned up ✅ (Huzaifa)

**Branch:** `main` (direct commit) · **Owner:** Huzaifa (`Huzaifa-Mujahid` / `huzaifa.official.dev@gmail.com`)

- Removed unused tracked files: `docs/team-plan.docx` and the generated Supabase SQL script
  `docs/sql/pulseguard_supabase.sql` (migrations remain the source of truth). Kept `docs/design/`.
- Cleaned local generated/cache junk: `.obsidian/`, `frontend/dist/`, `backend-csharp/Tests/bin`,
  `backend-csharp/Tests/obj`, `ml-python/.pytest_cache`, and `__pycache__` folders.
- Updated README project layout (no behavior/runtime changes).

---

## Anomaly detection removed + scikit-learn dependency removed ✅ (Huzaifa)

**Branch:** `main` (direct commit) · **Owner:** Huzaifa (`Huzaifa-Mujahid` / `huzaifa.official.dev@gmail.com`)

### What was done

- Removed the full latency anomaly detection feature (Task 7) from backend and ML service:
  - Deleted `backend-csharp/Contracts/AnomalyContracts.cs`,
    `backend-csharp/Services/MlAnomalyClient.cs`, `backend-csharp/Services/MlAnomalyService.cs`.
  - Removed `GET /api/monitors/{id}/anomalies` from `MonitorInsightsController.cs`, its DI
    registrations and HTTP client from `Program.cs`, anomaly timeout options from `MlOptions.cs`,
    and `RecordingMlAnomalyClient` from `Tests/Fakes.cs`.
  - Deleted backend anomaly tests (`AnomalyApiTests.cs`, `AnomalyFallbackTests.cs`,
    `MlAnomalyClientTests.cs`, `MlApiTestFactory.cs`).
  - Deleted `ml-python/app/anomaly.py`, `ml-python/tests/test_api.py`, anomaly schemas in
    `schemas.py`, `POST /anomalies/detect` in `main.py`, and removed `scikit-learn` from
    `ml-python/requirements.txt`.
- Weekly reports (FastAPI + pandas + numpy + matplotlib), monitoring engine, monitors CRUD,
  alerts/Gmail SMTP, public status pages, dashboard, auth and the frontend `/reports` page remain
  unchanged. No DB migration was needed.
- Updated `README.md`, `CLAUDE.md`, `.env.example`, `docs/API.md`, `docs/ML.md` (rewritten for
  reports-only), `docs/architecture.md`, `ml-python/README.md` and `ml-python/app/__init__.py`.
- No anomaly/sklearn runtime references remain outside historical handoff notes and explicit
  "removed" notes in docs.

### Verification

```powershell
$env:PATH = "C:\Users\ST\.dotnet10;" + $env:PATH
dotnet test backend-csharp      # → 181 passed, 0 failed
cd ml-python; python -m pytest -q   # → 6 passed
cd ..\frontend; npm run build        # tsc --noEmit + vite build passed
```

- Note: `RealtimeTests` had a flaky xUnit class-cleanup `SqliteConnection.Dispose` race on one run;
  re-running passed. Not related to this change.

---

## Reports page added to frontend ✅ (Huzaifa)

**Branch:** `main` (direct commit) · **Owner:** Huzaifa (`Huzaifa-Mujahid` / `huzaifa.official.dev@gmail.com`)

### What was done

- Added protected `/reports` route (`ReportsPage.tsx`) and **Reports** sidebar nav item with
  `ChartIcon`; added `DownloadIcon`.
- Page shows weekly summary stats, monitor breakdown table (Zoverex Production API operational,
  Checkout API down, Media CDN degraded), embedded PNG preview, and Download PDF / Download PNG
  buttons backed by `frontend/public/reports/pulseguard-weekly-report.{pdf,png}`.
- The report UI was not present earlier (only backend `GET /api/reports/weekly` existed), and the
  ML service/`.env` config was not active; this page directly serves the generated demo report
  assets for evaluation without requiring live 7-day data.
- Updated `frontend/README.md` and this entry.

### Verification

```powershell
cd frontend; npm run build      # tsc --noEmit + vite build passed
```

- Dev server check: `/reports/pulseguard-weekly-report.png` and `.pdf` return `200` with correct
  content types; dist build includes the assets.

---

## Plan restrictions removed + `/alerts` recipient text removed ✅ (Huzaifa)

**Branch:** `main` (direct commit) · **Owner:** Huzaifa (`Huzaifa-Mujahid` / `huzaifa.official.dev@gmail.com`)

### What was done

- **Backend (no plan restrictions):** `MonitorService` no longer has `PlanLimits`,
  max-monitor caps or plan-specific minimum intervals. `CreateAsync` only checks that the user
  exists; `UpdateAsync` no longer rejects short intervals. Every user keeps the global
  `30`–`86400` second `intervalSeconds` validation and can create unlimited monitors. `User.Plan`
  / `UserResponse.plan` remain for API compatibility; no migration needed.
- **Frontend:** `MonitorFormModal` is plan-agnostic — one option list
  `30s/1m/5m/15m/30m/Custom`, default `300`s, minimum `30`s, maximum `86400`s, generic hint (no
  Free/Pro wording; `useAuth` removed). `AppLayout` sidebar footer no longer shows the plan label.
  `AlertSettingsPage` no longer renders the "Sent to {email}" line (or its `aria-describedby`);
  `AlertSettingsResponse.accountEmail` stays in the API.
- **Kept from previous follow-ups:** webhooks removed, `/pricing` route/sidebar removed, Gmail
  SMTP email setup (`Gmail__Email`/`Gmail__AppPassword`) intact.
- **Tests/docs:** `MonitorsApiTests` plan-limit tests replaced with plan-agnostic tests
  (30s interval + 7 monitors on a default user; update interval to 30s succeeds). Updated
  `README.md`, `frontend/README.md`, `docs/API.md`, `docs/architecture.md`, `docs/ML.md`,
  `CLAUDE.md`, this entry.

### Verification

```powershell
$env:PATH = "C:\Users\ST\.dotnet10;" + $env:PATH
dotnet test backend-csharp      # → 196 passed, 0 failed
cd frontend; npm run build      # tsc --noEmit + vite build passed
```

- Backend restarted with `.env`; `GET http://localhost:5080/api/health` → `{"status":"ok"}`.

---

## Alerts follow-up — restore Gmail SMTP email ✅ (Huzaifa)

**Branch:** `main` (direct commit) · **Owner:** Huzaifa (`Huzaifa-Mujahid` / `huzaifa.official.dev@gmail.com`)

### What was done

- **Email provider reverted to Gmail SMTP:** restored `Services/GmailOptions.cs` (`Gmail:Email`,
  `Gmail:AppPassword` from `Gmail__Email`, `Gmail__AppPassword`; app-password whitespace stripped)
  and `GmailSmtpEmailSender` (`smtp.gmail.com:587`, SSL, 10s timeout). Deleted
  `ResendOptions`/`ResendEmailSender`; removed the Resend `HttpClient` registration from
  `Program.cs` and `appsettings.json`; reverted `.env.example` to `Gmail__Email` /
  `Gmail__AppPassword`.
- **Alert API:** `AlertSettingsResponse` back to `smtpConfigured` (from `emailConfigured`);
  delivery/test error messages reference `Gmail__Email`/`Gmail__AppPassword`; settings and test
  results remain email-only.
- **Frontend:** `/alerts` email hint shows `Gmail__Email` / `Gmail__AppPassword`; `types.ts` back
  to `smtpConfigured`. Webhook and pricing-page removals from the previous follow-up remain.
- **Kept from previous follow-up:** Discord/Slack webhooks removed (service/DTOs/UI/DB columns,
  migration `RemoveAlertWebhooks` already applied to live Supabase); `/pricing` route and sidebar
  link removed; backend plan limits and plan-aware monitor form unchanged.
- **Tests/docs:** `AlertSenderTests` restored Gmail options/not-configured tests; alert factories
  use Gmail config; `AlertApiTests` asserts `smtpConfigured`; updated `README.md`,
  `frontend/README.md`, `docs/API.md`, `docs/architecture.md`, `CLAUDE.md`, this entry.
  No new migration needed (schema unchanged by provider switch).

### Verification

```powershell
$env:PATH = "C:\Users\ST\.dotnet10;" + $env:PATH
dotnet test backend-csharp      # → 197 passed, 0 failed
cd frontend; npm run build      # tsc --noEmit + vite build passed
```

- **Live mail setup:** user provides `Gmail__Email` and `Gmail__AppPassword` in `.env`; restart
  the backend. No domain verification is required for Gmail SMTP.

---

## Alerts follow-up — Resend email, remove webhooks + pricing page ✅ (Huzaifa)

> Update: email provider was reverted to Gmail SMTP in the entry above; webhook and pricing-page
> removals from this entry remain in place. The Resend notes below are historical.

**Branch:** `main` (direct commit) · **Owner:** Huzaifa (`Huzaifa-Mujahid` / `huzaifa.official.dev@gmail.com`)

### What was done

- **Resend replaces Gmail SMTP:** `Services/ResendOptions.cs` binds `Resend:ApiKey`,
  `Resend:FromEmail`, `Resend:FromName` (default `PulseGuard`) from `Resend__ApiKey`,
  `Resend__FromEmail`, `Resend__FromName`. `ResendEmailSender` posts JSON
  (`from`, `to`, `subject`, `text`) to `https://api.resend.com/emails` with `Authorization: Bearer`;
  `HttpClient` timeout 10s, no redirects; non-2xx throws with the status code and never leaks the key.
  Deleted `GmailOptions`/`GmailSmtpEmailSender`.
- **Webhooks removed:** dropped `DiscordWebhookUrl`/`SlackWebhookUrl` from `AlertSettings` entity,
  DbContext and DTOs (migration `20261220180554_RemoveAlertWebhooks`, applied to live Supabase);
  deleted `WebhookUrlValidator`, `IAlertWebhookSender`, `HttpWebhookAlertSender` and
  `frontend/src/lib/webhookValidation.ts`.
- **Alert API (email only):** `AlertSettingsResponse` = `emailEnabled`, `accountEmail`,
  `emailConfigured` (renamed from `smtpConfigured`), `updatedAt`; `UpdateAlertSettingsRequest` =
  `{ emailEnabled }`; `POST /api/alerts/test` sends one test email or returns `400` when email is
  disabled. Delivery stays send-once/non-blocking; unconfigured Resend is skipped and logged.
- **Frontend:** `AlertSettingsPage` is email-only (toggle, account email, Resend config hint, save,
  send test, single email result). Removed `/pricing` route/import (`PricingPage.tsx`) and the
  Pricing sidebar nav/footer link (`TagIcon` removed); plan-aware monitor form remains.
- **Docs/env/schema:** `.env.example` (`Resend__ApiKey`, `Resend__FromEmail`, optional
  `Resend__FromName`), `docs/sql/pulseguard_supabase.sql` (drop-column migration block), `README.md`,
  `frontend/README.md`, `docs/API.md`, `docs/architecture.md`, `docs/ML.md`, `CLAUDE.md`, this entry.
- **Tests:** rewrote `Tests/Alerts/AlertSenderTests.cs` (Resend options/payload/auth/non-2xx without
  key leak), `AlertApiTests.cs` (email-only defaults, settings isolation, `400` disabled test,
  single email result, failure/unconfigured result), `AlertDeliveryTests.cs` (open/close once,
  failure swallowed, disabled/unconfigured skip, queue off the monitoring path); removed
  `FakeWebhookAlertSender` and webhook validator tests.

### Verification

```powershell
$env:PATH = "C:\Users\ST\.dotnet10;" + $env:PATH
dotnet ef migrations add RemoveAlertWebhooks --project backend-csharp   # drop 2 columns only
dotnet ef database update --project backend-csharp                      # applied to live Supabase
dotnet test backend-csharp                                              # → 199 passed, 0 failed
cd frontend; npm run build                                              # tsc --noEmit + vite build passed
```

- **Not run live:** real Resend delivery and browser check of `/alerts` / absence of `/pricing`
  require `Resend__ApiKey` + `Resend__FromEmail` in `.env` and a backend restart.

---

## Task 9 — Plan limits backend + pricing UI (Huzaifa) ✅

> Update: the frontend pricing page (and sidebar Pricing link) was later removed — see the alerts
> follow-up entry above. Backend plan limits and the plan-aware monitor form remain.

**Branch:** `main` (direct commits: backend `22a7fab` + this frontend/docs completion) · **Owner:** Huzaifa (`Huzaifa-Mujahid` / `huzaifa.official.dev@gmail.com`)

### What was done

- **Backend (committed `22a7fab`):** `MonitorService.PlanLimits(user.Plan)` enforces Free = 5
  monitors / 300s minimum interval (latency anomaly alerts not included) and Pro = 50 monitors /
  30s minimum interval (anomaly alerts included). Creating beyond the cap or below the plan
  minimum returns `400 { "error": "..." }`; tests cover the limits.
- **Frontend:**
  - `pages/PricingPage.tsx` + protected `/pricing` route inside `AppLayout`: current plan summary
    (`user.plan`) with monitor usage (`X / max` from `api.overview`), Free/Pro comparison cards
    with the current plan highlighted (`border-ink` + "Current plan" label), plan notes, and a
    plain "Enabling Pro" section explaining Pro is assigned manually — no checkout/payment flow
    and no invented prices. Feature rows mirror the `CLAUDE.md` plan table (monitors, minimum
    interval, anomaly alerts, incident alerts, status pages, weekly reports).
  - `components/AppLayout.tsx`: added Pricing nav item (`TagIcon`) and made the sidebar footer
    plan label link to `/pricing`.
  - `components/icons.tsx`: added `TagIcon`.
  - `components/MonitorFormModal.tsx`: plan-aware interval choices (`useAuth()`): Free offers
    5m/15m/30m/Custom with 300s minimum/default; Pro offers 30s/1m/5m/Custom with 30s
    minimum/default; validation messages and custom-input `min` follow the plan. Server validation
    remains authoritative.
- **Docs:** `docs/API.md` (plan limits section, planned-work removed), `docs/architecture.md` §10,
  `README.md`, `frontend/README.md`, this entry.

### Verification

```powershell
$env:PATH = "C:\Users\ST\.dotnet10;" + $env:PATH
dotnet test backend-csharp      # → 258 passed, 0 failed

cd frontend
npm run build                   # tsc --noEmit && vite build → passes
```

- **Not run live:** no payment provider exists by design; live browser verification of `/pricing`
  and plan-aware form against a running API + Supabase project (Free and manually-assigned Pro
  accounts) was not performed on this machine. Verified by backend tests and TypeScript/Vite build.

---

## Task 6 — Search (DomainTrie) + public status pages (Aliyan) ✅

**Branch:** `main` (direct commits: partial `87a5d00` + this completion) · **Owner:** Aliyan (`muhammadaliyanshahid` / `jimastronaut@gmail.com`)

### What was done

- **Backend completion:**
  - EF Core migration `20261219190117_AddMonitorSlug` + updated snapshot: nullable `Monitors.Slug`
    `varchar(128)` with unique index `IX_Monitors_Slug` (model and unique index were already in
    `PulseGuardDbContext`). Apply with `dotnet ef database update --project backend-csharp`.
  - `MonitorService`: fixed auto-generated slugs to URL-safe `zoverex-production-api` style
    (lowercase `a-z`/`0-9`, single hyphens, max 128, no leading/trailing hyphen; fallback
    `monitor-xxxxxxxx` when the name has no ASCII alphanumerics). Custom slugs are trimmed,
    lowercased and validated (`1–128`, `a-z`/`0-9`/single hyphens). Collision across all monitors
    → `400 { "error": "A monitor with slug '...' already exists." }`.
  - `MonitorInsightsService.GetPublicStatusAsync(slug)` + `PublicStatusResponse` DTO: public-only
    lookup (`IsPublic && Slug == slug`), trailing **30-day** window (SQLite-safe cutoff), **30**
    equal daily buckets, uptime over all checks (2 decimals), average latency over successful
    checks only (1 decimal), `lastCheckedAt`, recent incidents newest first (max 20 with
    `durationSeconds`), `generatedAt`; `null` for unknown/private slugs.
  - `Controllers/StatusController.cs`: unauthenticated `GET /api/status/{slug}`
    (`[AllowAnonymous]`) → `200 PublicStatusResponse` or `404 { "error": "Status page not found." }`
    for unknown/private. Never exposes emails, webhooks, alert settings or other monitors.
  - `Controllers/MonitorsController.cs`: missing/blank `q` on search binds safely and returns `[]`.
  - Tests: `Tests/StatusApiTests.cs` (5 tests) — public status rollup/payload, old-log exclusion,
    successful-only latency, incident ordering/duration, no email/private/webhook leakage; private
    and unknown slugs `404`; public monitor with no checks; slug generation/normalization/
    collision/invalid/fallback; search auth `401`, prefix name/domain matching, case-insensitivity,
    empty query, cross-user isolation.
- **Frontend:**
  - `types.ts` / `lib/api.ts`: `Monitor.slug`, `MonitorOverviewItem.slug`, optional
    `MonitorRequest.slug`, `PublicStatus` type; `api.searchMonitors(q, signal)` (authenticated) and
    `api.publicStatus(slug, signal)` (`auth: false`, no bearer token sent).
  - `pages/PublicStatusPage.tsx` + public route `/status/:slug` in `App.tsx`: Stitch public status
    layout (centered 760px column, brand header + theme toggle, status banner, service card with
    30 daily uptime bars + tooltips + avg response/check count, incident history, "Powered by
    PulseGuard" / UTC footer), loading skeleton, 404 state, error banner with Retry, 60-second
    visible-tab refresh, `document.title` update.
  - `pages/DashboardPage.tsx`: search wired to `GET /api/monitors/search?q=...` with 250 ms
    debounce + request abort and an inline spinner; local substring filter remains as fallback while
    loading/on failure; status filter still applies; kebab menu adds "View status page" for public
    monitors with a slug.
  - `components/MonitorFormModal.tsx`: optional "Status page slug" field when "Public monitor" is
    on (lowercase URL-safe normalization, validation, auto-generated preview URL), updated public
    toggle hint, "View current status page" link when editing a public monitor.
  - `components/icons.tsx`: added `ExternalLinkIcon`.
- **Docs:** `docs/API.md` (search endpoint, slug field, Public status pages section +
  `PublicStatusResponse`, planned list), `docs/architecture.md` §9, `docs/DSA.md`, `README.md`,
  `frontend/README.md`, this entry.

### Verification

```powershell
$env:PATH = "C:\Users\ST\.dotnet10;" + $env:PATH
dotnet test backend-csharp      # → 258 passed, 0 failed

cd frontend
npm run build                   # tsc --noEmit && vite build → passes
```

- **Not run live:** no live Supabase/PostgreSQL migration apply, browser check against a running
  API, or live public status page visit on this machine; verified by SQLite-backed API tests,
  TypeScript/Vite build, and migration generation.
- Still pending from Task 9: frontend pricing/plan-limit UI (backend limits already enforced).

---

## Task 8 — ML weekly reports PDF/PNG (Aimen) ✅

**Branch:** `main` (direct commit) · **Owner:** Aimen (`abcdefgayman2006-ai` / `abcdefgayman2006@gmail.com`)

### What was done

- **Python FastAPI service (`ml-python/`):**
  - `app/schemas.py`: `ReportDaily`, `ReportMonitor`, `WeeklyReportRequest` camelCase models (`format` = `"pdf"|"png"` default `"pdf"`, `weekStart`, `weekEnd`, `generatedAt`, `monitors[{id, name, url, checkCount, successCount, failureCount, uptimePercent, avgLatencyMs, daily[...]}]`).
  - `app/reports.py`: Matplotlib renderer using explicit `Figure` objects (`FigureCanvasAgg` / `PdfPages`, no pyplot state), monochrome PulseGuard palette, DejaVu Sans. Summary page: header/week range/generated time, 4 stats (monitors/uptime/average response/total checks), aggregate daily uptime bars, aggregate daily response-time line (Pandas aggregation with latency weighted by successful checks), monitor table capped at 10 rows with `+ N more` note, empty-state handling. PDF = summary page + one stats/charts page per monitor; PNG = summary page at 150 DPI.
  - `app/main.py`: `POST /reports/weekly` with same `X-Internal-Api-Key` fail-closed check (`401` missing/wrong, `503` `ML_INTERNAL_API_KEY` unset); returns binary bytes with `application/pdf` or `image/png` and `Content-Disposition: attachment; filename="pulseguard-weekly-report.{pdf|png}"`; invalid payload/format → `422`.
  - `requirements.txt`: added `matplotlib>=3.8`. `tests/test_reports.py`: 6 tests (auth/503, missing+wrong key, default PDF, PNG, empty monitors + sparse/null daily metrics, 422 validation); `.env.example`/`ml-python/README.md` updated.
- **C# backend:**
  - `Services/MlOptions.cs`: `ReportTimeoutSeconds` (default **20**, max **120**) + `ReportTimeout` clamp.
  - `Services/MlReportClient.cs` + `IMlReportClient`: named HttpClient `"MlReports"`, `POST {ServiceUrl}/reports/weekly` with `X-Internal-Api-Key`, camelCase JSON, reads binary body + response content type (fallback by requested format); unconfigured/non-2xx/empty body/timeout/HTTP error → `null`; caller cancellation propagates; key never logged.
  - `Services/WeeklyReportService.cs`: user-scoped monitors ordered oldest-first (max 200), trailing **7 UTC calendar days including today** (`weekStart` = 00:00 UTC six days ago, `weekEnd`/`generatedAt` = now), SQLite-safe `FromSqlInterpolated` cutoff + in-memory `[weekStart, now]` recheck; per-monitor totals + 7 daily rows; uptime = all checks (2 decimals), avg latency = successful checks only (1 decimal), `null` when none; excludes foreign monitors/logs and out-of-window checks.
  - `Controllers/ReportsController.cs`: `GET /api/reports/weekly?format=pdf|png` (`[Authorize]`, default `pdf`, trimmed/case-insensitive, invalid → `400 { "error": "format must be pdf or png." }`); returns `File(...)` with attachment filename `pulseguard-weekly-report-YYYY-MM-DD.{ext}`; ML unavailable/failure → `503 { "error": "Weekly reports are unavailable right now. Try again in a moment." }`.
  - `Program.cs`: registers `"MlReports"` named HttpClient with `MlOptions.ReportTimeout`, `IMlReportClient`, `WeeklyReportService`. Reports are available to any authenticated plan.
  - Tests: `Tests/ReportApiTestFactory.cs`, `RecordingMlReportClient` in `Tests/Fakes.cs`, `Tests/ReportApiTests.cs` (9 cases: default PDF + user-scoped rollup values/day buckets/old-log & foreign-user exclusion, PNG case-insensitive, empty monitor list, invalid formats `400`, unavailable `503`, throwing client `503`, empty body `503`, auth `401`), `Tests/MlReportClientTests.cs` (9 cases: unconfigured no HTTP, request/key/camelCase JSON/binary parse, missing content-type fallback, non-2xx, empty body, HTTP failure, timeout, caller cancellation, timeout clamp).
- **Docs:** `docs/API.md` (Reports section + header, planned list updated), `docs/ML.md` (Task 8 endpoint/rendering/backend/tests), `docs/architecture.md` §8, `README.md`, `ml-python/README.md`, `.env.example` (ML section + `Ml__ReportTimeoutSeconds`), this entry.

### Verification

```powershell
cd ml-python
python -m pytest -q            # → 16 passed

cd ..
$env:PATH = "C:\Users\ST\.dotnet10;" + $env:PATH
dotnet test backend-csharp     # → 253 passed, 0 failed
```

- **Not run live:** no end-to-end uvicorn + C# API call was exercised (backend tests use fake `IMlReportClient`; Python tests use FastAPI `TestClient` rendering real PDF/PNG bytes); Docker/Supabase/SMTP remain unavailable locally. The real HTTP client is covered by stub-handler unit tests.
- Behavior detail: empty `?format=` binds as the default `pdf` (same as omitting it); unknown formats (`csv`, `jpg`, ...) return `400`.
- Unavailable ML for reports returns `503` with `{ "error": "..." }` (binary download cannot carry an `available: false` flag like the anomaly JSON endpoint).

### Notes for the next person

- Still pending from Task 6: public `GET /api/status/{slug}` route (`MonitorService.GetPublicBySlugAsync` exists), EF migration for `Monitors.Slug`, and frontend status page/search UI.
- Still pending from Task 9: frontend pricing/plan UI (backend limits already enforced).
- Anomaly **alerts** (email/Discord/Slack on anomaly) and periodic background scanning are not wired yet; plan table reserves anomaly alerts for Pro.

---

## Task 7 — ML anomaly detection (Abdullah) ✅

**Branch:** `main` (direct commit) · **Owner:** Abdullah (`imabdullah-dev` / `imabdullahzahid1@gmail.com`)

### What was done

- **Python FastAPI service (`ml-python/`):**
  - `app/main.py`: `GET /health` (no key) + `POST /anomalies/detect`. Requires `X-Internal-Api-Key`; missing/wrong → `401`; `ML_INTERNAL_API_KEY` unset on the service → `503` (fails closed).
  - `app/schemas.py`: Pydantic camelCase models (`monitorId`, `points[{timestamp, latencyMs, success}]`, `zThreshold`, `sufficientData`, `method`, `totalPoints`, `anomalyCount`, `baseline{count,meanMs,stdDevMs,medianMs,p95Ms}`, `anomalies[{timestamp,latencyMs,score,zScore,flaggedBy,reason}]`).
  - `app/anomaly.py`: Pandas cleaning (successful checks only), NumPy baseline (mean, population std, median, p95), minimum **20** successful points, `IsolationForest(n_estimators=100, random_state=42, contamination="auto")` + z-score baseline; `|z| > threshold` (default 3σ) always flagged, IsolationForest-only outlier requires `|z| >= 2`; anomalies sorted by timestamp.
  - `app/config.py`, `requirements.txt`, `pytest.ini`, `tests/test_api.py` (10 tests), `ml-python/README.md`, `docs/ML.md`.
- **C# backend:**
  - `Services/MlOptions.cs` (`Ml:ServiceUrl`, `Ml:InternalApiKey`, `Ml:TimeoutSeconds` default 5; raw env fallback `ML_SERVICE_URL` / `ML_INTERNAL_API_KEY`; configured only when both URL and key are set).
  - `Services/MlAnomalyClient.cs` + `IMlAnomalyClient`: POST `{url}/anomalies/detect` with `X-Internal-Api-Key`, camelCase JSON, 5s timeout, no retries; unconfigured/timeout/non-2xx/bad JSON/HTTP error → `null`; the key is never logged.
  - `Services/MlAnomalyService.cs`: user-scoped monitor check (foreign → `404`), SQLite-safe `FromSqlInterpolated` cutoff + in-memory UTC recheck, newest 5,000 logs cap, maps response; unavailable ML → `available: false` + message (never throws).
  - `Contracts/AnomalyContracts.cs`, `Controllers/MonitorInsightsController.cs`: `GET /api/monitors/{id}/anomalies?hours=24` (`hours` 1–720 → `400`, `401`, `404`, `200` incl. unavailable).
  - `Program.cs`: options + named HttpClient + `IMlAnomalyClient` / `MlAnomalyService` registrations.
  - Tests: `Tests/AnomalyApiTests.cs`, `Tests/AnomalyFallbackTests.cs`, `Tests/MlAnomalyClientTests.cs`, `Tests/MlApiTestFactory.cs`, fake `RecordingMlAnomalyClient` in `Tests/Fakes.cs`.
- **Fixed 7 pre-existing Task 6 test failures:** `MonitorInsightsApiTests.Detail_WithInvalidQuery_Returns400` created the same monitor name in every theory row in the shared fixture DB, colliding with the new globally unique slug. Each row now uses a unique monitor name.
- **Docs/env:** `docs/API.md` (anomaly endpoint + objects; Task 6 planned note corrected), `docs/ML.md` (new), `docs/architecture.md` §8, `README.md`, `ml-python/README.md`, `.env.example` (ML section).

### Verification

```powershell
cd ml-python
python -m pytest -q            # → 10 passed

cd ..
$env:PATH = "C:\Users\ST\.dotnet10;" + $env:PATH
dotnet test backend-csharp     # → 235 passed, 0 failed
```

- **Not run live:** no end-to-end uvicorn + C# API call was exercised (backend tests use a fake `IMlAnomalyClient`; Python tests use FastAPI `TestClient`); Docker is still not installed. The real HTTP client is covered by stub-handler unit tests.

### Notes for the next person (Task 8 — Aimen: ML reports; then Task 6/9 frontend)

- **Task 8:** add Matplotlib report endpoints to `ml-python/app/main.py` (same `X-Internal-Api-Key` check), reuse the camelCase schema style; backend proxy `GET /api/reports/weekly?format=pdf|png` should behave like anomalies: user-scoped, offline ML → safe fallback, never break monitoring. `ml-python/reports/` is already gitignored.
- Anomaly **alerts** (email/Discord/Slack on anomaly) and periodic background scanning are not wired yet; the plan table reserves anomaly alerts for Pro. The current anomaly endpoint is available to any authenticated plan.
- Still pending from Task 6: public `GET /api/status/{slug}` route (`MonitorService.GetPublicBySlugAsync` exists), EF migration for `Monitors.Slug`, and frontend status page/search UI.
- Still pending from Task 9: frontend pricing/plan UI.

---

## Task 9 — Plan limits (Free/Pro) ✅

**Branch:** `main` (direct commit)

### What was done

- `MonitorService` now enforces the plan limits from `CLAUDE.md`:
  - Free: at most **5** monitors, minimum interval **300 seconds**.
  - Pro: at most **50** monitors, minimum interval **30 seconds**.
- `CreateAsync` checks the plan limits before saving a new monitor: interval below the plan minimum
  or already having `maxMonitors` monitors returns `400 { "error": "..." }`.
- `UpdateAsync` enforces the plan's minimum interval (the monitor count is not re-checked because
  updating an existing monitor does not add one).
- Tests updated to use Free-plan-valid intervals (300s) in existing monitor API tests, plus new
  tests: Free rejects `intervalSeconds = 60` and a 6th monitor; Pro allows `intervalSeconds = 30`.

### Verification

```powershell
dotnet test backend-csharp      # → 220 passed, 0 failed
cd frontend
npm run build                   # unchanged (frontend has no Task 9 UI change)
```

### Notes

- `MonitorRequest` still accepts `intervalSeconds` 30–86400; the plan check runs after request
  validation so Pro can use 30s while Free cannot use anything below 300s.
- Plans are assigned manually (Pro set in the local `Users` row) until a payment provider exists.

---

## Supabase DB + Auth (requirement change) ✅

**Branch:** `main` (user directed direct commit to `main`)

### What was done

- **Database moved to Supabase PostgreSQL.** EF Core + Npgsql kept (one connection string). `.env.example`
  now shows the Supabase direct/session connection string (`SSL Mode=Require`) and `Supabase__Url`.
- **Auth moved to Supabase Auth (email/password on the frontend).** Backend no longer creates or
  verifies passwords:
  - Removed: `AuthService`, `JwtTokenService`, `JwtOptions`, `RegisterRequest`, `LoginRequest`,
    `AuthResponse`, `POST /api/auth/register`, `POST /api/auth/login`, and the
    `Users.PasswordHash` column.
  - Added: `SupabaseOptions` (`Supabase:Url`, optional `Supabase:JwtSecret`, audience
    `authenticated`), `SupabaseJwksConfigurationManager` (JWKS at `<url>/auth/v1/.well-known/jwks.json`,
    cached 10 minutes, refresh on demand), `UserService` (JIT provisioning of the local `Users` row
    from the Supabase `sub` claim; email updates propagate), and
    `SupabaseUserProvisioningMiddleware` (rejects tokens without a valid `sub` GUID,
    email claim and `role = "authenticated"`).
  - Tokens are verified as Supabase access tokens: issuer `<supabase-url>/auth/v1`, audience
    `authenticated`. Asymmetric signing keys (ES256/RS256) are the default; a legacy HS256 secret
    can be set via `Supabase__JwtSecret`.
  - Migration `SwitchToSupabaseAuth` drops `Users.PasswordHash` and the local `IX_Users_Email` unique
    index (Supabase Auth owns email uniqueness).
- **Frontend auth** now uses `@supabase/supabase-js`:
  - New `src/lib/supabase.ts` (client from `VITE_SUPABASE_URL` + `VITE_SUPABASE_ANON_KEY` /
    publishable key; `getAccessToken()`).
  - `src/lib/api.ts` takes the access token from Supabase session instead of localStorage.
  - `src/lib/auth.tsx` signs in/out via Supabase (`signInWithPassword`, `signUp`); `register`
    returns `{ requiresEmailConfirmation }` when Supabase requires email confirmation; profile is
    synced via `GET /api/auth/me`.
  - Login/Register pages keep their UI; Supabase error messages are mapped to friendly errors.
  - `realtime.ts` gets the token via `getAccessToken()`.
- **Tests:** `TestWebAppFactory` sets `Supabase__Url` + legacy `Supabase__JwtSecret`; helpers mint
  Supabase-style HS256 tokens and call `/api/auth/me` to provision users. `AuthApiTests` rewritten
  (valid token provisions Free user; invalid/expired/wrong-issuer/wrong-audience/wrong-secret/missing
  sub/anon role tokens → 401; local register/login removed). New `JwksAuthTests` verify the real JWKS
  path with an ES256-signed token and reject a token signed by a different key.
- **Docs/env:** `CLAUDE.md`, `README.md`, `docs/API.md`, `docs/architecture.md`, `.env.example`,
  `frontend/.env.example` updated (Supabase vars instead of `Jwt__*`).

### Verification

```powershell
$env:PATH = "C:\Users\ST\.dotnet10;" + $env:PATH
dotnet test backend-csharp      # → 220 passed, 0 failed
cd frontend
npm run build                   # tsc --noEmit && vite build passed
```

### Notes for the next person

- Migrations must use the Supabase **direct/session** connection string (not the transaction
  pooler). Apply with `dotnet ef database update --project backend-csharp` after setting
  `ConnectionStrings__Default` and `Supabase__Url` in `.env`.
- Local (pre-Supabase) accounts are not migrated; the migration drops `PasswordHash`. New users are
  provisioned on their first authenticated request.
- Do not set `Supabase__JwtSecret` if the project uses asymmetric signing keys; leaving it blank
  makes the API fetch `<url>/auth/v1/.well-known/jwks.json` (cached 10 minutes).
- Frontend needs `VITE_SUPABASE_URL` and `VITE_SUPABASE_ANON_KEY` (or publishable key) in
  `frontend/.env`.
- SignalR still connects with the Supabase access token as `?access_token=...` for
  `/hubs/monitors`.

---

## Task 5 — SignalR live updates + incident alerts ✅ (Huzaifa)

> Update: alert webhooks (Discord/Slack) were later removed and Gmail SMTP was replaced by Resend —
> see the alerts follow-up entry above. The Task 5 notes below are historical.

**Branch:** `main` (user asked to commit/push directly to `main` instead of creating `task-5-live-alerts`)
**Owner:** Huzaifa (`Huzaifa-Mujahid` / `huzaifa.official.dev@gmail.com`)

### What was done

- **Database:** new `AlertSettings` entity/table (`UserId` PK/FK → `Users` cascade delete,
  `EmailEnabled`, nullable `DiscordWebhookUrl` / `SlackWebhookUrl` max 2048, `UpdatedAt`) +
  `User.AlertSettings` nav. Migration `20261218150632_AddAlertSettings` (generated with `dotnet ef`).
- **Alert settings API (`/api/alerts`, user-scoped):**
  - `GET /api/alerts/settings` → `AlertSettingsResponse` (`emailEnabled`, `accountEmail`,
    `smtpConfigured`, `discordWebhookUrl`, `slackWebhookUrl`, `updatedAt`).
  - `PUT /api/alerts/settings` → saves email toggle + webhook URLs (blank clears a channel);
    rejects non-official webhook URLs with `400` and the exact client-mirrored error messages.
  - `POST /api/alerts/test` → sends one test to each enabled/configured channel and returns
    `{ results: [{ channel, sent, detail, error }] }` (`"email" | "discord" | "slack"`); `400`
    when nothing is enabled/configured. Per-channel failures are `sent: false` inside a `200`.
  - Files: `Controllers/AlertsController.cs`, `Services/AlertSettingsService.cs`,
    `Contracts/AlertContracts.cs`, `Data/Entities/AlertSettings.cs`.
- **Webhook validation** (`Services/WebhookUrlValidator.cs`): HTTPS only, default port, no
  userinfo/query/fragment, exact hosts `discord.com`/`discordapp.com` (`/api/webhooks/{digits}/{token}`
  or `/api/v{n}/webhooks/...`) and `hooks.slack.com` (`/services/{token}/{token}/{token}`); rejects
  suffix/look-alike hosts, encoded separators and empty/dot segments. Re-validated before every send.
- **Incident alerts:** `AlertQueue` (`IAlertQueue`, bounded `Channel` capacity 1000, DropWrite) +
  `AlertDispatcher` (`BackgroundService`) + `AlertDeliveryService` + `AlertSenders`
  (`IEmailAlertSender` Gmail SMTP `smtp.gmail.com:587` via `GmailOptions`; Discord/Slack webhook
  `HttpClient` 10s timeout, no redirects). `MonitoringEngine` queues exactly one alert when an
  incident opens and one when the open incident closes, always off the monitoring loop; a slow/failing
  channel is isolated and logged, no retries (send-once). `GmailOptions` binds `Gmail:Email` /
  `Gmail:AppPassword` (`Gmail__Email`, `Gmail__AppPassword`); whitespace in the app password is
  stripped and `smtpConfigured` requires both. Email is skipped/logged when SMTP is not configured.
- **SignalR:** `Hubs/MonitorHub.cs` at `/hubs/monitors` (`[Authorize]`, JSON camelCase + string
  enums). On connect joins only group `user:{userId:D}`; no client-invocable methods. JWT accepted
  from the `access_token` query **only** for the hub path via `JwtBearerEvents.OnMessageReceived`
  (REST stays header-only). `MonitorEventPublisher` / `Monitoring/MonitorEventPublisher.cs` emits
  `monitorChecked` (`MonitorCheckedEvent`: `monitorId`, `status`, `success`, `latencyMs`,
  `statusCode`, `error`, `checkedAt`) after every check to the owner only; publisher failures are
  swallowed and never affect checks.
- **Frontend (`frontend/`):**
  - `src/lib/realtime.ts` — `useMonitorRealtime` SignalR hook (`connecting | live | reconnecting`):
    connects to `${VITE_API_URL}/hubs/monitors` with `accessTokenFactory` and
    `withCredentials: false` (bearer auth, no cookie CORS needed), jittered exponential backoff
    auto-reconnect (6 attempts then fresh manual restart loop), restarts on `online` /
    `visibilitychange`, resync callback on (re)connect, full cleanup on unmount.
  - `DashboardPage.tsx` / `MonitorDetailPage.tsx` — apply `monitorChecked` optimistically (status,
    last latency, last checked, success/code/error, counts/uptime), debounce a silent REST reload
    (350 ms) to refresh rollups/buckets/charts, fall back to the existing 15s visible-tab polling
    only when the hub is not live. Dashboard shows a `Last latency` column and the subtle live
    connection status (`Live` / `Connecting…` / `Reconnecting…`) in the header controls; detail
    page shows the same status text next to its actions.
  - `src/pages/AlertSettingsPage.tsx` at `/alerts` (sidebar nav "Alerts" with bell icon):
    email checkbox + account email + server SMTP hint when not configured, Discord/Slack URL fields
    with `aria-invalid` + `role="alert"` inline validation (`src/lib/webhookValidation.ts` mirrors the
    backend rules), Save changes, Send test alert (disabled while dirty/saving/testing), saved
    notice, per-channel test results with status dots and detail/error.
  - `npm install @microsoft/signalr@^10.0.11` (server is 10.0.16).
- **Docs/env:** `docs/API.md` (alert endpoints/objects/SignalR), `docs/architecture.md`,
  `README.md`, `frontend/README.md`, `.env.example` (`Gmail__Email`, `Gmail__AppPassword` under a
  Task 5 alerts section, blank placeholders; webhooks configured per user in the app).

### Verification

```powershell
$env:PATH = "C:\Users\ST\.dotnet10;" + $env:PATH
dotnet test backend-csharp      # → 218 passed, 0 failed

cd frontend
npm run build                   # → tsc --noEmit && vite build passed
```

- New tests: `Tests/Alerts/WebhookUrlValidatorTests.cs`, `Tests/Alerts/AlertApiTests.cs`,
  `Tests/Alerts/AlertDeliveryTests.cs`, `Tests/Alerts/AlertSenderTests.cs`, `Tests/RealtimeTests.cs`
  (SignalR client over long polling: auth/query token restricted to hub path, two-user group
  isolation + payload, reconnect rejoin) and extended `Tests/Monitoring/MonitoringEngineTests.cs`
  (open/close alerts once, live event per check, publisher/queue failure isolation).
- Frontend browser-checked against a temporary mock API/Vite (removed afterwards): `/alerts` load,
  invalid Discord URL inline error + `aria-invalid`, dirty disables test, save + test results
  (Email failed because mock SMTP unconfigured, Discord/Slack sent), dashboard latency column and
  `Reconnecting…` fallback status when the hub was unavailable, detail page render.
- **Not run live:** Docker is still not installed, so PostgreSQL + migrations + real SMTP/webhook
  delivery + live SignalR against the real API were not exercised end-to-end. The migration was
  generated with Npgsql; backend covered by SQLite-backed tests and the SignalR client test.

### Notes for the next person (Task 6 — Aliyan: search + public status pages)

- Search (`GET /api/monitors/search?q=...`) can wire in `DomainTrie` (still unused by the API);
  keep results user-scoped. Public status pages need a `Slug` on `Monitors` (new migration), an
  `isPublic` filter and no emails/webhooks/private monitors in the response.
- Alert queue is **in-memory** (bounded, drop-if-full) and delivery is best-effort once, no retry
  store; if durable alert history is ever needed, persist it before enqueueing.
- SignalR hub path is `/hubs/monitors`; frontend hook `useMonitorRealtime(onChecked, onResync)`
  expects `monitorChecked` with the shape in `docs/API.md`. Keep `withCredentials: false` unless
  the backend CORS policy is changed to allow credentials.
- Run `dotnet ef database update --project backend-csharp` on a machine with Docker to apply
  `AddAlertSettings` (plus earlier migrations).
- Never commit `.env`, Gmail app passwords or real webhook URLs; webhooks are per-user settings
  stored in `AlertSettings`, Gmail SMTP is server config via env vars.

---

## Task 4 — React frontend ✅ (Aimen)

**Branch:** `main` (user asked to commit/push directly to `main` instead of creating `task-4-frontend`)
**Owner:** Aimen (`abcdefgayman2006-ai` / `abcdefgayman2006@gmail.com`)

### What was done

- **Missing backend endpoints** (dashboard + detail page need logs/incidents/rollups; Task 3 had none):
  - `GET /api/monitors/overview?hours=&buckets=` — user-scoped dashboard rollup: status counts,
    global uptime/average latency/last check, and per-monitor `uptimePercent`, `avgLatencyMs`,
    `checkCount`, last check and `buckets[]` for the uptime bars.
  - `GET /api/monitors/{id}/detail?hours=&buckets=&logLimit=&incidentLimit=` — user-scoped monitor
    detail: `monitor`, `stats` (incl. `slowThresholdMs`, avg DNS, last check, certificate expiry,
    open incident count), chart `series[]`, recent `logs[]` (newest first) and `incidents[]` (newest
    first, computed `durationSeconds`). Another user's monitor returns `404`.
  - `backend-csharp/Contracts/MonitorInsightsContracts.cs`,
    `backend-csharp/Services/MonitorInsightsService.cs`,
    `backend-csharp/Controllers/MonitorInsightsController.cs`.
  - Validation ranges: `hours 1–720`, `buckets 1–60`, `logLimit 1–200`, `incidentLimit 1–100`;
    bad values → `400 { "error": "..." }`; missing/invalid JWT → `401`.
  - Uptime = successful checks ÷ all checks (2 decimals). Average latency/DNS and chart values only
    average **successful** checks (1 decimal). All clock data is UTC.
  - EF Core SQLite could not translate `DateTimeOffset >= cutoff`, so the cutoff is applied with
    `FromSqlInterpolated("SELECT * FROM \"PingLogs\" WHERE \"Timestamp\" >= {cutoff}")` and re-checked
    in memory — works on both PostgreSQL (`timestamptz`) and the SQLite test database.
  - **CORS** for the frontend: `"Frontend"` policy from `Cors:AllowedOrigins` (appsettings defaults
    `http://localhost:5173`, `http://localhost:4173`; `.env.example` has `Cors__AllowedOrigins__0/1`),
    `app.UseCors("Frontend")` before auth. `MonitorInsightsService` also receives
    `IOptions<MonitoringOptions>` for `SlowThresholdMs`.
  - `docs/API.md` documents the new endpoints, objects, queries, CORS and aggregation rules.
- **Frontend (`frontend/`)** — React 18 + React Router 6 + Vite 6 + TypeScript 5.7 (strict) +
  Tailwind CSS 3.4, black-and-white minimalist design following `docs/design/` Stitch exports:
  - Tokens in `src/index.css` + `tailwind.config.js`: Inter font, dark canvas `#09090B` / light
    canvas `#FFFFFF`, hairline 1px borders, 8px card/input radii, 6px buttons, no pills/badges or
    gradients; status colors (`#10B981`, `#F59E0B`, `#EF4444`) only on 6px dots and uptime/latency
    bars; metrics use `tabular-nums`; inline 1.5px stroke SVG icons (`src/components/icons.tsx`).
  - `src/lib/api.ts` — typed fetch wrapper, `VITE_API_URL` env base URL (default
    `http://localhost:5080`, trailing slash stripped), token/user in localStorage
    (`pulseguard.token`, `pulseguard.user`), friendly error messages from `{ error }`, 401 handler.
  - `src/lib/auth.tsx` — register/login/logout, validates a saved token with `/api/auth/me` on
    startup; `src/lib/theme.tsx` + pre-paint script in `index.html` persist dark/light theme
    (`pulseguard.theme`, default dark).
  - Pages/routes: `/login`, `/register` (auth shell with theme toggle, inline validation + server
    errors), `/` dashboard, `/monitors/:id` detail, `*` 404. Protected routes redirect to `/login`
    and return after sign-in.
  - Dashboard: filters with counts (All/Operational/Degraded/Down/Pending), search by name/URL/host,
    overview aside on xl screens / compact stats grid on smaller widths, monitor rows with status
    dot, 30-interval uptime bars (green/amber/red/empty), uptime %, kebab menu (Edit/Delete),
    Add Monitor modal. `src/pages/DashboardPage.tsx`.
  - Monitor detail: header with status + Edit/Delete, 4 metric cards (status, avg latency + avg DNS,
    SSL certificate summary, uptime), SVG latency chart with dashed baseline threshold, gaps at
    failed/empty buckets, pointer tooltip and x-axis ticks (`src/components/LatencyChart.tsx`),
    recent logs table (UTC timestamp, result, latency, DNS, check/error), incidents list with
    open/resolved state and duration. Loading skeletons, empty states, error banners with Retry,
    404 state for missing/foreign monitors. `src/pages/MonitorDetailPage.tsx`.
  - `src/components/MonitorFormModal.tsx` (create/edit, name/URL validation, 30s/1m/5m/Custom
    interval radios with arrow-key support, public toggle) and `DeleteMonitorDialog.tsx`
    (destructive confirmation, Cancel focused by default) share an accessible modal shell
    (`ModalShell` in `src/components/ui.tsx`: Escape closes, focus trap, scroll lock, focus restore).
  - Responsive layout (`src/components/AppLayout.tsx`): 220px desktop sidebar (`lg+`) with brand,
    Monitors nav, theme toggle, profile + sign out; mobile top bar with theme toggle and navigation
    drawer (Escape closes, body scroll locked, close button auto-focused).
  - Data refresh: REST polling every 15s while the tab is visible (placeholder until Task 5 adds
    SignalR) plus manual Refresh buttons; polling keeps existing data on transient errors.
  - `frontend/README.md` — setup, scripts, env, structure.

### Verification

```powershell
# API tests (includes 19 new MonitorInsightsApiTests)
dotnet test backend-csharp
# → 135 passed, 0 failed

# Frontend typecheck + production build
cd frontend
npm install
npm run build
# → tsc --noEmit && vite build, 47 modules, built successfully
```

- `backend-csharp/Tests/MonitorInsightsApiTests.cs` (19 tests): overview rollup/counts/buckets/last
  check/empty user, detail stats/series/logs/incidents/duration, other user's monitor → 404,
  invalid query → 400 (both endpoints), auth 401, CORS preflight for `http://localhost:5173`.
- Browser verification at `http://localhost:5173` against a temporary local mock of the API (not
  committed; removed after testing): register → empty dashboard; Add Monitor validation errors +
  creation; seeded 3 monitors → counts/overview/bars; filter + search; theme toggle dark ↔ light
  persisted; mobile drawer open/Escape/focus; monitor detail metrics/chart SVG + tooltip/logs table/
  incidents; edit save updates header; delete confirmation removes monitor and refreshes overview;
  404 monitor + 404 route; network error banner with Retry and recovery; logout/login error and
  success; no console errors and no horizontal overflow at the tested viewport.
- **Not run live:** Docker is still not installed on this machine, so neither the real PostgreSQL
  stack nor the real .NET API + Vite pair was exercised end-to-end; the new endpoints are covered by
  the SQLite-backed API tests and the UI was checked against a faithful mock of the same shapes.

### Notes for the next person (Task 5 — Huzaifa, SignalR + alerts)

- Frontend currently polls `GET /api/monitors/overview` and `GET /api/monitors/{id}/detail` every
  15s (visible tab only) from `DashboardPage.tsx` / `MonitorDetailPage.tsx`; replace/add SignalR live
  updates and reconnection on top of these shapes. Every user must only receive their own monitors.
- `VITE_API_URL` sets the API base URL; backend CORS origins come from `Cors:AllowedOrigins`
  (defaults cover Vite dev `5173` and preview `4173` — add any new dev/preview origin there).
- Alert settings UI can reuse `AuthShell`/`AppLayout`, `inputClass`, `buttonPrimary`,
  `ErrorBanner`, `EmptyState`, `IconButton` and the accessible `ModalShell` patterns.
- Keep the design rules: monochrome, 1px hairline borders, 6px status dots only, no pills/badges/
  gradients, 8px cards/inputs, 6px buttons, Inter, `tabular-nums` for metrics, inline 1.5px SVG icons.
- New read-only analytics endpoints live in `MonitorInsightsService`; the detail endpoint already
  returns `slowThresholdMs` for chart baselines.
- Still pending: plan limit enforcement (Task 9), search/public status pages (Task 6), ML (Task 7),
  reports (Task 8).

---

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
