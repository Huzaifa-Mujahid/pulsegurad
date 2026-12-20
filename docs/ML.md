# PulseGuard — ML service (Task 8: weekly PDF/PNG reports)

The ML service is a small internal **FastAPI** app in `ml-python/`. It renders weekly uptime and
response-time reports as PDF/PNG from the backend's user-scoped weekly rollup. It is never exposed
to the internet: every request (except `/health`) must carry the shared internal API key.

> Anomaly detection (Task 7, scikit-learn `IsolationForest` + z-score) was removed from the app.
> The service now only renders weekly reports and no longer depends on scikit-learn.

## 1. Layout

```
ml-python/
  app/
    __init__.py
    config.py       # ML_INTERNAL_API_KEY / host / port from the environment
    schemas.py      # Pydantic request/response models (camelCase aliases)
    reports.py      # Matplotlib weekly report renderer (PDF multi-page / PNG summary)
    main.py         # FastAPI app: GET /health, POST /reports/weekly
  tests/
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
# or: $env:Ml__ServiceUrl / $env:Ml__InternalApiKey / $env:Ml__ReportTimeoutSeconds
```

Leave both blank to disable reports. The backend then answers `GET /api/reports/weekly` with
`503 { "error": "..." }` and never calls the service; monitoring and all other features keep
working.

Health check (no key):

```powershell
Invoke-RestMethod http://localhost:8000/health
# { "status": "ok" }
```

## 3. API

### `POST /reports/weekly` (Task 8)

Headers: `X-Internal-Api-Key: <ML_INTERNAL_API_KEY>` (fail-closed check: unconfigured key on the
service is `503`, missing/wrong key is `401`).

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

## 4. Weekly report rendering

`app/reports.py` renders the backend's compact rollup with Matplotlib using explicit `Figure`
objects (no pyplot global state, safe in FastAPI's thread pool). The palette matches PulseGuard's
monochrome design (ink `#18181B`, hairline greys, white background, DejaVu Sans).

- **Data helpers:** Pandas aggregates monitor daily rows into one series (checks/successes summed,
  latency weighted by successful-check count) for the summary charts; per-monitor charts read
  each monitor's own daily rows. Missing days render as empty bars/gaps. NumPy is used for the
  chart coordinate arrays.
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

## 5. Backend integration

- `MlOptions` (`Services/MlOptions.cs`) binds `Ml:ServiceUrl` / `Ml:InternalApiKey` /
  `Ml:ReportTimeoutSeconds`, with raw env fallbacks `ML_SERVICE_URL` / `ML_INTERNAL_API_KEY`. The
  key is required together with the URL; otherwise the feature is treated as disabled.
- `MlReportClient` (`IMlReportClient`, named HttpClient `"MlReports"`) posts to
  `{ServiceUrl}/reports/weekly` with the key header and a **20 second** default timeout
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
  `pulseguard-weekly-report-YYYY-MM-DD.{ext}`. Reports are available to any authenticated user
  (no plan restrictions).
- `Program.cs` registers `MlOptions`, the `"MlReports"` named HttpClient, `IMlReportClient` and
  `WeeklyReportService`.
- The internal key is never logged or returned by the API.

## 6. Tests

```powershell
cd ml-python
python -m pytest -q          # → 6 passed

cd ..
$env:PATH = "C:\Users\ST\.dotnet10;" + $env:PATH
dotnet test backend-csharp   # → 181 passed, 0 failed
```

The Python tests cover: 503 when the key is unconfigured, 401 for a missing/wrong key, default PDF
bytes with `application/pdf` + attachment disposition, PNG bytes with `image/png`, empty monitor
lists and sparse/null daily metrics, and 422 validation for bad formats/counts/missing dates.
Backend tests cover the report HTTP client (unconfigured no-call, camelCase rollup JSON, key
header, binary + content-type parsing, fallback content type, non-2xx/empty/HTTP error/timeout
`null`, caller cancellation, timeout clamp) plus the report API (default PDF, PNG
case-insensitivity, user-scoped 7-day rollup values, old-log and foreign-user exclusion, no
monitors, `400` invalid format, `503` unavailable/throwing/empty body, `401` auth).

## 7. Limits and next steps

- The service is stateless and keeps no history; the backend sends the rollup on every request.
- Reports are rendered synchronously per request (typically well under the 20s timeout for a
  user's monitor count; users can create unlimited monitors). When the ML service is unavailable
  reports return `503` — nothing is cached or queued.
- The frontend `/reports` page shows a demo weekly report with PDF/PNG downloads from static
  assets in `frontend/public/reports/`; it does not depend on the live ML service.
- Never commit `ML_INTERNAL_API_KEY` or `.env`; the service is internal-only and should not be
  exposed through the public reverse proxy.
