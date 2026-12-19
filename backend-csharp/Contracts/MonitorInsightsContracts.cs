using PulseGuard.Data.Entities;

namespace PulseGuard.Contracts;

/// <summary>One aggregated uptime/latency slice used by the dashboard bars and the detail chart.</summary>
public record UptimeBucket(
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    double? UptimePercent,
    double? AvgLatencyMs,
    int CheckCount);

/// <summary>Per-monitor 24h rollup returned by the dashboard overview endpoint.</summary>
public record MonitorOverviewItem(
    Guid Id,
    string Name,
    string Url,
    int IntervalSeconds,
    MonitorStatus Status,
    bool IsPublic,
    double? UptimePercent,
    double? AvgLatencyMs,
    int CheckCount,
    DateTimeOffset? LastCheckedAt,
    int? LastLatencyMs,
    bool? LastSuccess,
    IReadOnlyList<UptimeBucket> Buckets);

/// <summary>Dashboard rollup across every monitor owned by the logged-in user.</summary>
public record MonitorOverviewResponse(
    int Hours,
    int BucketCount,
    int TotalMonitors,
    int OperationalCount,
    int DegradedCount,
    int DownCount,
    int PendingCount,
    double? UptimePercent,
    double? AvgLatencyMs,
    DateTimeOffset? LastCheckedAt,
    IReadOnlyList<MonitorOverviewItem> Monitors);

/// <summary>Aggregated stats for a single monitor over the requested window.</summary>
public record MonitorStatsResponse(
    int Hours,
    int SlowThresholdMs,
    int CheckCount,
    int SuccessCount,
    int FailureCount,
    double? UptimePercent,
    double? AvgLatencyMs,
    double? AvgDnsMs,
    DateTimeOffset? LastCheckedAt,
    int? LastLatencyMs,
    bool? LastSuccess,
    int? LastStatusCode,
    string? LastError,
    DateTimeOffset? CertificateExpiresAt,
    int OpenIncidentCount,
    DateTimeOffset? LastIncidentAt);

/// <summary>A single recorded check. Mirrors the PingLog entity without leaking EF internals.</summary>
public record MonitorLogResponse(
    long Id,
    DateTimeOffset Timestamp,
    int LatencyMs,
    int? StatusCode,
    bool Success,
    string? Error,
    int? DnsMs,
    bool? IcmpReachable,
    DateTimeOffset? CertificateExpiresAt);

/// <summary>A monitor incident with a computed duration for the UI.</summary>
public record MonitorIncidentResponse(
    Guid Id,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    string Reason,
    int DurationSeconds);

/// <summary>Everything the monitor detail page needs in one round trip.</summary>
public record MonitorDetailResponse(
    MonitorResponse Monitor,
    MonitorStatsResponse Stats,
    IReadOnlyList<UptimeBucket> Series,
    IReadOnlyList<MonitorLogResponse> Logs,
    IReadOnlyList<MonitorIncidentResponse> Incidents);

/// <summary>
/// Public status page payload for a monitor marked public (Task 6). Contains only public
/// monitor details, 30-day uptime/latency stats, 30 daily buckets and recent incidents.
/// </summary>
public record PublicStatusResponse(
    string Slug,
    string Name,
    string Url,
    MonitorStatus Status,
    DateTimeOffset? LastCheckedAt,
    double? UptimePercent,
    double? AvgLatencyMs,
    int CheckCount,
    IReadOnlyList<UptimeBucket> Buckets,
    IReadOnlyList<MonitorIncidentResponse> Incidents,
    DateTimeOffset GeneratedAt);
