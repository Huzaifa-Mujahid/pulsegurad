"""FastAPI entry point for the internal PulseGuard ML service.

Run locally (from ``ml-python/``)::

    python -m uvicorn app.main:app --host 127.0.0.1 --port 8000

Endpoints:

- ``GET /health`` — unauthenticated liveness probe.
- ``POST /anomalies/detect`` — requires ``X-Internal-Api-Key`` matching ``ML_INTERNAL_API_KEY``.
"""

from __future__ import annotations

import secrets

from fastapi import FastAPI, Header, HTTPException, status

from .anomaly import detect_anomalies
from .config import get_internal_api_key
from .schemas import DetectRequest, DetectResponse

app = FastAPI(
    title="PulseGuard ML Service",
    version="1.0.0",
    description="Internal latency anomaly detection (Task 7). Not exposed to the internet.",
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
