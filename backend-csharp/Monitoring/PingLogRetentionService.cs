using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PulseGuard.Data;

namespace PulseGuard.Monitoring;

/// <summary>
/// Periodically deletes PingLogs older than the configured retention window (30 days by default)
/// so the table stays bounded. Uses a set-based DELETE that works on PostgreSQL and SQLite.
/// </summary>
public sealed class PingLogRetentionService(
    IServiceScopeFactory scopeFactory,
    IOptions<MonitoringOptions> options,
    ILogger<PingLogRetentionService> logger) : BackgroundService
{
    private readonly MonitoringOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            logger.LogInformation("Ping log retention service is disabled (Monitoring:Enabled=false).");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
                var cutoff = DateTimeOffset.UtcNow.AddDays(-_options.EffectiveLogRetentionDays);
                var deleted = await DeleteExpiredAsync(db, cutoff, stoppingToken);
                if (deleted > 0)
                {
                    logger.LogInformation(
                        "Deleted {Count} PingLogs older than {Cutoff:O} (retention {Days} days).",
                        deleted, cutoff, _options.EffectiveLogRetentionDays);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Ping log retention sweep failed; will retry next interval.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(_options.EffectiveRetentionSweepMinutes), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Deletes PingLogs whose Timestamp is before <paramref name="cutoffUtc"/>; returns rows removed.</summary>
    public static Task<int> DeleteExpiredAsync(PulseGuardDbContext db, DateTimeOffset cutoffUtc, CancellationToken cancellationToken = default) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM \"PingLogs\" WHERE \"Timestamp\" < {cutoffUtc}",
            cancellationToken);
}
