# PulseGuard — Backend API (Tasks 1–9 + Supabase)

> Every endpoint is under `/api`. JSON bodies use **camelCase**. All timestamps are **UTC**
> (ISO-8601, e.g. `2026-12-16T10:15:30.1234567+00:00`).
> Enums (`plan`, `status`) are serialized as **strings**. Task 3 added the monitoring engine;
> Task 4 added the dashboard/detail read endpoints and CORS for the React frontend; Task 5 added
> alert settings/test endpoints, incident alerts (Gmail SMTP, Discord, Slack) and the SignalR hub;
> Task 6 added monitor search (DomainTrie), the monitor `slug` (migration `AddMonitorSlug`) and the
> unauthenticated `GET /api/status/{slug}` public status page endpoint; Task 7 added ML latency anomaly
> detection via the internal Python service; Task 8 added weekly PDF/PNG reports rendered by the
> same ML service; Task 9 enforces Free/Pro plan limits in the backend and adds the `/pricing`
> plan comparison UI. Supabase Auth replaced local register/login/password storage (see Auth below).

## Conventions

- **Base URL (local):** `http://localhost:5080`
- **Auth header:** `Authorization: Bearer <supabase-access-token>` on every protected endpoint.
- **Auth:** Supabase Auth (email/password on the frontend). The backend validates the Supabase access
  token (issuer `<supabase-url>/auth/v1`, audience `authenticated`, role `authenticated`). Tokens
  use the project's asymmetric JWT signing keys by default (JWKS at `<url>/auth/v1/.well-known/jwks.json`);
  a legacy HS256 secret can be configured via `Supabase__JwtSecret`. No token is issued by this API.
- **Error shape:**
  ```json
  { "error": "Human readable message." }
  ```
- **Validation errors** return `400` with the same shape. Missing/invalid/expired access token returns `401`.
- **CORS:** the API allows the origins configured in `Cors:AllowedOrigins` (appsettings defaults:
  `http://localhost:5173` and `http://localhost:4173`; override with `Cors__AllowedOrigins__0`, etc.).
  Any method/header is allowed for those origins (needed for `Authorization` and JSON bodies), but
  credentialed requests (cookies / `Access-Control-Allow-Credentials`) are **not** enabled — auth is
  a bearer token in a header, so the SignalR client connects with `withCredentials: false`.

### Enums

| Enum | Values |
|---|---|
| `UserPlan` | `Free`, `Pro` |
| `MonitorStatus` | `Pending`, `Operational`, `Degraded`, `Down` |

### Objects

**UserResponse**
```json
{
  "id": "0c9e0f9e-4d3a-4a8e-9f7e-1a2b3c4d5e6f",
  "email": "huzaifa.offcial.dev@gmail.com",
  "plan": "Free",
  "createdAt": "2026-12-16T10:15:30.1234567+00:00"
}
```

**MonitorResponse**
```json
{
  "id": "8b1d2c3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e",
  "name": "Zoverex Production API",
  "url": "https://api.zoverex.com/health",
  "intervalSeconds": 60,
  "status": "Pending",
  "isPublic": false,
  "createdAt": "2026-12-16T10:20:00.0000000+00:00",
  "slug": "zoverex-production-api"
}
```

**UptimeBucket** (one aggregated time slice)
```json
{
  "startUtc": "2026-12-17T14:50:00.0000000+00:00",
  "endUtc": "2026-12-17T15:30:00.0000000+00:00",
  "uptimePercent": 100,
  "avgLatencyMs": 157.4,
  "checkCount": 30
}
```
- `uptimePercent` = successful checks ÷ all checks in the slice × 100 (2 decimals); `null` when
  `checkCount = 0`.
- `avgLatencyMs` = average latency of **successful** checks only (1 decimal); `null` when there are
  no successful checks.
- Slices cover the requested window `[now - hours, now]` split into `buckets` equal parts.

**MonitorOverviewItem**
```json
{
  "id": "8b1d2c3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e",
  "name": "Zoverex Production API",
  "url": "https://api.zoverex.com/health",
  "intervalSeconds": 60,
  "status": "Operational",
  "isPublic": false,
  "uptimePercent": 97.92,
  "avgLatencyMs": 157.2,
  "checkCount": 48,
  "lastCheckedAt": "2026-12-17T15:29:00.0000000+00:00",
  "lastLatencyMs": 155,
  "lastSuccess": true,
  "buckets": ["...UptimeBucket[]"]
}
```

