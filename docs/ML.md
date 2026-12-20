# PulseGuard — ML service (Tasks 7–8: anomaly detection + weekly reports)

The ML service is a small internal **FastAPI** app in `ml-python/`. Task 7 scores recent latency
samples for one monitor and returns the unusual points; Task 8 renders weekly uptime and
response-time reports as PDF/PNG. It is never exposed to the internet: every request (except
`/health`) must carry the shared internal API key.

## 1. Layout

```
ml-python/
  app/
    __init__.py
    config.py       # ML_INTERNAL_API_KEY / host / port from the environment
    schemas.py      # Pydantic request/response models (camelCase aliases)
    anomaly.py      # Pandas/NumPy cleaning + IsolationForest + z-score baseline
    reports.py      # Matplotlib weekly report renderer (PDF multi-page / PNG summary)
    main.py         # FastAPI app: GET /health, POST /anomalies/detect, POST /reports/weekly
  tests/
    test_api.py     # Task 7: auth, health, insufficient data, spikes, baseline maths, ordering
    test_reports.py # Task 8: report auth, PDF/PNG output, validation
  requirements.txt
  pytest.ini
```

## 2. Run it

```powershell
cd ml-python

# optional virtual environment
python -m venv .venv
.\.venv\Scripts\Activate.ps1
python -m pip install -r requirements.txt

# same value on the ML service and the C# backend; never commit it
$env:ML_INTERNAL_API_KEY = "change-me-internal-key"

python -m uvicorn app.main:app --host 127.0.0.1 --port 8000
```

Backend configuration (either style works):

```powershell
$env:ML_SERVICE_URL = "http://localhost:8000"
$env:ML_INTERNAL_API_KEY = "change-me-internal-key"
# or: $env:Ml__ServiceUrl / $env:Ml__InternalApiKey / $env:Ml__TimeoutSeconds / $env:Ml__ReportTimeoutSeconds
```

Leave both blank to disable the ML features. The backend then answers
`GET /api/monitors/{id}/anomalies` with `available: false`, `GET /api/reports/weekly` with
`503 { "error": "..." }` and never calls the service.

Health check (no key):

```powershell
Invoke-RestMethod http://localhost:8000/health
# { "status": "ok" }
```

## 3. API

### `POST /anomalies/detect`

Headers: `X-Internal-Api-Key: <ML_INTERNAL_API_KEY>`.

| Status | Meaning |
|---|---|
| `200 OK` | Detection result (`DetectResponse`) |
| `401 Unauthorized` | Missing or wrong key |
| `503 Service Unavailable` | `ML_INTERNAL_API_KEY` is not set on the ML service (fail closed) |

