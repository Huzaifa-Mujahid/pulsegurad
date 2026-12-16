using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PulseGuard.Data;
using PulseGuard.Data.Entities;
using PulseGuard.Monitoring;
using Monitor = PulseGuard.Data.Entities.Monitor;

namespace PulseGuard.Tests.Monitoring;

public class PingLogRetentionTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public PingLogRetentionTests()
    {
        _connection.Open();
    }

    private PulseGuardDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<PulseGuardDbContext>()
            .UseSqlite(_connection)
            .Options;
        var db = new PulseGuardDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    [Fact]
    public async Task DeleteExpiredAsync_RemovesOnlyLogsOlderThan30Days()
    {
        using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;

        var user = new User { Email = $"retention-{Guid.NewGuid():N}@example.com", PasswordHash = "hash", Plan = UserPlan.Free };
        var monitor = new Monitor
        {
            UserId = user.Id,
            Name = "Retention monitor",
            Url = "https://example.com",
            IntervalSeconds = 60,
            Status = MonitorStatus.Operational
        };
        db.Users.Add(user);
        db.Monitors.Add(monitor);

        db.PingLogs.AddRange(
            new PingLog { MonitorId = monitor.Id, Timestamp = now.AddDays(-31), LatencyMs = 10, Success = true, Error = "oldest" },
            new PingLog { MonitorId = monitor.Id, Timestamp = now.AddDays(-30).AddHours(-1), LatencyMs = 11, Success = true, Error = "old" },
            new PingLog { MonitorId = monitor.Id, Timestamp = now.AddDays(-29).AddHours(23), LatencyMs = 12, Success = true, Error = "recent" },
            new PingLog { MonitorId = monitor.Id, Timestamp = now.AddMinutes(-1), LatencyMs = 13, Success = true, Error = "fresh" });
        await db.SaveChangesAsync();

        var deleted = await PingLogRetentionService.DeleteExpiredAsync(db, now.AddDays(-30));

        Assert.Equal(2, deleted);
        var remaining = await db.PingLogs.AsNoTracking().OrderBy(p => p.Id).ToListAsync();
        Assert.Equal(2, remaining.Count);
        Assert.Equal(new[] { "recent", "fresh" }, remaining.Select(p => p.Error).ToArray());
        Assert.All(remaining, p => Assert.True(p.Timestamp >= now.AddDays(-30)));
    }

    [Fact]
    public async Task DeleteExpiredAsync_WhenNothingExpired_ReturnsZeroAndKeepsLogs()
    {
        using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;

        var user = new User { Email = $"retention-empty-{Guid.NewGuid():N}@example.com", PasswordHash = "hash", Plan = UserPlan.Free };
        var monitor = new Monitor
        {
            UserId = user.Id,
            Name = "Fresh monitor",
            Url = "https://example.com",
            IntervalSeconds = 60,
            Status = MonitorStatus.Operational
        };
        db.Users.Add(user);
        db.Monitors.Add(monitor);
        db.PingLogs.Add(new PingLog { MonitorId = monitor.Id, Timestamp = now.AddHours(-1), LatencyMs = 20, Success = true });
        await db.SaveChangesAsync();

        var deleted = await PingLogRetentionService.DeleteExpiredAsync(db, now.AddDays(-30));

        Assert.Equal(0, deleted);
        Assert.Equal(1, await db.PingLogs.CountAsync());
    }

    public void Dispose()
    {
        _connection.Dispose();
    }
}