**MonitorOverviewResponse**
```json
{
  "hours": 24,
  "bucketCount": 30,
  "totalMonitors": 1,
  "operationalCount": 1,
  "degradedCount": 0,
  "downCount": 0,
  "pendingCount": 0,
  "uptimePercent": 97.92,
  "avgLatencyMs": 157.2,
  "lastCheckedAt": "2026-12-17T15:29:00.0000000+00:00",
  "monitors": ["...MonitorOverviewItem[]"]
}
```
- Top-level uptime/latency aggregate every in-window check across all of the user's monitors.
- Monitors are ordered newest first (`createdAt` descending).

**MonitorStatsResponse**
```json
{
  "hours": 24,
  "slowThresholdMs": 2000,
  "checkCount": 48,
  "successCount": 47,
  "failureCount": 1,
  "uptimePercent": 97.92,
  "avgLatencyMs": 157.2,
  "avgDnsMs": 12,
  "lastCheckedAt": "2026-12-17T15:29:00.0000000+00:00",
  "lastLatencyMs": 155,
  "lastSuccess": true,
  "lastStatusCode": 200,
  "lastError": null,
  "certificateExpiresAt": "2027-03-13T00:00:00.0000000+00:00",
  "openIncidentCount": 0,
  "lastIncidentAt": "2026-12-16T12:49:00.0000000+00:00"
}
```
- `last*` fields describe the most recent check in the window (all `null` when no checks).
- `avgDnsMs` averages non-null `dnsMs` values; `null` when none.
- `certificateExpiresAt` is the latest non-null certificate expiry seen in the window.
- `openIncidentCount` counts all incidents of the monitor with `endedAt = null` (not limited to the
  window); `lastIncidentAt` is the newest incident's `startedAt` (or `null`).

**MonitorLogResponse**
```json
{
  "id": 123,
  "timestamp": "2026-12-17T15:29:00.0000000+00:00",
  "latencyMs": 155,
  "statusCode": 200,
  "success": true,
  "error": null,
  "dnsMs": 8,
  "icmpReachable": true,
  "certificateExpiresAt": "2027-03-13T00:00:00.0000000+00:00"
}
```

**MonitorIncidentResponse**
```json
{
  "id": "2b3c4d5e-6f70-8a9b-0c1d-2e3f4a5b6c7d",
  "startedAt": "2026-12-16T12:49:00.0000000+00:00",
  "endedAt": null,
  "reason": "3 consecutive failures",
  "durationSeconds": 480
}
```
- `durationSeconds` = `(endedAt ?? now) - startedAt` in whole seconds, never negative.
- Incidents are newest first.

**MonitorDetailResponse**
```json
{
  "monitor": {"...": "MonitorResponse"},
  "stats": {"...": "MonitorStatsResponse"},
  "series": ["...UptimeBucket[]"],
  "logs": ["...MonitorLogResponse[]"],
  "incidents": ["...MonitorIncidentResponse[]"]
}
```

**AnomalyBaseline** / **LatencyAnomaly** / **MonitorAnomaliesResponse** (Task 7)
```json
{
  "monitorId": "8b1d2c3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e",
  "hours": 24,
  "available": true,
  "message": null,
  "sufficientData": true,
  "method": "IsolationForest + z-score",
  "totalPoints": 120,
  "anomalyCount": 1,
  "baseline": {
    "count": 120,
    "meanMs": 157.2,
    "stdDevMs": 18.4,
    "medianMs": 154.0,
    "p95Ms": 188.0
  },
  "anomalies": [
    {
      "timestamp": "2026-12-17T15:29:00.0000000+00:00",
      "latencyMs": 950.0,
      "score": 0.21,
      "zScore": 43.09,
      "flaggedBy": "both",
      "reason": "Latency 950 ms is 43.09σ from the baseline mean of 157 ms."
    }
  ]
}
```
- `available: false` means the ML service is unconfigured/offline; the endpoint still returns
  `200 OK` with a human-readable `message`, `baseline: null` and `anomalies: []`, so the dashboard
  keeps working.
