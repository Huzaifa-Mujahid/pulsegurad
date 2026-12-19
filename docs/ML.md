# PulseGuard — ML service (Task 7: anomaly detection)

The ML service is a small internal **FastAPI** app in `ml-python/`. It scores recent latency
samples for one monitor and returns the unusual points. It is never exposed to the internet:
every request (except `/health`) must carry the shared internal API key.

Task 8 (weekly PDF/PNG reports with Matplotlib) will add endpoints to the same service.

## 1. Layout

```
ml-python/
  app/
    __init__.py
    config.py       # ML_INTERNAL_API_KEY / host / port from the environment
    schemas.py      # Pydantic request/response models (camelCase aliases)
    anomaly.py      # Pandas/NumPy cleaning + IsolationForest + z-score baseline
    main.py         # FastAPI app: GET /health, POST /anomalies/detect
  tests/
    test_api.py     # auth, health, insufficient data, spikes, baseline maths, ordering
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
# or: $env:Ml__ServiceUrl / $env:Ml__InternalApiKey / $env:Ml__TimeoutSeconds
```

Leave both blank to disable anomaly detection. The backend then answers
`GET /api/monitors/{id}/anomalies` with `available: false` and never calls the service.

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

## 5. Backend integration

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
- The internal key is never logged or returned by the API.

## 6. Tests

```powershell
cd ml-python
python -m pytest -q          # → 10 passed

cd ..
$env:PATH = "C:\Users\ST\.dotnet10;" + $env:PATH
dotnet test backend-csharp   # → 235 passed, 0 failed
```

The Python tests cover: `/health` without a key, 503 when the key is unconfigured, 401 for a
missing/wrong key, camelCase response fields, baseline statistics, insufficient data, no false
positives on stable data, spike detection, failed-check exclusion, anomaly ordering and a custom
z-threshold. Backend tests cover the fake ML client result mapping, window filtering, foreign
monitor `404`, invalid `hours` `400`, auth `401`, unavailable/failing ML fallback (`200`,
`available: false`) and the HTTP client (URL, key header, camelCase JSON, non-2xx and bad JSON).

## 7. Limits and next steps

- The service is stateless and keeps no history; the backend sends the window on every request.
- It needs at least 20 successful checks per monitor, so brand-new monitors get no warnings.
- Anomaly **alerts** (email/Discord/Slack) and periodic background scanning are not wired yet;
  the plan table reserves anomaly alerts for Pro. Task 8 adds weekly reports (Matplotlib →
  PDF/PNG) to this service and a backend report endpoint.
- Never commit `ML_INTERNAL_API_KEY` or `.env`; the service is internal-only and should not be
  exposed through the public reverse proxy.
