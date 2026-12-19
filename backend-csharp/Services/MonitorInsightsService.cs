using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PulseGuard.Contracts;
using PulseGuard.Data;
using PulseGuard.Data.Entities;
using PulseGuard.Monitoring;

namespace PulseGuard.Services;

/// <summary>
/// Read-only rollups for the dashboard and monitor detail page. Every query is scoped to the
/// logged-in user; a monitor owned by someone else is treated as missing (null → 404).
/// </summary>
public class MonitorInsightsService(
    PulseGuardDbContext db,
    IOptions<MonitoringOptions> monitoringOptions)
{
    public const int DefaultHours = 24;
    public const int MaxHours = 24 * 30;
    public const int DefaultBuckets = 30;
    public const int MaxBuckets = 60;
    public const int DefaultLogLimit = 50;
    public const int MaxLogLimit = 200;
    public const int DefaultIncidentLimit = 20;
    public const int MaxIncidentLimit = 100;
    public const int PublicStatusDays = 30;
    public const int PublicStatusBucketCount = 30;
    public const int PublicStatusIncidentLimit = 20;

    public async Task<MonitorOverviewResponse> GetOverviewAsync(
        Guid userId,
        int hours,
        int bucketCount,
        CancellationToken ct = default)
    {
        var monitors = await db.Monitors
            .AsNoTracking()
            .Where(m => m.UserId == userId)
            // Projection keeps the query small; only fields used below are read.
            .Select(m => new MonitorRow(
                m.Id, m.Name, m.Url, m.IntervalSeconds, m.Status, m.IsPublic, m.CreatedAt, m.Slug))
            .ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var cutoff = now.AddHours(-hours);
        var monitorIds = monitors.Select(m => m.Id).ToList();
        var logs = await LoadLogsAsync(monitorIds, cutoff, ct);
        var logsByMonitor = logs
            .GroupBy(l => l.MonitorId)
            .ToDictionary(g => g.Key, g => g.OrderBy(l => l.Timestamp).ToList());

        var items = monitors
            .OrderByDescending(m => m.CreatedAt)
            .Select(m =>
            {
                var monitorLogs = logsByMonitor.GetValueOrDefault(m.Id) ?? [];
                return new MonitorOverviewItem(
                    m.Id,
                    m.Name,
                    m.Url,
                    m.IntervalSeconds,
                    m.Status,
                    m.IsPublic,
                    UptimePercent(monitorLogs),
                    AvgLatencyMs(monitorLogs),
                    monitorLogs.Count,
                    monitorLogs.Count == 0 ? null : monitorLogs[^1].Timestamp,
                    monitorLogs.Count == 0 ? null : monitorLogs[^1].LatencyMs,
                    monitorLogs.Count == 0 ? null : monitorLogs[^1].Success,
                    BuildBuckets(monitorLogs, cutoff, now, bucketCount));
            })
            .ToList();

        var lastCheckedAt = logs.Count == 0 ? (DateTimeOffset?)null : logs.Max(l => l.Timestamp);

        return new MonitorOverviewResponse(
            hours,
            bucketCount,
            items.Count,
            items.Count(m => m.Status == MonitorStatus.Operational),
            items.Count(m => m.Status == MonitorStatus.Degraded),
            items.Count(m => m.Status == MonitorStatus.Down),
            items.Count(m => m.Status == MonitorStatus.Pending),
            UptimePercent(logs),
            AvgLatencyMs(logs),
            lastCheckedAt,
            items);
    }

    /// <summary>Returns null when the monitor does not exist or belongs to another user.</summary>
    public async Task<MonitorDetailResponse?> GetDetailAsync(
        Guid userId,
        Guid monitorId,
        int hours,
        int bucketCount,
        int logLimit,
        int incidentLimit,
        CancellationToken ct = default)
    {
        var monitor = await db.Monitors
            .AsNoTracking()
            .Where(m => m.Id == monitorId && m.UserId == userId)
            .Select(m => new MonitorRow(
                m.Id, m.Name, m.Url, m.IntervalSeconds, m.Status, m.IsPublic, m.CreatedAt, m.Slug))
            .SingleOrDefaultAsync(ct);

        if (monitor is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var cutoff = now.AddHours(-hours);
        var logs = (await LoadLogsAsync([monitorId], cutoff, ct))
            .OrderBy(l => l.Timestamp)
            .ToList();

        var incidents = await db.Incidents
            .AsNoTracking()
            .Where(i => i.MonitorId == monitorId)
            .ToListAsync(ct);

        var orderedIncidents = incidents
            .OrderByDescending(i => i.StartedAt)
            .ToList();

        var latest = logs.Count == 0 ? null : logs[^1];
        var certificateExpiresAt = logs
            .Where(l => l.CertificateExpiresAt is not null)
            .Select(l => l.CertificateExpiresAt)
            .LastOrDefault();

        var stats = new MonitorStatsResponse(
            hours,
            monitoringOptions.Value.SlowThresholdMs,
            logs.Count,
            logs.Count(l => l.Success),
            logs.Count(l => !l.Success),
            UptimePercent(logs),
            AvgLatencyMs(logs),
            AvgDnsMs(logs),
            latest?.Timestamp,
            latest?.LatencyMs,
            latest?.Success,
            latest?.StatusCode,
            latest?.Error,
            certificateExpiresAt,
            incidents.Count(i => i.EndedAt is null),
            orderedIncidents.Count == 0 ? null : orderedIncidents[0].StartedAt);

        var recentLogs = logs
            .OrderByDescending(l => l.Timestamp)
            .Take(logLimit)
            .Select(l => new MonitorLogResponse(
                l.Id,
                l.Timestamp,
                l.LatencyMs,
                l.StatusCode,
                l.Success,
                l.Error,
                l.DnsMs,
                l.IcmpReachable,
                l.CertificateExpiresAt))
            .ToList();

        var recentIncidents = orderedIncidents
            .Take(incidentLimit)
            .Select(i => new MonitorIncidentResponse(
                i.Id,
                i.StartedAt,
                i.EndedAt,
                i.Reason,
                (int)Math.Max(0, ((i.EndedAt ?? now) - i.StartedAt).TotalSeconds)))
            .ToList();

        return new MonitorDetailResponse(
            new MonitorResponse(
                monitor.Id,
                monitor.Name,
                monitor.Url,
                monitor.IntervalSeconds,
                monitor.Status,
                monitor.IsPublic,
                monitor.CreatedAt,
                monitor.Slug),
            stats,
            BuildBuckets(logs, cutoff, now, bucketCount),
            recentLogs,
            recentIncidents);
    }

    /// <summary>
    /// Public status page data for one public monitor's slug (Task 6): current status, trailing
    /// 30-day uptime/latency over successful checks only, 30 daily buckets and recent incidents.
    /// Returns null for unknown slugs and for monitors that are not public. Never returns emails,
    /// webhooks or other monitors.
    /// </summary>
    public async Task<PublicStatusResponse?> GetPublicStatusAsync(string slug, CancellationToken ct = default)
    {
        var normalizedSlug = slug.Trim();
        if (normalizedSlug.Length == 0)
        {
            return null;
        }

        var monitor = await db.Monitors
            .AsNoTracking()
            .Where(m => m.IsPublic && m.Slug == normalizedSlug)
            .Select(m => new MonitorRow(
                m.Id, m.Name, m.Url, m.IntervalSeconds, m.Status, m.IsPublic, m.CreatedAt, m.Slug))
            .SingleOrDefaultAsync(ct);

        if (monitor is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var cutoff = now.AddDays(-PublicStatusDays);
        var logs = (await LoadLogsAsync([monitor.Id], cutoff, ct))
            .OrderBy(l => l.Timestamp)
            .ToList();

        var incidents = await db.Incidents
            .AsNoTracking()
            .Where(i => i.MonitorId == monitor.Id)
            .ToListAsync(ct);

        var recentIncidents = incidents
            .OrderByDescending(i => i.StartedAt)
            .Take(PublicStatusIncidentLimit)
            .Select(i => new MonitorIncidentResponse(
                i.Id,
                i.StartedAt,
                i.EndedAt,
                i.Reason,
                (int)Math.Max(0, ((i.EndedAt ?? now) - i.StartedAt).TotalSeconds)))
            .ToList();

        var latest = logs.Count == 0 ? null : logs[^1];

        return new PublicStatusResponse(
            monitor.Slug ?? normalizedSlug,
            monitor.Name,
            monitor.Url,
            monitor.Status,
            latest?.Timestamp,
            UptimePercent(logs),
            AvgLatencyMs(logs),
            logs.Count,
            BuildBuckets(logs, cutoff, now, PublicStatusBucketCount),
            recentIncidents,
            now);
    }

    private async Task<List<PingLog>> LoadLogsAsync(
        IReadOnlyList<Guid> monitorIds,
        DateTimeOffset cutoff,
        CancellationToken ct)
    {
        if (monitorIds.Count == 0)
        {
            return [];
        }

        // EF Core does not translate DateTimeOffset comparisons on SQLite (used in tests), so the
        // cutoff is applied in SQL with the same UTC TEXT/timestamptz ordering both providers use,
        // then re-checked in memory. All timestamps are stored as UTC.
        var rows = await db.PingLogs
            .FromSqlInterpolated($"SELECT * FROM \"PingLogs\" WHERE \"Timestamp\" >= {cutoff}")
            .AsNoTracking()
            .Where(p => monitorIds.Contains(p.MonitorId))
            .ToListAsync(ct);

        return rows.Where(p => p.Timestamp >= cutoff).ToList();
    }

    private static List<UptimeBucket> BuildBuckets(
        IReadOnlyList<PingLog> logs,
        DateTimeOffset cutoff,
        DateTimeOffset now,
        int bucketCount)
    {
        var totalMs = Math.Max(1, (now - cutoff).TotalMilliseconds);
        var bucketMs = totalMs / bucketCount;
        var buckets = new List<UptimeBucket>(bucketCount);
        var grouped = new List<PingLog>[bucketCount];
        for (var i = 0; i < bucketCount; i++)
        {
            grouped[i] = [];
        }

        foreach (var log in logs)
        {
            var offset = (log.Timestamp - cutoff).TotalMilliseconds;
            var index = (int)Math.Floor(offset / bucketMs);
            index = Math.Clamp(index, 0, bucketCount - 1);
            grouped[index].Add(log);
        }

        for (var i = 0; i < bucketCount; i++)
        {
            var start = cutoff.AddMilliseconds(bucketMs * i);
            var end = i == bucketCount - 1 ? now : cutoff.AddMilliseconds(bucketMs * (i + 1));
            buckets.Add(new UptimeBucket(
                start,
                end,
                UptimePercent(grouped[i]),
                AvgLatencyMs(grouped[i]),
                grouped[i].Count));
        }

        return buckets;
    }

    /// <summary>Uptime counts every check; latency averages successful checks only (timeouts would skew it).</summary>
    private static double? UptimePercent(IReadOnlyCollection<PingLog> logs)
    {
        if (logs.Count == 0)
        {
            return null;
        }

        var success = logs.Count(l => l.Success);
        return Math.Round(success * 100d / logs.Count, 2, MidpointRounding.AwayFromZero);
    }

    private static double? AvgLatencyMs(IReadOnlyCollection<PingLog> logs)
    {
        var successful = logs.Where(l => l.Success).Select(l => l.LatencyMs).ToList();
        return successful.Count == 0
            ? null
            : Math.Round(successful.Average(), 1, MidpointRounding.AwayFromZero);
    }

    private static double? AvgDnsMs(IReadOnlyCollection<PingLog> logs)
    {
        var values = logs.Where(l => l.DnsMs is not null).Select(l => (double)l.DnsMs!.Value).ToList();
        return values.Count == 0
            ? null
            : Math.Round(values.Average(), 1, MidpointRounding.AwayFromZero);
    }

    private sealed record MonitorRow(
        Guid Id,
        string Name,
        string Url,
        int IntervalSeconds,
        MonitorStatus Status,
        bool IsPublic,
        DateTimeOffset CreatedAt,
        string? Slug);
}