- `sufficientData` is `false` until the monitor has at least **20 successful checks** in the window;
  the model is not allowed to report anomalies before that.
- `totalPoints` / `baseline` use **successful** checks only (failed checks are not response
  latencies). `baseline.stdDevMs` is the population standard deviation.
- `flaggedBy` is `"both"`, `"isolation_forest"` or `"z_score"`. `score` is the IsolationForest
  anomaly score (higher = more unusual). See `docs/ML.md` for the full algorithm.

**AlertSettingsResponse** (Task 5)
```json
{
  "emailEnabled": false,
  "accountEmail": "huzaifa.offcial.dev@gmail.com",
  "smtpConfigured": false,
  "discordWebhookUrl": null,
  "slackWebhookUrl": null,
  "updatedAt": null
}
```
- `accountEmail` is the logged-in user's email (alerts are sent there when email is enabled).
- `smtpConfigured` reflects server config (`Gmail__Email` + `Gmail__AppPassword`); the app password is
  never returned.
- `discordWebhookUrl` / `slackWebhookUrl` are stored per user and are `null` when off; `updatedAt`
  is the last save time (`null` until first saved).

**UpdateAlertSettingsRequest** (Task 5)
```json
{
  "emailEnabled": true,
  "discordWebhookUrl": "https://discord.com/api/webhooks/123456789012345678/abc...",
  "slackWebhookUrl": "https://hooks.slack.com/services/T00000000/B00000000/XXXX..."
}
```
- Blank/whitespace webhook values clear that channel (`null`). Discord accepts only
  `https://discord.com/api/webhooks/{digits}/{token}` or
  `https://discord.com/api/v{n}/webhooks/{digits}/{token}` (also `discordapp.com`); Slack accepts
  only `https://hooks.slack.com/services/{token}/{token}/{token}`. HTTPS only, default port, no
  userinfo/query/fragment and no look-alike hosts.

**AlertChannelResult** / **AlertTestResponse** (Task 5)
```json
{
  "results": [
    { "channel": "email", "sent": false, "detail": null, "error": "Gmail SMTP is not configured on the server. Set Gmail__Email and Gmail__AppPassword." },
    { "channel": "discord", "sent": true, "detail": "Discord webhook accepted the test message.", "error": null },
    { "channel": "slack", "sent": true, "detail": "Slack webhook accepted the test message.", "error": null }
  ]
}
```
- `channel` is `"email" | "discord" | "slack"`. Only enabled/configured channels are attempted.
- Each channel succeeds or fails independently; a failure is reported in `error` without failing
  the others (`sent: false`). `detail` is a short human-readable note on success.

**MonitorCheckedEvent** (SignalR `monitorChecked`)
```json
{
  "monitorId": "8b1d2c3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e",
  "status": "Operational",
  "success": true,
  "latencyMs": 155,
  "statusCode": 200,
  "error": null,
  "checkedAt": "2026-12-17T15:29:00.0000000+00:00"
}
```

---

## Health

### `GET /api/health`
Public liveness probe. No auth.

**200 OK**
```json
{ "status": "ok", "timestampUtc": "2026-12-16T10:15:30.1234567+00:00" }
```

---

## Auth

Authentication is handled by **Supabase Auth** on the frontend (email + password sign-in). This API does
not create or verify passwords; it validates the Supabase access token and provisions the local
`Users` profile row on the first authenticated request.

- Registration/login happen in Supabase (project URL, anon/publishable key; enable
  *Confirm email* in the Supabase dashboard for email confirmation).
- Tokens carry `sub` (Supabase user id, a GUID), `email`, `role = "authenticated"`, plus `iss =
  <supabase-url>/auth/v1` and `aud = "authenticated"`.
- After validation, the local `Users` row is created (`Id = sub`, `Plan = Free`, `CreatedAt = now`)
  if missing; a changed email on an existing user is updated.

### `GET /api/auth/me` 🔒
Returns the profile of the authenticated Supabase user.

