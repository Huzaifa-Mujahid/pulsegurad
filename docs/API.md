# PulseGuard — Backend API (Tasks 1–4)

> Every endpoint is under `/api`. JSON bodies use **camelCase**. All timestamps are **UTC**
> (ISO-8601, e.g. `2026-12-16T10:15:30.1234567+00:00`).
> Enums (`plan`, `status`) are serialized as **strings**. Task 3 added the monitoring engine;
> Task 4 added the dashboard/detail read endpoints and CORS for the React frontend.

## Conventions

- **Base URL (local):** `http://localhost:5080`
- **Auth header:** `Authorization: Bearer <jwt>` on every protected endpoint.
- **JWT claims:** `sub` (user id), `email`, `plan`, `jti`; signed with HS256; default lifetime 7 days.
- **Error shape:**
  ```json
  { "error": "Human readable message." }
  ```
- **Validation errors** return `400` with the same shape. Missing/invalid/expired JWT returns `401`.
- **CORS:** the API allows the origins configured in `Cors:AllowedOrigins` (appsettings defaults:
  `http://localhost:5173` and `http://localhost:4173`; override with `Cors__AllowedOrigins__0`, etc.).
  Any method/header is allowed for those origins (needed for `Authorization` and JSON bodies).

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

**AuthResponse**
```json
{
  "token": "<jwt>",
  "expiresAt": "2026-12-23T10:15:30.1234567+00:00",
  "user": { "...": "UserResponse" }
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
  "createdAt": "2026-12-16T10:20:00.0000000+00:00"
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

### `POST /api/auth/register`
Creates a new account with `plan = Free` and returns a JWT (auto sign-in).
Email is trimmed and lowercased before saving. Password is hashed (PBKDF2 via ASP.NET Core Identity `PasswordHasher`).

**Request**
```json
{ "email": "huzaifa.offcial.dev@gmail.com", "password": "at-least-8-chars" }
```
Validation: valid email (max 320 chars), password 8–128 chars.

| Status | Meaning |
|---|---|
| `201 Created` | `AuthResponse` |
| `400 Bad Request` | Invalid email/password format or missing field |
| `409 Conflict` | Email already registered (`{ "error": "An account with this email already exists." }`) |

### `POST /api/auth/login`
Verifies email + password and returns a fresh JWT.

**Request**
```json
{ "email": "huzaifa.offcial.dev@gmail.com", "password": "at-least-8-chars" }
```

| Status | Meaning |
|---|---|
| `200 OK` | `AuthResponse` |
| `400 Bad Request` | Missing field |
| `401 Unauthorized` | `{ "error": "Invalid email or password." }` |

### `GET /api/auth/me` 🔒
Returns the logged-in user.

| Status | Meaning |
|---|---|
| `200 OK` | `UserResponse` |
| `401 Unauthorized` | Missing/invalid/expired token |

---

## Monitors 🔒

All monitor endpoints require a valid JWT and are **scoped to the logged-in user**. A monitor owned by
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
  "isPublic": false
}
```
| Field | Rules |
|---|---|
| `name` | Required, trimmed, 1–120 chars |
| `url` | Required, absolute `http://` or `https://` URL, max 2048 chars (host required) |
| `intervalSeconds` | Optional, default `300`, range `30`–`86400` |
| `isPublic` | Optional, default `false` |

| Status | Meaning |
|---|---|
| `201 Created` | `MonitorResponse`; `Location: /api/monitors/{id}` |
| `400 Bad Request` | Validation failed |

> Plan limits (Free = 5 monitors / min 300s, Pro = 50 monitors / min 30s) are enforced in Task 9.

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
  `PingLogs` and `Incidents` for the logged-in user (see above). Alerts/SignalR are not implemented
  yet (Task 5).

---

## Planned endpoints (later tasks, not implemented yet)

- Task 5: `PUT /api/alerts/settings`, `POST /api/alerts/test`, `GET /api/alerts/settings`; SignalR hub.
- Task 6: `GET /api/monitors/search?q=...`, public `GET /api/status/{slug}`.
- Task 7–8: ML anomaly endpoints via backend, `GET /api/reports/weekly?format=pdf|png`.
