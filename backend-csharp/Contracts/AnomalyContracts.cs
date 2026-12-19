namespace PulseGuard.Contracts;

/// <summary>Baseline latency statistics (successful checks only) returned with anomaly results.</summary>
public record AnomalyBaseline(
    int Count,
    double? MeanMs,
    double? StdDevMs,
    double? MedianMs,
    double? P95Ms);

/// <summary>One latency anomaly. <paramref name="FlaggedBy"/> is "both", "isolation_forest" or "z_score".</summary>
public record LatencyAnomaly(
    DateTimeOffset Timestamp,
    double LatencyMs,
    double Score,
    double ZScore,
    string FlaggedBy,
    string Reason);

/// <summary>
/// Response for <c>GET /api/monitors/{id}/anomalies</c>. When the ML service is unconfigured or
/// offline the endpoint still returns 200 with <c>Available = false</c> and a message, so the
/// dashboard keeps working without anomaly warnings.
/// </summary>
public record MonitorAnomaliesResponse(
    Guid MonitorId,
    int Hours,
    bool Available,
    string? Message,
    bool SufficientData,
    string? Method,
    int TotalPoints,
    int AnomalyCount,
    AnomalyBaseline? Baseline,
    IReadOnlyList<LatencyAnomaly> Anomalies);