| Status | Meaning |
|---|---|
| `200 OK` | `UserResponse` (the local profile, provisioned if needed) |
| `401 Unauthorized` | Missing/invalid/expired Supabase token |

---

## Monitors 🔒

All monitor endpoints require a valid Supabase access token and are **scoped to the logged-in user**. A monitor owned by
someone else is indistinguishable from a missing one (`404`), so ids from other users never leak.

### `GET /api/monitors`
Lists the logged-in user's monitors, newest first.

**200 OK** → array of `MonitorResponse` (empty array `[]` when none).

### `GET /api/monitors/{id}`
`id` is a GUID.

| Status | Meaning |
|---|---|
| `200 OK` | `MonitorResponse` |
| `404 Not Found` | Not found **or** owned by another user |

### `POST /api/monitors`
Creates a monitor owned by the logged-in user. New monitors start as `status = Pending` and are
queued for an immediate first check by the monitoring engine (Task 3).

**Request**
```json
{
  "name": "Zoverex Production API",
  "url": "https://api.zoverex.com/health",
  "intervalSeconds": 60,
  "isPublic": false,
  "slug": "zoverex-production-api"
}
```
| Field | Rules |
|---|---|
| `name` | Required, trimmed, 1–120 chars |
| `url` | Required, absolute `http://` or `https://` URL, max 2048 chars (host required) |
| `intervalSeconds` | Optional, default `300`; range `30`–`86400` globally, then plan-specific minimum (`Free` requires ≥ 300, `Pro` allows 30) |
| `isPublic` | Optional, default `false` |
| `slug` | Optional; auto-generated from `name` when omitted/blank; normalized lowercase, 1–128 chars, only `a-z`, `0-9` and single hyphens (no leading/trailing hyphen); globally unique (collision → `400`) |

| Status | Meaning |
|---|---|
| `201 Created` | `MonitorResponse`; `Location: /api/monitors/{id}` |
| `400 Bad Request` | Validation failed |

> Plan limits are enforced: Free = at most 5 monitors / minimum interval 300 seconds; Pro = at most
> 50 monitors / minimum interval 30 seconds. Creating a monitor beyond the count or with an interval
> below the plan minimum returns `400 Bad Request`.

### `PUT /api/monitors/{id}`
Replaces a monitor's editable fields (same body/validation as `POST`). `status`, `createdAt`, `id`
and ownership do not change. The monitoring engine updates the schedule and queues an immediate
re-check with the new URL/interval; a check already in flight for the old URL is discarded.

| Status | Meaning |
|---|---|
| `200 OK` | Updated `MonitorResponse` |
| `400 Bad Request` | Validation failed |
| `404 Not Found` | Not found **or** owned by another user |

### `DELETE /api/monitors/{id}`
Deletes a monitor. Related `PingLogs` and `Incidents` are removed by cascade, and the monitoring
engine removes the monitor from its schedule (any in-flight check result is discarded).

| Status | Meaning |
|---|---|
| `204 No Content` | Deleted |
| `404 Not Found` | Not found **or** owned by another user |

### `GET /api/monitors/search` 🔒 (Task 6)
Prefix search over the logged-in user's monitors using `DomainTrie` (each monitor is indexed by
display name and URL domain; matching is case-insensitive and prefix-only). Results are scoped to
the logged-in user and capped at 20 entries.

| Query | Rules |
|---|---|
| `q` | Optional prefix; missing or blank returns `[]` |

| Status | Meaning |
|---|---|
| `200 OK` | Array of `MonitorResponse` (may be empty) |
| `401 Unauthorized` | Missing/invalid/expired token |

### `GET /api/monitors/overview` 🔒
Dashboard rollup for the logged-in user in one request: status counts, global uptime/average
latency/last check, and every monitor with its in-window rollup and time buckets.

| Query | Default | Rules |
|---|---|---|
| `hours` | `24` | `1`–`720` (30 days) |
| `buckets` | `30` | `1`–`60` |

| Status | Meaning |
|---|---|
| `200 OK` | `MonitorOverviewResponse` (`monitors: []`, counts `0`, nullable metrics `null` for a new user) |
| `400 Bad Request` | Query out of range or not an integer (`{ "error": "..." }`) |
| `401 Unauthorized` | Missing/invalid/expired token |

