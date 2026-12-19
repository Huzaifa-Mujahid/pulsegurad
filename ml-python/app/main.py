"""FastAPI entry point for the internal PulseGuard ML service.

Run locally (from ``ml-python/``)::

    python -m uvicorn app.main:app --host 127.0.0.1 --port 8000

Endpoints:

- ``GET /health`` — unauthenticated liveness probe.
- ``POST /anomalies/detect`` — requires ``X-Internal-Api-Key`` matching ``ML_INTERNAL_API_KEY``.
- ``POST /reports/weekly`` — same internal key; renders a weekly rollup to PDF or PNG.
"""

from __future__ import annotations

import secrets

from fastapi import FastAPI, Header, HTTPException, Response, status

from .anomaly import detect_anomalies
from .config import get_internal_api_key
from .reports import render_weekly_report
from .schemas import DetectRequest, DetectResponse, WeeklyReportRequest

app = FastAPI(
    title="PulseGuard ML Service",
    version="1.0.0",
    description="Internal anomaly detection and weekly reports (Tasks 7-8). Not exposed to the internet.",
)


@app.get("/health")
def health() -> dict[str, str]:
    """Liveness probe used by Docker/compose and the C# backend; no API key needed."""
    return {"status": "ok"}


@app.post("/anomalies/detect", response_model=DetectResponse)
def detect(
    request: DetectRequest,
    x_internal_api_key: str | None = Header(default=None, alias="X-Internal-Api-Key"),
) -> DetectResponse:
    """Detects latency anomalies for one monitor's recent checks."""
    expected_key = get_internal_api_key()
    if not expected_key:
        # Fail closed: an unconfigured key must never mean "open to everyone".
        raise HTTPException(
            status_code=status.HTTP_503_SERVICE_UNAVAILABLE,
            detail="ML_INTERNAL_API_KEY is not configured on the ML service.",
        )

    if not x_internal_api_key or not secrets.compare_digest(x_internal_api_key, expected_key):
        raise HTTPException(
            status_code=status.HTTP_401_UNAUTHORIZED,
            detail="Invalid or missing internal API key.",
        )

    return detect_anomalies(request)


def _require_internal_key(provided_key: str | None) -> None:
    """Fail closed: unconfigured key is 503, missing/wrong key is 401."""
    expected_key = get_internal_api_key()
    if not expected_key:
        raise HTTPException(
            status_code=status.HTTP_503_SERVICE_UNAVAILABLE,
            detail="ML_INTERNAL_API_KEY is not configured on the ML service.",
        )

    if not provided_key or not secrets.compare_digest(provided_key, expected_key):
        raise HTTPException(
            status_code=status.HTTP_401_UNAUTHORIZED,
            detail="Invalid or missing internal API key.",
        )


@app.post("/reports/weekly")
def weekly_report(
    request: WeeklyReportRequest,
    x_internal_api_key: str | None = Header(default=None, alias="X-Internal-Api-Key"),
) -> Response:
    """Renders a backend-built weekly rollup as a downloadable PDF or PNG."""
    _require_internal_key(x_internal_api_key)
    content = render_weekly_report(request)
    media_type = "image/png" if request.report_format == "png" else "application/pdf"
    filename = f"pulseguard-weekly-report.{request.report_format}"
    return Response(
        content=content,
        media_type=media_type,
        headers={"Content-Disposition": f'attachment; filename="{filename}"'},
    )