Request (the C# backend sends camelCase):

```json
{
  "monitorId": "8b1d2c3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e",
  "monitorName": "Zoverex Production API",
  "zThreshold": 3.0,
  "points": [
    { "timestamp": "2026-12-17T15:29:00+00:00", "latencyMs": 155, "success": true },
    { "timestamp": "2026-12-17T15:30:00+00:00", "latencyMs": 950, "success": true },
    { "timestamp": "2026-12-17T15:31:00+00:00", "latencyMs": 0, "success": false }
  ]
}
```

- `points` may contain failed checks; only `success = true` samples are analysed.
- `contamination` is optional (`0.01`–`0.5`). When omitted, scikit-learn's `"auto"` threshold is
  used so stable data does not get a forced 5% anomaly rate.
- `zThreshold` defaults to `3.0`.

Response:

```json
{
  "monitorId": "8b1d2c3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e",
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
      "timestamp": "2026-12-17T15:30:00Z",
      "latencyMs": 950.0,
      "score": 0.21,
      "zScore": 43.09,
      "flaggedBy": "both",
      "reason": "Latency 950 ms is 43.09σ from the baseline mean of 157 ms."
    }
  ]
}
```

### `POST /reports/weekly` (Task 8)

Headers: `X-Internal-Api-Key: <ML_INTERNAL_API_KEY>` (same fail-closed check as anomaly detection).

Request (camelCase; built by the C# backend from the user's own monitors/logs):

```json
{
  "format": "pdf",
  "weekStart": "2026-12-13T00:00:00+00:00",
  "weekEnd": "2026-12-19T12:00:00+00:00",
  "generatedAt": "2026-12-19T12:00:00+00:00",
  "monitors": [
    {
      "id": "8b1d2c3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e",
      "name": "Zoverex Production API",
      "url": "https://api.zoverex.com/health",
      "checkCount": 48,
      "successCount": 47,
      "failureCount": 1,
      "uptimePercent": 97.92,
      "avgLatencyMs": 157.2,
      "daily": [
        {
          "date": "2026-12-19",
          "checkCount": 12,
          "successCount": 12,
          "uptimePercent": 100.0,
          "avgLatencyMs": 151.3
        }
      ]
    }
  ]
}
```

- `format` is `"pdf"` or `"png"` (defaults to `"pdf"`); any other value fails validation (`422`).
- Each monitor has up to 31 daily rows (`date` = UTC `yyyy-MM-dd`); the backend sends 7 days.
  Days without checks carry `checkCount: 0` and `null` metrics. `monitors` may be empty (valid
  empty report).
- Successful requests return **binary file bytes**, not JSON:
  - `Content-Type: application/pdf` or `image/png`
  - `Content-Disposition: attachment; filename="pulseguard-weekly-report.{pdf|png}"`

| Status | Meaning |
|---|---|
| `200 OK` | Rendered PDF or PNG bytes |
| `401 Unauthorized` | Missing or wrong key |
| `422 Unprocessable Entity` | Invalid payload (bad `format`, missing dates, negative counts) |
| `503 Service Unavailable` | `ML_INTERNAL_API_KEY` is not set on the ML service (fail closed) |

## 4. Algorithm

1. **Clean with Pandas.** Build a frame from the points, keep `success == true` rows and drop
   missing latencies. `totalPoints` is the number of usable samples.
2. **Baseline with NumPy.** Mean, population standard deviation, median and p95 over the successful
   samples. These are returned as `baseline` even when there is not enough data.
3. **Require history.** At least **20** successful checks (`MIN_DATA_POINTS`) are needed before
   anomalies are reported. New monitors get `sufficientData: false`, an empty anomaly list and no
   error.
4. **IsolationForest.** `IsolationForest(n_estimators=100, random_state=42, contamination="auto")`
   is fit on the latency values (reshaped to one feature). `score = -score_samples` (higher means
   more unusual); `predict == -1` marks an isolation-forest outlier.
5. **z-score baseline.** `z = (latency - mean) / std` (population std; `z = 0` when std is `0`).
6. **Combine conservatively.**
   - `|z| > zThreshold` (default 3σ) is always reported;
   - an IsolationForest outlier is only reported when `|z| >= 2.0`, which removes the arbitrary
     false positives a fixed contamination rate would create on stable traffic.
   - `flaggedBy`: `"both"` when both signals fired, `"isolation_forest"` when only the forest fired,
     `"z_score"` when only the z-score fired.
7. Results are sorted by timestamp (oldest first). The method string is
   `"IsolationForest + z-score"`.

The model detects **unusual latency**. It does not predict outages or crashes.

## 5. Weekly report rendering

`app/reports.py` renders the backend's compact rollup with Matplotlib using explicit `Figure`
objects (no pyplot global state, safe in FastAPI's thread pool). The palette matches PulseGuard's
monochrome design (ink `#18181B`, hairline greys, white background, DejaVu Sans).

- **Data helpers:** Pandas aggregates monitor daily rows into one series (checks/successes summed,
  latency weighted by successful-check count) for the summary charts; per-monitor charts read
  each monitor's own daily rows. Missing days render as empty bars/gaps.
- **Summary page** (used as the single PNG image and the first PDF page):
  - header with week range (`weekStart`–`weekEnd`) and generated time (UTC);
  - overall stats: monitors, uptime (2-decimal rollup shown to 1 decimal), average response time
    (successful checks only), total checks;
  - aggregate daily uptime bar chart (`0–100%`, value labels) and aggregate daily average
    response-time line chart (ms, value labels);
  - monitor table capped at **10 rows** (name, URL, uptime, avg response, checks, failures) with a
    `+ N more monitor(s)` note when there are more; empty monitors render an empty-state message.
- **PDF (`format = "pdf"`):** the summary page, then **one page per monitor** with its stats and
  its own daily uptime/latency charts, monitor id and footer.
- **PNG (`format = "png"`):** the summary page only at 150 DPI (`~1240 × 1754` px).
- Empty data is handled gracefully: no monitors, no checks, and missing/null daily metrics all
  render placeholder text instead of errors.

The backend builds the rollup in `WeeklyReportService` (user-scoped; trailing 7 UTC days including
today; uptime over all checks with 2 decimals; average latency over successful checks only with 1
decimal; monitor rows ordered oldest first). A check with `Success = false` still counts in
`checkCount`/`failureCount`/uptime but never contributes to `avgLatencyMs`.

## 6. Backend integration

- `MlOptions` (`Services/MlOptions.cs`) binds `Ml:ServiceUrl` / `Ml:InternalApiKey` /
  `Ml:TimeoutSeconds`, with raw env fallbacks `ML_SERVICE_URL` / `ML_INTERNAL_API_KEY`. The key is
  required together with the URL; otherwise the feature is treated as disabled.
- `MlAnomalyClient` posts to `{ServiceUrl}/anomalies/detect` with the key header, a **5 second**
  default timeout and no retries. Unconfigured/timeout/non-2xx/bad JSON all return `null`.
- `MlAnomalyService` checks monitor ownership (foreign → `404`), loads the user-scoped `PingLogs`
  window (same SQLite-safe cutoff as the insights service), sends at most the newest **5,000**
  checks and maps the result.
- `GET /api/monitors/{id}/anomalies?hours=24` returns `200 OK` with `available: false` when the ML
  service is unavailable, so the dashboard never breaks because the Python service is down.
- **Reports (Task 8):** `MlReportClient` (`IMlReportClient`, named HttpClient `"MlReports"`) posts
  to `{ServiceUrl}/reports/weekly` with the key header and a **20 second** default timeout
  (`Ml:ReportTimeoutSeconds`, clamped 1–120; `MlOptions.ReportTimeout`). Unconfigured, timeout,
  non-2xx, transport error or empty body all return `null`.
- `WeeklyReportService` loads the user's monitors (oldest first, max 200), reads `PingLogs` since
  00:00 UTC six days ago using the same SQLite-safe cutoff + in-memory UTC recheck, windows to
  `[weekStart, now]`, builds 7 daily buckets per monitor, and calls the report client. Foreign
  users' monitors/logs and out-of-window checks are excluded. A `null`/empty render returns `null`,
  which `ReportsController` maps to `503` with a safe error message.
- `GET /api/reports/weekly?format=pdf|png` (`Controllers/ReportsController.cs`, `[Authorize]`,
  `format` defaults to `pdf`, case-insensitive/trimmed, invalid → `400`) returns the file with
  `Content-Type` from the ML response (fallback by format) and an attachment filename
  `pulseguard-weekly-report-YYYY-MM-DD.{ext}`. Reports are available to any authenticated plan.
- `Program.cs` registers `MlOptions` (shared with anomalies), the `"MlReports"` named HttpClient,
  `IMlReportClient` and `WeeklyReportService`.
- The internal key is never logged or returned by the API.

## 7. Tests

```powershell
cd ml-python
python -m pytest -q          # → 16 passed

cd ..
$env:PATH = "C:\Users\ST\.dotnet10;" + $env:PATH
dotnet test backend-csharp   # → 253 passed, 0 failed
```

The Python tests cover: `/health` without a key, 503 when the key is unconfigured, 401 for a
missing/wrong key, camelCase response fields, baseline statistics, insufficient data, no false
positives on stable data, spike detection, failed-check exclusion, anomaly ordering, a custom
z-threshold, and (Task 8) report auth/503/key errors, default PDF bytes with `application/pdf` +
attachment disposition, PNG bytes with `image/png`, empty monitor lists and sparse/null daily
metrics, and 422 validation for bad formats/counts/missing dates. Backend tests cover the fake ML
client result mapping, window filtering, foreign monitor `404`, invalid `hours` `400`, auth `401`,
unavailable/failing ML fallback (`200`, `available: false`), the anomaly HTTP client (URL, key
header, camelCase JSON, non-2xx and bad JSON), and (Task 8) the report HTTP client
(unconfigured no-call, camelCase rollup JSON, key header, binary + content-type parsing, fallback
content type, non-2xx/empty/HTTP error/timeout `null`, caller cancellation, timeout clamp) plus
the report API (default PDF, PNG case-insensitivity, user-scoped 7-day rollup values, old-log and
foreign-user exclusion, no monitors, `400` invalid format, `503` unavailable/throwing/empty body,
`401` auth).

## 8. Limits and next steps

- The service is stateless and keeps no history; the backend sends the window/rollup on every
  request.
- Anomaly detection needs at least 20 successful checks per monitor, so brand-new monitors get no
  warnings.
- Reports are rendered synchronously per request (typically well under the 20s timeout for a
  user's monitor count; users can create unlimited monitors). When the ML service is
  unavailable reports return `503` — nothing is cached or queued.
- Anomaly **alerts** (email on anomaly) and periodic background scanning are not wired yet; every
  authenticated user can use anomaly detection and weekly reports (no plan restrictions).
- Never commit `ML_INTERNAL_API_KEY` or `.env`; the service is internal-only and should not be
  exposed through the public reverse proxy.
