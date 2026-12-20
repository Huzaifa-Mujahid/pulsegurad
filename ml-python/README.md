# PulseGuard ML Service

Internal Python FastAPI service for PulseGuard. It is never exposed to the internet; every request
except `GET /health` needs the shared internal API key (`ML_INTERNAL_API_KEY`).

- **Task 8 (done):** weekly uptime and response-time reports (Matplotlib → PDF/PNG), built from
  the backend's user-scoped weekly rollup.

> Anomaly detection (Task 7, scikit-learn IsolationForest) was removed from the app; this service
> now only renders weekly reports.

Full algorithm, API contract and backend integration: [`../docs/ML.md`](../docs/ML.md).

## Run locally

```powershell
cd ml-python
python -m pip install -r requirements.txt

# same value on the ML service and the C# backend; never commit it
$env:ML_INTERNAL_API_KEY = "change-me-internal-key"

python -m uvicorn app.main:app --host 127.0.0.1 --port 8000
```

On the C# API side set `ML_SERVICE_URL` (e.g. `http://localhost:8000`, as in `.env.example`) and
the same `ML_INTERNAL_API_KEY` (or the `Ml__ServiceUrl` / `Ml__InternalApiKey` configuration
keys). Leave them blank to disable reports; monitoring keeps working and the weekly report
endpoint returns `503`.

## Endpoints

| Method | Path | Auth | Purpose |
|---|---|---|---|
| `GET` | `/health` | none | Liveness probe |
| `POST` | `/reports/weekly` | `X-Internal-Api-Key` | Render a weekly rollup to PDF or PNG |

`POST /reports/weekly` returns `401` for a missing/wrong key and `503` when
`ML_INTERNAL_API_KEY` is not configured on the service. It returns the file bytes with
`Content-Type: application/pdf` or `image/png`, `Content-Disposition: attachment;
filename="pulseguard-weekly-report.{pdf|png}"`; an unknown `format` is `422`. See `docs/ML.md`
for request/response shapes.

## Tests

```powershell
cd ml-python
python -m pytest -q       # → 6 passed
```
