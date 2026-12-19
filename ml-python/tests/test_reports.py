"""API tests for weekly report rendering (Task 8): auth, PDF/PNG output, validation."""

from __future__ import annotations

from datetime import date, timedelta

import pytest
from fastapi.testclient import TestClient

from app.main import app

INTERNAL_KEY = "test-internal-key-0123456789"
client = TestClient(app)

PDF_MAGIC = b"%PDF-"
PNG_MAGIC = b"\x89PNG\r\n\x1a\n"


@pytest.fixture(autouse=True)
def configured_key(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("ML_INTERNAL_API_KEY", INTERNAL_KEY)


def make_payload(
    *,
    report_format: str | None = None,
    monitors: list[dict[str, object]] | None = None,
) -> dict[str, object]:
    start = date(2026, 12, 13)
    if monitors is None:
        daily = []
        for offset in range(7):
            day = start + timedelta(days=offset)
            checks = 24 * (offset + 1)
            successes = checks - (offset % 2)
            daily.append(
                {
                    "date": day.isoformat(),
                    "checkCount": checks,
                    "successCount": successes,
                    "uptimePercent": round(successes * 100.0 / checks, 2),
                    "avgLatencyMs": 120.0 + offset * 5,
                }
            )
        monitors = [
            {
                "id": "mon-1",
                "name": "Main API",
                "url": "https://api.example.com/health",
                "checkCount": sum(entry["checkCount"] for entry in daily),
                "successCount": sum(entry["successCount"] for entry in daily),
                "failureCount": sum(
                    entry["checkCount"] - entry["successCount"] for entry in daily
                ),
                "uptimePercent": 98.5,
                "avgLatencyMs": 135.0,
                "daily": daily,
            }
        ]

    payload: dict[str, object] = {
        "weekStart": "2026-12-13T00:00:00Z",
        "weekEnd": "2026-12-19T12:00:00Z",
        "generatedAt": "2026-12-19T12:00:00Z",
        "monitors": monitors,
    }
    if report_format is not None:
        payload["format"] = report_format
    return payload


def post_report(payload: dict[str, object], key: str | None = INTERNAL_KEY):
    headers = {"X-Internal-Api-Key": key} if key is not None else {}
    return client.post("/reports/weekly", json=payload, headers=headers)


def test_reports_return_503_when_key_is_not_configured(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.delenv("ML_INTERNAL_API_KEY", raising=False)
    response = post_report(make_payload())
    assert response.status_code == 503


def test_reports_reject_missing_and_wrong_key() -> None:
    payload = make_payload()
    missing = post_report(payload, key=None)
    wrong = post_report(payload, key="not-the-key")
    assert missing.status_code == 401
    assert wrong.status_code == 401


def test_reports_default_to_pdf() -> None:
    response = post_report(make_payload())

    assert response.status_code == 200
    assert response.headers["content-type"].startswith("application/pdf")
    assert (
        response.headers["content-disposition"]
        == 'attachment; filename="pulseguard-weekly-report.pdf"'
    )
    assert response.content.startswith(PDF_MAGIC)
    assert len(response.content) > 1000


def test_reports_render_png_when_requested() -> None:
    response = post_report(make_payload(report_format="png"))

    assert response.status_code == 200
    assert response.headers["content-type"].startswith("image/png")
    assert (
        response.headers["content-disposition"]
        == 'attachment; filename="pulseguard-weekly-report.png"'
    )
    assert response.content.startswith(PNG_MAGIC)
    assert len(response.content) > 1000


def test_reports_accept_empty_monitor_list_and_missing_daily_values() -> None:
    empty = post_report(make_payload(monitors=[]))

    sparse_monitor = {
        "id": "mon-sparse",
        "name": "Sparse monitor",
        "url": "https://sparse.example.com",
        "checkCount": 0,
        "successCount": 0,
        "failureCount": 0,
        "uptimePercent": None,
        "avgLatencyMs": None,
        "daily": [],
    }
    sparse_png = post_report(make_payload(report_format="png", monitors=[sparse_monitor]))

    assert empty.status_code == 200
    assert empty.content.startswith(PDF_MAGIC)
    assert sparse_png.status_code == 200
    assert sparse_png.content.startswith(PNG_MAGIC)


def test_reports_reject_invalid_or_missing_fields() -> None:
    invalid_format = post_report(make_payload(report_format="csv"))
    missing_dates = client.post(
        "/reports/weekly",
        json={"format": "pdf", "monitors": []},
        headers={"X-Internal-Api-Key": INTERNAL_KEY},
    )
    bad_counts = make_payload()
    bad_counts["monitors"] = [
        {
            **make_payload()["monitors"][0],  # type: ignore[index]
            "checkCount": -1,
        }
    ]

    assert invalid_format.status_code == 422
    assert missing_dates.status_code == 422
    assert post_report(bad_counts).status_code == 422
