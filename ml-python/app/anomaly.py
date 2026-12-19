"""Latency anomaly detection: Pandas/NumPy cleaning, IsolationForest scoring, z-score baseline.

Only successful checks are analysed (a timeout's latency is not a response time). A monitor needs
at least ``MIN_DATA_POINTS`` successful checks before the model is allowed to report anomalies, so
brand-new monitors do not produce noise.

The two signals are combined conservatively:

- a z-score above ``zThreshold`` (default 3σ from the baseline mean) is always reported;
- an IsolationForest outlier is only reported when its z-score is at least ``FOREST_MIN_Z``, which
  removes the arbitrary false positives a fixed contamination rate would create on stable data.

``flaggedBy`` tells the caller which signal(s) fired: ``both``, ``isolation_forest`` or ``z_score``.
"""

from __future__ import annotations

from datetime import datetime, timezone

import numpy as np
import pandas as pd
from sklearn.ensemble import IsolationForest

from .schemas import AnomalyOut, BaselineOut, DetectRequest, DetectResponse

MIN_DATA_POINTS = 20
FOREST_MIN_Z = 2.0
FOREST_ESTIMATORS = 100
FOREST_RANDOM_STATE = 42
METHOD = "IsolationForest + z-score"


def detect_anomalies(request: DetectRequest) -> DetectResponse:
    """Runs anomaly detection for one monitor's latency points and returns the wire response."""
    frame = pd.DataFrame(
        {
            "timestamp": [point.timestamp for point in request.points],
            "latency_ms": [float(point.latency_ms) for point in request.points],
            "success": [bool(point.success) for point in request.points],
        }
    )

    if frame.empty:
        valid = frame
    else:
        # Failed checks (timeouts/errors) are not response latencies; keep successes only.
        valid = frame[frame["success"] & frame["latency_ms"].notna()].copy()

    baseline = _baseline(valid)
    total_points = int(len(valid))

    if total_points < MIN_DATA_POINTS:
        return DetectResponse(
            monitorId=request.monitor_id,
            sufficientData=False,
            method=METHOD,
            totalPoints=total_points,
            anomalyCount=0,
            baseline=baseline,
            anomalies=[],
        )

    values = valid["latency_ms"].to_numpy(dtype=float)
    mean = float(np.mean(values))
    std = float(np.std(values))
    z_scores = np.zeros_like(values) if std <= 0 else (values - mean) / std

    forest = IsolationForest(
        n_estimators=FOREST_ESTIMATORS,
        contamination=request.contamination if request.contamination is not None else "auto",
        random_state=FOREST_RANDOM_STATE,
    )
    predictions = forest.fit_predict(values.reshape(-1, 1))
    scores = -forest.score_samples(values.reshape(-1, 1))

    anomalies: list[AnomalyOut] = []
    for timestamp, latency, prediction, score, z_score in zip(
        valid["timestamp"], values, predictions, scores, z_scores
    ):
        forest_flag = bool(prediction == -1)
        z_flag = bool(abs(z_score) > request.z_threshold)
        if not z_flag and not (forest_flag and abs(z_score) >= FOREST_MIN_Z):
            continue

        if z_flag and forest_flag:
            flagged_by = "both"
        elif forest_flag:
            flagged_by = "isolation_forest"
        else:
            flagged_by = "z_score"

        anomalies.append(
            AnomalyOut(
                timestamp=_as_utc(timestamp),
                latencyMs=round(float(latency), 2),
                score=round(float(score), 4),
                zScore=round(float(z_score), 2),
                flaggedBy=flagged_by,
                reason=_reason(flagged_by, float(latency), float(z_score), mean, float(score)),
            )
        )

    anomalies.sort(key=lambda anomaly: anomaly.timestamp)

    return DetectResponse(
        monitorId=request.monitor_id,
        sufficientData=True,
        method=METHOD,
        totalPoints=total_points,
        anomalyCount=len(anomalies),
        baseline=baseline,
        anomalies=anomalies,
    )


def _baseline(valid: pd.DataFrame) -> BaselineOut:
    count = int(len(valid))
    if count == 0:
        return BaselineOut(count=0, meanMs=None, stdDevMs=None, medianMs=None, p95Ms=None)

    values = valid["latency_ms"].to_numpy(dtype=float)
    return BaselineOut(
        count=count,
        meanMs=round(float(np.mean(values)), 2),
        stdDevMs=round(float(np.std(values)), 2),
        medianMs=round(float(np.median(values)), 2),
        p95Ms=round(float(np.percentile(values, 95)), 2),
    )


def _reason(flagged_by: str, latency: float, z_score: float, mean: float, score: float) -> str:
    if flagged_by in ("both", "z_score"):
        return (
            f"Latency {latency:.0f} ms is {abs(z_score):.2f}σ from the baseline mean of "
            f"{mean:.0f} ms."
        )
    return f"IsolationForest flagged {latency:.0f} ms as unusual (score {score:.3f})."


def _as_utc(value: object) -> datetime:
    if isinstance(value, pd.Timestamp):
        value = value.to_pydatetime()
    if not isinstance(value, datetime):
        value = pd.Timestamp(value).to_pydatetime()
    if value.tzinfo is None:
        return value.replace(tzinfo=timezone.utc)
    return value.astimezone(timezone.utc)
