# PulseGuard — Backend API (Tasks 1–3)

> Every endpoint is under `/api`. JSON bodies use **camelCase**. All timestamps are **UTC**
> (ISO-8601, e.g. `2026-12-16T10:15:30.1234567+00:00`).
> Enums (`plan`, `status`) are serialized as **strings**. Task 3 added the monitoring engine but
> **no new REST endpoints**.

## Conventions

- **Base URL (local):** `http://localhost:5080`
- **Auth header:** `Authorization: Bearer <jwt>` on every protected endpoint.
- **JWT claims:** `sub` (user id), `email`, `plan`, `jti`; signed with HS256; default lifetime 7 days.
- **Error shape:**
  ```json
  { "error": "Human readable message." }
  ```
- **Validation errors** return `400` with the same shape. Missing/invalid/expired JWT returns `401`.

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
- **Not yet exposed:** there is no REST endpoint yet to read a monitor's recent logs/incidents
  (Task 4 frontend can add one if needed) and no alerts/SignalR yet (Task 5).

---

## Planned endpoints (later tasks, not implemented yet)

- Task 4: dashboard/monitor-detail read endpoints if needed (e.g. recent ping logs + incidents),
  scoped to the logged-in user.
- Task 5: `PUT /api/alerts/settings`, `POST /api/alerts/test`, `GET /api/alerts/settings`; SignalR hub.
- Task 6: `GET /api/monitors/search?q=...`, public `GET /api/status/{slug}`.
- Task 7–8: ML anomaly endpoints via backend, `GET /api/reports/weekly?format=pdf|png`.
