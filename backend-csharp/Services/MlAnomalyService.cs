using Microsoft.EntityFrameworkCore;
using PulseGuard.Contracts;
using PulseGuard.Data;

namespace PulseGuard.Services;

/// <summary>
/// Loads one monitor's recent checks (user-scoped) and asks the Python ML service for latency
/// anomalies. A missing/foreign monitor is null (→ 404). An unconfigured, offline or failing ML
/// service is reported as <c>available: false</c> with 200 OK — it never turns into a monitoring
/// error.
/// </summary>
public class MlAnomalyService(
    PulseGuardDbContext db,
    IMlAnomalyClient mlClient,
    ILogger<MlAnomalyService> logger)
{
    public const int DefaultHours = 24;
    public const int MaxHours = 24 * 30;
    public const int MaxPoints = 5000;
    public const double DefaultZThreshold = 3.0;

    public const string UnavailableMessage =
        "Anomaly detection is unavailable right now. Monitoring continues normally.";

    /// <summary>Returns null when the monitor does not exist or belongs to another user.</summary>
    public async Task<MonitorAnomaliesResponse?> GetAnomaliesAsync(
        Guid userId,
        Guid monitorId,
        int hours,
        CancellationToken ct = default)
    {
        var monitor = await db.Monitors
            .AsNoTracking()
            .Where(m => m.Id == monitorId && m.UserId == userId)
            .Select(m => new { m.Id, m.Name })
            .SingleOrDefaultAsync(ct);

        if (monitor is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var cutoff = now.AddHours(-hours);

        // Same SQLite-safe cutoff as MonitorInsightsService: EF Core cannot translate
        // DateTimeOffset comparisons on SQLite, so filter in SQL and re-check in memory (UTC).
        var rows = await db.PingLogs
            .FromSqlInterpolated($"SELECT * FROM \"PingLogs\" WHERE \"Timestamp\" >= {cutoff}")
            .AsNoTracking()
            .Where(p => p.MonitorId == monitorId)
            .ToListAsync(ct);

        var logs = rows
            .Where(p => p.Timestamp >= cutoff)
            .OrderBy(p => p.Timestamp)
            .ToList();

        // Bound the payload for long windows / 30-second Pro intervals: newest checks only.
        var recentLogs = logs.Count > MaxPoints
            ? logs.Skip(logs.Count - MaxPoints).ToList()
            : logs;

        var points = recentLogs
            .Select(p => new MlDetectPoint(p.Timestamp, p.LatencyMs, p.Success))
            .ToList();

        var request = new MlDetectRequest(
            monitor.Id.ToString("D"),
            monitor.Name,
            points,
            DefaultZThreshold);

        MlDetectResponse? result;
        try
        {
            result = await mlClient.DetectAsync(request, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "ML anomaly client failed for monitor {MonitorId}.", monitor.Id);
            result = null;
        }

        if (result is null)
        {
            return new MonitorAnomaliesResponse(
                monitor.Id,
                hours,
                false,
                UnavailableMessage,
                false,
                null,
                0,
                0,
                null,
                []);
        }

        var baseline = result.Baseline is null
            ? null
            : new AnomalyBaseline(
                result.Baseline.Count,
                result.Baseline.MeanMs,
                result.Baseline.StdDevMs,
                result.Baseline.MedianMs,
                result.Baseline.P95Ms);

        var anomalies = result.Anomalies
            .Select(a => new LatencyAnomaly(
                a.Timestamp,
                a.LatencyMs,
                a.Score,
                a.ZScore,
                a.FlaggedBy,
                a.Reason))
            .ToList();

        return new MonitorAnomaliesResponse(
            monitor.Id,
            hours,
            true,
            null,
            result.SufficientData,
            result.Method,
            result.TotalPoints,
            result.AnomalyCount,
            baseline,
            anomalies);
    }
}
