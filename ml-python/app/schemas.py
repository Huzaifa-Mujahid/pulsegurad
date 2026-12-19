"""Request/response models for the ML service.

JSON uses camelCase (the C# backend serializes with ``JsonSerializerDefaults.Web``). Python
attribute names stay snake_case; Pydantic aliases handle the wire format.
"""

from __future__ import annotations

from datetime import datetime
from typing import Literal

from pydantic import BaseModel, ConfigDict, Field, field_validator


class CamelModel(BaseModel):
    model_config = ConfigDict(populate_by_name=True, extra="ignore")


class LatencyPointIn(CamelModel):
    """One check result. Failed checks are sent too; only successful latencies are analysed."""

    timestamp: datetime
    latency_ms: float = Field(alias="latencyMs", ge=0)
    success: bool = True


class DetectRequest(CamelModel):
    monitor_id: str = Field(alias="monitorId", min_length=1, max_length=128)
    monitor_name: str | None = Field(default=None, alias="monitorName", max_length=120)
    points: list[LatencyPointIn] = Field(default_factory=list, max_length=20000)
    # ``None`` means scikit-learn's "auto" threshold. The backend does not send a value, so the
    # model only flags genuine outliers instead of forcing a fixed 5% anomaly rate.
    contamination: float | None = Field(default=None, ge=0.01, le=0.5)
    z_threshold: float = Field(default=3.0, alias="zThreshold", ge=1.0, le=10.0)

    @field_validator("points")
    @classmethod
    def _sort_by_timestamp(cls, points: list[LatencyPointIn]) -> list[LatencyPointIn]:
        return sorted(points, key=lambda point: point.timestamp)


class BaselineOut(CamelModel):
    count: int
    mean_ms: float | None = Field(alias="meanMs")
    std_dev_ms: float | None = Field(alias="stdDevMs")
    median_ms: float | None = Field(alias="medianMs")
    p95_ms: float | None = Field(alias="p95Ms")


class AnomalyOut(CamelModel):
    timestamp: datetime
    latency_ms: float = Field(alias="latencyMs")
    score: float
    z_score: float = Field(alias="zScore")
    flagged_by: Literal["both", "isolation_forest", "z_score"] = Field(alias="flaggedBy")
    reason: str


class DetectResponse(CamelModel):
    monitor_id: str = Field(alias="monitorId")
    sufficient_data: bool = Field(alias="sufficientData")
    method: str
    total_points: int = Field(alias="totalPoints")
    anomaly_count: int = Field(alias="anomalyCount")
    baseline: BaselineOut
    anomalies: list[AnomalyOut]


class ReportDaily(CamelModel):
    """One UTC calendar day inside a weekly report."""

    date: str = Field(min_length=10, max_length=10)
    check_count: int = Field(alias="checkCount", ge=0)
    success_count: int = Field(alias="successCount", ge=0)
    uptime_percent: float | None = Field(default=None, alias="uptimePercent")
    avg_latency_ms: float | None = Field(default=None, alias="avgLatencyMs")


class ReportMonitor(CamelModel):
    """One monitor's weekly rollup (successful latencies only for response time)."""

    id: str = Field(min_length=1, max_length=128)
    name: str = Field(min_length=1, max_length=120)
    url: str = Field(min_length=1, max_length=2048)
    check_count: int = Field(alias="checkCount", ge=0)
    success_count: int = Field(alias="successCount", ge=0)
    failure_count: int = Field(alias="failureCount", ge=0)
    uptime_percent: float | None = Field(default=None, alias="uptimePercent")
    avg_latency_ms: float | None = Field(default=None, alias="avgLatencyMs")
    daily: list[ReportDaily] = Field(default_factory=list, max_length=31)


class WeeklyReportRequest(CamelModel):
    """Payload for POST /reports/weekly (rendered to PDF or PNG)."""

    report_format: Literal["pdf", "png"] = Field(default="pdf", alias="format")
    week_start: datetime = Field(alias="weekStart")
    week_end: datetime = Field(alias="weekEnd")
    generated_at: datetime = Field(alias="generatedAt")
    monitors: list[ReportMonitor] = Field(default_factory=list, max_length=200)