### `GET /api/monitors/{id}/detail` 🔒
Monitor detail page in one request: the monitor, window stats, latency/uptime `series` for the chart,
recent check `logs` (newest first) and `incidents` (newest first with computed `durationSeconds`).

| Query | Default | Rules |
|---|---|---|
| `hours` | `24` | `1`–`720` |
| `buckets` | `30` | `1`–`60` |
| `logLimit` | `50` | `1`–`200` |
| `incidentLimit` | `20` | `1`–`100` |

| Status | Meaning |
|---|---|
| `200 OK` | `MonitorDetailResponse` |
| `400 Bad Request` | Query out of range or not an integer |
| `401 Unauthorized` | Missing/invalid/expired token |
| `404 Not Found` | Monitor does not exist **or** belongs to another user |

> Uptime counts every check in the window (success ÷ total, 2 decimals). Average latency, average DNS
> and chart latency values only average **successful** checks (timeouts do not skew them). Every
> query is scoped to the logged-in user.

### `GET /api/monitors/{id}/anomalies` 🔒 (Task 7)
Asks the internal Python ML service for latency anomalies in the monitor's recent checks. The
backend loads the user-scoped logs (at most the newest 5,000 checks in the window), calls the ML
service with the internal API key and maps the result to `MonitorAnomaliesResponse`.

| Query | Default | Rules |
|---|---|---|
| `hours` | `24` | `1`–`720` (30 days) |

| Status | Meaning |
|---|---|
| `200 OK` | `MonitorAnomaliesResponse`; `available: false` when the ML service is unconfigured/offline |
| `400 Bad Request` | `hours` out of range or not an integer |
| `401 Unauthorized` | Missing/invalid/expired token |
| `404 Not Found` | Monitor does not exist **or** belongs to another user |

> The ML call has a **5 second** timeout (`Ml__TimeoutSeconds`), no retries and all failures are
> swallowed into `available: false`; anomaly detection can never break monitoring or other
> endpoints. The internal API key is never logged or returned.

---

## Public status pages (Task 6, no auth)

### `GET /api/status/{slug}`
Unauthenticated public status page data for one monitor marked `isPublic = true`. Unknown slugs
and private monitors return `404` (indistinguishable, so private monitors cannot be probed). The
payload never contains owner emails, webhooks, alert settings or other monitors.

**200 OK** (`PublicStatusResponse`)
```json
{
  "slug": "zoverex-production-api",
  "name": "Zoverex Production API",
  "url": "https://api.zoverex.com/health",
  "status": "Operational",
  "lastCheckedAt": "2026-12-17T15:29:00.0000000+00:00",
  "uptimePercent": 99.31,
  "avgLatencyMs": 157.2,
  "checkCount": 1440,
  "buckets": ["...30 UptimeBucket[] (30 daily slices over the trailing 30 days)"],
  "incidents": ["...MonitorIncidentResponse[] (newest first, max 20)"],
  "generatedAt": "2026-12-17T15:30:00.0000000+00:00"
}
```
- Trailing 30-day window `[now - 30 days, now]` split into 30 equal buckets.
- `uptimePercent` counts every check (success ÷ total, 2 decimals); `avgLatencyMs` averages only
  **successful** checks (1 decimal); both `null` when no matching checks.
- `lastCheckedAt` is the newest in-window check timestamp (`null` when none).
- `incidents` are newest first (`durationSeconds` computed against `endedAt ?? now`) and include
  only incidents of this monitor.

| Status | Meaning |
|---|---|
| `200 OK` | `PublicStatusResponse` |
| `404 Not Found` | Unknown slug **or** monitor is not public: `{ "error": "Status page not found." }` |

---

## Reports 🔒 (Task 8)

### `GET /api/reports/weekly`
Downloads a weekly uptime and response-time report for the logged-in user's monitors, rendered by
the internal Python ML service (Matplotlib) from a user-scoped weekly rollup. The report covers
the trailing **7 UTC calendar days including today** (`weekStart` = midnight UTC 6 days ago,
`weekEnd`/`generatedAt` = request time). Foreign monitors/logs and checks outside the window are
never included.

