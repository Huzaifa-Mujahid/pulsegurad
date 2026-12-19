using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PulseGuard.Data;
using PulseGuard.Data.Entities;

namespace PulseGuard.Services;

/// <summary>
/// Builds a user-scoped weekly rollup (trailing 7 UTC days including today) and asks the Python ML
/// service to render it as PDF/PNG (Task 8). Foreign or missing data is never included; any ML
/// failure yields null so the controller can answer a clean 503.
/// </summary>
public class WeeklyReportService(
    PulseGuardDbContext db,
    IMlReportClient mlClient,
    ILogger<WeeklyReportService> logger)
{
    public const int WindowDays = 7;
    public const int MaxMonitors = 200;

    public const string UnavailableMessage =
        "Weekly reports are unavailable right now. Try again in a moment.";

    /// <summary>Returns null when the ML service is unconfigured, offline or fails.</summary>
    public async Task<MlReportFile?> GetWeeklyReportAsync(
        Guid userId,
        string format,
        CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var todayUtc = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, TimeSpan.Zero);
        var weekStart = todayUtc.AddDays(-(WindowDays - 1));

        var monitorRows = await db.Monitors
            .AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => new { m.Id, m.Name, m.Url, m.CreatedAt })
            .ToListAsync(ct);

        // Ordered in memory: SQLite cannot ORDER BY DateTimeOffset (created order = oldest first).
        var monitors = monitorRows
            .OrderBy(m => m.CreatedAt)
            .ThenBy(m => m.Id)
            .Take(MaxMonitors)
            .ToList();

        var monitorIds = monitors.Select(m => m.Id).ToList();

        // Same SQLite-safe cutoff as MonitorInsightsService: EF Core cannot translate
        // DateTimeOffset comparisons on SQLite, so filter in SQL and re-check in memory (UTC).
        List<PingLog> rows = monitorIds.Count == 0
            ? []
            : await db.PingLogs
                .FromSqlInterpolated($"SELECT * FROM \"PingLogs\" WHERE \"Timestamp\" >= {weekStart}")
                .AsNoTracking()
                .Where(p => monitorIds.Contains(p.MonitorId))
                .ToListAsync(ct);

        var logs = rows
            .Where(p => p.Timestamp >= weekStart && p.Timestamp <= now)
            .ToList();

        var logsByMonitor = logs
            .GroupBy(l => l.MonitorId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var reportMonitors = monitors
            .Select(m =>
            {
                var monitorLogs = logsByMonitor.GetValueOrDefault(m.Id) ?? [];
                var daily = new List<MlReportDaily>(WindowDays);
                for (var offset = 0; offset < WindowDays; offset++)
                {
                    var day = weekStart.AddDays(offset).UtcDateTime.Date;
                    var dayLogs = monitorLogs
                        .Where(l => l.Timestamp.UtcDateTime.Date == day)
                        .ToList();
                    daily.Add(new MlReportDaily(
                        day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        dayLogs.Count,
                        dayLogs.Count(l => l.Success),
                        UptimePercent(dayLogs),
                        AvgLatencyMs(dayLogs)));
                }

                return new MlReportMonitor(
                    m.Id.ToString("D"),
                    m.Name,
                    m.Url,
                    monitorLogs.Count,
                    monitorLogs.Count(l => l.Success),
                    monitorLogs.Count(l => !l.Success),
                    UptimePercent(monitorLogs),
                    AvgLatencyMs(monitorLogs),
                    daily);
            })
            .ToList();

        var request = new MlWeeklyReportRequest(
            format,
            weekStart,
            now,
            now,
            reportMonitors);

        MlReportFile? result;
        try
        {
            result = await mlClient.RenderWeeklyReportAsync(request, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "ML report client failed for user {UserId}.", userId);
            result = null;
        }

        return result is null || result.Content.Length == 0 ? null : result;
    }

    /// <summary>Uptime counts every check; latency averages successful checks only.</summary>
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
}
