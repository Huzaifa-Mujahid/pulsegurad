"""API tests for the internal ML service (auth, health, anomaly detection)."""

from __future__ import annotations

from datetime import datetime, timedelta, timezone

import pytest
from fastapi.testclient import TestClient

from app.main import app

INTERNAL_KEY = "test-internal-key-0123456789"
BASE_TIME = datetime(2026, 12, 1, 12, 0, tzinfo=timezone.utc)

client = TestClient(app)


def make_points(
    values: list[float],
    *,
    start: datetime = BASE_TIME,
    success: bool | list[bool] = True,
) -> list[dict[str, object]]:
    points: list[dict[str, object]] = []
    for index, value in enumerate(values):
        points.append(
            {
                "timestamp": (start + timedelta(minutes=index)).isoformat(),
                "latencyMs": float(value),
                "success": success if isinstance(success, bool) else success[index],
            }
        )
    return points


def stable_values(count: int = 105) -> list[float]:
    # Deterministic jitter around 100 ms: no point is a real outlier. 105 = 15 full cycles, so the
    # mean is exactly 100 ms and the population standard deviation is exactly 2 ms.
    return [100.0 + (index % 7) - 3 for index in range(count)]


def post_detect(payload: dict[str, object], key: str = INTERNAL_KEY):
    return client.post(
        "/anomalies/detect",
        json=payload,
        headers={"X-Internal-Api-Key": key},
    )


@pytest.fixture(autouse=True)
def configured_key(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("ML_INTERNAL_API_KEY", INTERNAL_KEY)


def test_health_does_not_require_a_key(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.delenv("ML_INTERNAL_API_KEY", raising=False)
    response = client.get("/health")
    assert response.status_code == 200
    assert response.json() == {"status": "ok"}


def test_detect_returns_503_when_key_is_not_configured(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.delenv("ML_INTERNAL_API_KEY", raising=False)
    response = client.post(
        "/anomalies/detect",
        json={"monitorId": "monitor-1", "points": make_points(stable_values())},
    )
    assert response.status_code == 503


def test_detect_rejects_missing_and_wrong_key() -> None:
    payload = {"monitorId": "monitor-1", "points": make_points(stable_values())}

    missing = client.post("/anomalies/detect", json=payload)
    wrong = client.post(
        "/anomalies/detect",
        json=payload,
        headers={"X-Internal-Api-Key": "not-the-key"},
    )

    assert missing.status_code == 401
    assert wrong.status_code == 401


def test_detect_returns_camel_case_baseline_and_no_false_positives() -> None:
    response = post_detect({"monitorId": "monitor-1", "points": make_points(stable_values())})

    assert response.status_code == 200
    body = response.json()
    assert body["monitorId"] == "monitor-1"
    assert body["sufficientData"] is True
    assert body["method"] == "IsolationForest + z-score"
    assert body["totalPoints"] == 105
    assert body["anomalyCount"] == 0
    assert body["anomalies"] == []

    baseline = body["baseline"]
    assert baseline["count"] == 105
    assert baseline["meanMs"] == pytest.approx(100.0, abs=0.01)
    assert baseline["stdDevMs"] == pytest.approx(2.0, abs=0.01)
    assert baseline["medianMs"] == pytest.approx(100.0, abs=0.01)
    assert baseline["p95Ms"] == pytest.approx(103.0, abs=0.01)


def test_detect_reports_insufficient_data_without_calling_the_model() -> None:
    values = stable_values(19)
    response = post_detect({"monitorId": "new-monitor", "points": make_points(values)})

    assert response.status_code == 200
    body = response.json()
    assert body["sufficientData"] is False
    assert body["totalPoints"] == 19
    assert body["anomalyCount"] == 0
    assert body["anomalies"] == []
    assert body["baseline"]["count"] == 19


def test_detect_handles_no_points() -> None:
    response = post_detect({"monitorId": "empty-monitor", "points": []})

    assert response.status_code == 200
    body = response.json()
    assert body["sufficientData"] is False
    assert body["totalPoints"] == 0
    assert body["baseline"] == {
        "count": 0,
        "meanMs": None,
        "stdDevMs": None,
        "medianMs": None,
        "p95Ms": None,
    }


def test_detect_flags_a_latency_spike_and_ignores_failed_checks() -> None:
    values = stable_values(120)
    values[60] = 2500.0
    successes = [True] * 120
    points = make_points(values, success=successes)

    # Failed checks are not response latencies and must not change the baseline or be reported.
    failure_time = BASE_TIME + timedelta(minutes=500)
    points.extend(
        make_points([9000.0, 9001.0, 9002.0], start=failure_time, success=False)
    )

    response = post_detect({"monitorId": "monitor-spike", "points": points})

    assert response.status_code == 200
    body = response.json()
    assert body["sufficientData"] is True
    assert body["totalPoints"] == 120
    assert body["anomalyCount"] >= 1

    spike = next(a for a in body["anomalies"] if a["latencyMs"] == pytest.approx(2500.0))
    assert spike["zScore"] > 3
    assert spike["flaggedBy"] in ("both", "z_score")
    assert "σ" in spike["reason"]
    assert all(a["latencyMs"] < 9000 for a in body["anomalies"])


def test_detect_computes_population_baseline_statistics() -> None:
    values = [100.0] * 10 + [200.0] * 10
    response = post_detect({"monitorId": "monitor-baseline", "points": make_points(values)})

    body = response.json()
    baseline = body["baseline"]
    assert baseline["count"] == 20
    assert baseline["meanMs"] == pytest.approx(150.0)
    assert baseline["stdDevMs"] == pytest.approx(50.0)
    assert baseline["medianMs"] == pytest.approx(150.0)
    assert baseline["p95Ms"] == pytest.approx(200.0)


def test_detect_sorts_anomalies_by_timestamp() -> None:
    values = stable_values(120)
    values[10] = 4000.0
    values[100] = 5000.0
    points = make_points(values)

    body = post_detect({"monitorId": "monitor-order", "points": points}).json()

    timestamps = [anomaly["timestamp"] for anomaly in body["anomalies"]]
    assert timestamps == sorted(timestamps)
    assert body["anomalies"][0]["latencyMs"] == pytest.approx(4000.0)
    assert body["anomalies"][-1]["latencyMs"] == pytest.approx(5000.0)


def test_detect_respects_a_custom_z_threshold() -> None:
    values = stable_values(120)
    values[50] = 400.0
    payload = {
        "monitorId": "monitor-threshold",
        "points": make_points(values),
        "zThreshold": 10.0,
    }

    body = post_detect(payload).json()

    # 400 ms is ~150σ above this baseline, so even a 10σ threshold must flag it.
    assert any(a["latencyMs"] == pytest.approx(400.0) for a in body["anomalies"])