| Query | Default | Rules |
|---|---|---|
| `format` | `pdf` | `pdf` or `png` (case-insensitive, trimmed) |

**200 OK** — binary file download (not JSON):

| `format` | `Content-Type` | `Content-Disposition` |
|---|---|---|
| `pdf` | `application/pdf` | `attachment; filename="pulseguard-weekly-report-YYYY-MM-DD.pdf"` |
| `png` | `image/png` | `attachment; filename="pulseguard-weekly-report-YYYY-MM-DD.png"` |

- **PDF:** a summary page (monitor/uptime/average-response/total-checks stats, aggregate daily
  uptime bars, aggregate daily average response-time line, monitor table) followed by one page per
  monitor with its own daily charts.
- **PNG:** the summary page as a single image.
- Rollup values: uptime counts every check (2 decimals), average response time averages
  **successful** checks only (1 decimal), both `null` when there are no checks/successes; each
  monitor has 7 daily entries (UTC `yyyy-MM-dd`, `checkCount`, `successCount`, `uptimePercent`,
  `avgLatencyMs`). Missing days have `checkCount: 0` and `null` metrics. Reports are available to
  any authenticated plan.

| Status | Meaning |
|---|---|
| `200 OK` | PDF or PNG file bytes |
| `400 Bad Request` | `format` is not `pdf` or `png` (`{ "error": "format must be pdf or png." }`) |
| `401 Unauthorized` | Missing/invalid/expired token |
| `503 Service Unavailable` | ML service unconfigured/offline/failed (`{ "error": "Weekly reports are unavailable right now. Try again in a moment." }`) |

> Unlike the anomaly endpoint (which returns `200` with `available: false`), a report is a binary
> file response and cannot carry a fallback flag, so an unavailable ML service returns `503` with
> the standard error shape. The ML call has a **20 second** default timeout
> (`Ml__ReportTimeoutSeconds`, max 120), no retries and failures are logged without the internal
> key. Monitoring and other endpoints are unaffected.

---

## Alerts 🔒 (Task 5)

All alert endpoints require a valid JWT and operate on the logged-in user's own settings only.

### `GET /api/alerts/settings`
Returns the user's alert settings (`AlertSettingsResponse`). A user who has never saved settings
gets defaults: email off, both webhooks `null`, `updatedAt: null`.

| Status | Meaning |
|---|---|
| `200 OK` | `AlertSettingsResponse` |
| `401 Unauthorized` | Missing/invalid/expired token |

### `PUT /api/alerts/settings`
Replaces the editable settings (`UpdateAlertSettingsRequest`). Blank webhook fields turn that channel
off. Webhook URLs are re-validated before **every** send, not only on save.

| Status | Meaning |
|---|---|
| `200 OK` | Saved `AlertSettingsResponse` |
| `400 Bad Request` | Invalid webhook host/format (`{ "error": "Discord webhook must be an official https://discord.com/api/webhooks/... URL." }` or `{ "error": "Slack webhook must be an official https://hooks.slack.com/services/... URL." }`) |
| `401 Unauthorized` | Missing/invalid/expired token |

### `POST /api/alerts/test`
Sends one test message to every channel that is enabled/configured for the user and returns per-channel
results. It does not change monitoring state.

| Status | Meaning |
|---|---|
| `200 OK` | `AlertTestResponse` (HTTP 200 even when an individual channel reports `sent: false`) |
| `400 Bad Request` | No channel is enabled/configured (`{ "error": "Enable email alerts or add a Discord or Slack webhook before sending a test." }`) |
| `401 Unauthorized` | Missing/invalid/expired token |

### Incident alert delivery
- When the monitoring engine **opens** an incident (3 consecutive failures) it queues one open alert;
  when it **closes** the open incident (first success) it queues one close alert. Nothing is queued
  for ordinary status changes or when no incident opens/closes.
- Delivery runs off the monitoring path through an in-memory bounded queue (capacity 1000,
  drop-if-full) + background dispatcher; a slow or failing SMTP/webhook endpoint never blocks checks.
- Each enabled/configured channel (email via Gmail SMTP on `smtp.gmail.com:587`, Discord webhook,
  Slack webhook) is attempted once per alert. Failures are logged and swallowed per channel, there
  are no retries, so an alert is never sent twice by the engine. Email alerts are skipped (logged)
  when `Gmail__Email`/`Gmail__AppPassword` are not configured.
- Secrets (`Gmail__AppPassword`) and webhook URLs are never logged or returned by the API beyond the
  user's own saved webhook values.

---

## SignalR live updates (Task 5)

- **Hub:** `/hubs/monitors` (`MonitorHub`, `[Authorize]`). JWT is passed as the standard SignalR
  `access_token` query string (accepted **only** on the hub path; REST still requires the
  `Authorization: Bearer` header). Unauthenticated negotiate/connect returns `401`.
- **Groups:** on connect the hub adds the connection to group `user:{userId:D}`. Each check event is
  sent only to the owning user's group; a user never receives another user's monitors. Clients cannot
  invoke server methods on the hub.
- **Event `monitorChecked`** (payload `MonitorCheckedEvent`: `monitorId`, `status`, `success`,
  `latencyMs`, `statusCode`, `error`, `checkedAt`) is emitted after **every** check of one of the
  user's monitors (one event per check). JSON uses camelCase and string enums.
- **Reconnection:** SignalR's automatic reconnect + client jittered backoff; after each
  connect/reconnect the client re-fetches `/api/monitors/overview` or `/api/monitors/{id}/detail`
  to resync missed events. While disconnected the client falls back to the 15s REST polling.

---

## Monitoring engine behaviour (Task 3 — background, no REST endpoints)

- **Statuses:** `Pending` until the first check. Successful check below `SlowThresholdMs` (default
  2000 ms) → `Operational`; slow success or 1–2 consecutive failures → `Degraded`; 3 consecutive
  failures → `Down` and one incident opens. First success closes the incident, resets the failure
  streak, and sets `Operational` (or `Degraded` if still slow).
- **PingLogs:** each check saves `Timestamp`, `LatencyMs`, `StatusCode`, `Success`, `Error` (max
  500 chars) plus nullable `DnsMs`, `IcmpReachable` (informational only — ICMP never decides
  success) and `CertificateExpiresAt` (HTTPS certificate expiry, checked with `SslStream`).
- **SSRF:** only `http`/`https`; loopback, private, link-local, CGNAT/metadata and reserved
  addresses are rejected after DNS resolution and again at socket connection time, including every
  redirect hop.
- **Retention:** `PingLogs` older than 30 days (configurable) are deleted periodically.
- **Config:** `Monitoring__Enabled` (default `true`), `RequestTimeoutSeconds=10`,
  `MaxConcurrentChecks=10`, `SlowThresholdMs=2000`, `EnableIcmp=true`, `IcmpTimeoutMs=2000`,
  `MaxRedirects=5`, `LogRetentionDays=30`, `RetentionSweepMinutes=60`.
- **Exposed since Task 4:** `GET /api/monitors/overview` and `GET /api/monitors/{id}/detail` read
  `PingLogs` and `Incidents` for the logged-in user (see above).
- **Task 5:** each check publishes `monitorChecked` to its owner over SignalR; incident
  open/close queue alert deliveries off the monitoring loop (see Alerts above).

---

## Plans and limits (Task 9)

| Plan | Monitors | Minimum interval | Latency anomaly alerts |
|---|---|---|---|
| `Free` | 5 | 5 minutes (`300`s) | Not included |
| `Pro` | 50 | 30 seconds (`30`s) | Included |

- Incident alerts (email/Discord/Slack), public status pages and weekly PDF/PNG reports are
  available on both plans.
- Enforced in the backend (`MonitorService.PlanLimits` from the user's stored `plan`):
  creating a monitor beyond the plan maximum and creating/updating a monitor with an interval
  below the plan minimum return `400 { "error": "..." }`. `intervalSeconds` must still be within
  the global `30`–`86400` range. Deleting/re-creating is not restricted beyond the cap.
- Pro is assigned manually to the `Users.Plan` row for now; there is no checkout, payment or
  plan-change API endpoint. The frontend `/pricing` page reads `user.plan` and monitor usage from
  `GET /api/monitors/overview` only.
