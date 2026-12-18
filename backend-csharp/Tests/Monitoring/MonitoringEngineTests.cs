using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PulseGuard.Data;
using PulseGuard.Data.Entities;
using PulseGuard.Monitoring;
using PulseGuard.Services;
using Monitor = PulseGuard.Data.Entities.Monitor;

namespace PulseGuard.Tests.Monitoring;

public class MonitoringEngineTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"pulseguard-engine-{Guid.NewGuid():N}.db");
    private ServiceProvider _provider = null!;
    private ScriptedWebsiteChecker _checker = null!;
    private MonitoringOptions _options = null!;
    private MonitoringEngine _engine = null!;
    private RecordingMonitorEventPublisher _eventPublisher = null!;
    private RecordingAlertQueue _alertQueue = null!;

    public async Task InitializeAsync()
    {
        _checker = new ScriptedWebsiteChecker();
        _eventPublisher = new RecordingMonitorEventPublisher();
        _alertQueue = new RecordingAlertQueue();
        _options = new MonitoringOptions
        {
            Enabled = true,
            EnableIcmp = false,
            SlowThresholdMs = 1000,
            MaxConcurrentChecks = 2,
            RequestTimeoutSeconds = 5
        };

        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Critical));
        services.AddDbContext<PulseGuardDbContext>(options =>
            options.UseSqlite($"Data Source={_dbPath};Pooling=False;Default Timeout=30"));
        services.AddSingleton<IWebsiteChecker>(_checker);
        services.AddSingleton<IOptions<MonitoringOptions>>(Options.Create(_options));
        services.AddSingleton<IMonitorEventPublisher>(_eventPublisher);
        services.AddSingleton<IAlertQueue>(_alertQueue);
        services.AddSingleton<MonitoringEngine>();

        _provider = services.BuildServiceProvider();

        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
        }

        _engine = _provider.GetRequiredService<MonitoringEngine>();
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        TryDelete(_dbPath);
        TryDelete(_dbPath + "-wal");
        TryDelete(_dbPath + "-shm");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }

    private async Task<Monitor> SeedMonitorAsync(string url = "https://example.com/health", int intervalSeconds = 60)
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();

        var user = new User
        {
            Email = $"engine-{Guid.NewGuid():N}@example.com",
            PasswordHash = "not-used-in-engine-tests",
            Plan = UserPlan.Free
        };
        var monitor = new Monitor
        {
            UserId = user.Id,
            Name = "Engine test monitor",
            Url = url,
            IntervalSeconds = intervalSeconds,
            Status = MonitorStatus.Pending
        };

        db.Users.Add(user);
        db.Monitors.Add(monitor);
        await db.SaveChangesAsync();
        return monitor;
    }

    private async Task<T> WithDbAsync<T>(Func<PulseGuardDbContext, Task<T>> action)
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
        return await action(db);
    }

    private Task<List<PingLog>> GetLogsAsync(Guid monitorId) =>
        WithDbAsync(db => db.PingLogs.AsNoTracking()
            .Where(p => p.MonitorId == monitorId)
            .OrderBy(p => p.Id)
            .ToListAsync());

    private Task<List<Incident>> GetIncidentsAsync(Guid monitorId) =>
        WithDbAsync(async db =>
        {
            var incidents = await db.Incidents.AsNoTracking()
                .Where(i => i.MonitorId == monitorId)
                .ToListAsync();
            return incidents.OrderBy(i => i.StartedAt).ThenBy(i => i.EndedAt).ToList();
        });

    private Task<MonitorStatus> GetStatusAsync(Guid monitorId) =>
        WithDbAsync(db => db.Monitors.AsNoTracking()
            .Where(m => m.Id == monitorId)
            .Select(m => m.Status)
            .SingleAsync());

    [Fact]
    public async Task ThreeConsecutiveFailures_OpenOneIncident_AndFirstSuccessClosesIt()
    {
        var monitor = await SeedMonitorAsync();
        await _engine.InitializeAsync();

        _checker.Enqueue(
            _checker.Failure("timeout 1"),
            _checker.Failure("timeout 2"),
            _checker.Failure("HTTP 503 Service Unavailable"),
            _checker.Success(120, 200),
            _checker.Success(110, 200),
            _checker.Failure("refused"),
            _checker.Failure("refused"),
            _checker.Failure("refused"));

        // Failures 1 and 2: Degraded, no incident yet.
        var first = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(first);
        Assert.False(first!.Success);
        Assert.Equal(MonitorStatus.Degraded, await GetStatusAsync(monitor.Id));
        Assert.Empty(await GetIncidentsAsync(monitor.Id));
        Assert.Single(await GetLogsAsync(monitor.Id));
        Assert.Single(_engine.GetRecentResults(monitor.Id));

        var second = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(second);
        Assert.Equal(MonitorStatus.Degraded, await GetStatusAsync(monitor.Id));
        Assert.Empty(await GetIncidentsAsync(monitor.Id));
        Assert.Equal(2, (await GetLogsAsync(monitor.Id)).Count);
        Assert.Equal(2, _engine.GetRecentResults(monitor.Id).Count);

        // Failure 3: incident opens and monitor becomes Down.
        var third = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(third);
        Assert.Equal(MonitorStatus.Down, await GetStatusAsync(monitor.Id));
        var incidents = await GetIncidentsAsync(monitor.Id);
        var open = Assert.Single(incidents);
        Assert.Null(open.EndedAt);
        Assert.Contains("3 consecutive failures", open.Reason);
        Assert.Contains("HTTP 503", open.Reason);
        var logs = await GetLogsAsync(monitor.Id);
        Assert.Equal(3, logs.Count);
        Assert.All(logs, log => Assert.False(log.Success));
        Assert.Equal("timeout 1", logs[0].Error);
        Assert.Equal("HTTP 503 Service Unavailable", logs[2].Error);
        Assert.Equal(3, _engine.GetRecentResults(monitor.Id).Count);

        // First success closes the incident and returns to Operational.
        var recovered = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(recovered);
        Assert.True(recovered!.Success);
        Assert.Equal(200, recovered.StatusCode);
        Assert.Equal(MonitorStatus.Operational, await GetStatusAsync(monitor.Id));
        var closed = Assert.Single(await GetIncidentsAsync(monitor.Id));
        Assert.NotNull(closed.EndedAt);
        Assert.True(closed.EndedAt >= closed.StartedAt);
        var logsAfterRecovery = await GetLogsAsync(monitor.Id);
        Assert.Equal(4, logsAfterRecovery.Count);
        Assert.True(logsAfterRecovery[3].Success);

        // Another success does not create or reopen anything.
        await _engine.CheckMonitorAsync(monitor.Id);
        var stillOne = Assert.Single(await GetIncidentsAsync(monitor.Id));
        Assert.Equal(closed.EndedAt, stillOne.EndedAt);
        Assert.Equal(MonitorStatus.Operational, await GetStatusAsync(monitor.Id));

        // A fresh streak of 3 failures opens a second incident.
        await _engine.CheckMonitorAsync(monitor.Id);
        await _engine.CheckMonitorAsync(monitor.Id);
        Assert.Single(await GetIncidentsAsync(monitor.Id));
        Assert.Equal(MonitorStatus.Degraded, await GetStatusAsync(monitor.Id));

        await _engine.CheckMonitorAsync(monitor.Id);
        var allIncidents = await GetIncidentsAsync(monitor.Id);
        Assert.Equal(2, allIncidents.Count);
        Assert.Single(allIncidents, i => i.EndedAt == null);
        Assert.Equal(MonitorStatus.Down, await GetStatusAsync(monitor.Id));
    }

    [Fact]
    public async Task TwoFailuresThenSuccess_DoesNotOpenIncident_AndResetsStreak()
    {
        var monitor = await SeedMonitorAsync();
        await _engine.InitializeAsync();

        _checker.Enqueue(
            _checker.Failure("f1"),
            _checker.Failure("f2"),
            _checker.Success(),
            _checker.Failure("f3"),
            _checker.Failure("f4"),
            _checker.Failure("f5"));

        await _engine.CheckMonitorAsync(monitor.Id);
        await _engine.CheckMonitorAsync(monitor.Id);
        Assert.Empty(await GetIncidentsAsync(monitor.Id));

        var success = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(success);
        Assert.True(success!.Success);
        Assert.Equal(MonitorStatus.Operational, await GetStatusAsync(monitor.Id));
        Assert.Empty(await GetIncidentsAsync(monitor.Id));

        // Two new failures after the success are not enough to open an incident...
        await _engine.CheckMonitorAsync(monitor.Id);
        await _engine.CheckMonitorAsync(monitor.Id);
        Assert.Empty(await GetIncidentsAsync(monitor.Id));
        Assert.Equal(MonitorStatus.Degraded, await GetStatusAsync(monitor.Id));

        // ...the third consecutive failure is.
        await _engine.CheckMonitorAsync(monitor.Id);
        var incident = Assert.Single(await GetIncidentsAsync(monitor.Id));
        Assert.Null(incident.EndedAt);
        Assert.Equal(MonitorStatus.Down, await GetStatusAsync(monitor.Id));
    }

    [Fact]
    public async Task SlowSuccessfulResponse_IsDegraded_WithoutOpeningIncident()
    {
        var monitor = await SeedMonitorAsync();
        await _engine.InitializeAsync();

        _checker.Enqueue(_checker.Success(latencyMs: 1500, statusCode: 200), _checker.Success(latencyMs: 100, statusCode: 200));

        var slow = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(slow);
        Assert.True(slow!.Success);
        Assert.Equal(MonitorStatus.Degraded, await GetStatusAsync(monitor.Id));
        Assert.Empty(await GetIncidentsAsync(monitor.Id));

        var fast = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(fast);
        Assert.True(fast!.Success);
        Assert.Equal(MonitorStatus.Operational, await GetStatusAsync(monitor.Id));
    }

    [Fact]
    public async Task SlowSuccessWhileIncidentOpen_ClosesIncident_ButStaysDegraded()
    {
        var monitor = await SeedMonitorAsync();
        await _engine.InitializeAsync();

        _checker.Enqueue(_checker.Failure(), _checker.Failure(), _checker.Failure(), _checker.Success(latencyMs: 1500));
        await _engine.CheckMonitorAsync(monitor.Id);
        await _engine.CheckMonitorAsync(monitor.Id);
        await _engine.CheckMonitorAsync(monitor.Id);
        Assert.Equal(MonitorStatus.Down, await GetStatusAsync(monitor.Id));

        var result = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(result);
        Assert.True(result!.Success);
        Assert.Equal(MonitorStatus.Degraded, await GetStatusAsync(monitor.Id));
        var incident = Assert.Single(await GetIncidentsAsync(monitor.Id));
        Assert.NotNull(incident.EndedAt);
    }

    [Fact]
    public async Task Initialize_RestoresRecentResultsFailureStreakAndOpenIncident()
    {
        var monitor = await SeedMonitorAsync();
        var now = DateTimeOffset.UtcNow;

        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
            for (var i = 0; i < 3; i++)
            {
                db.PingLogs.Add(new PingLog
                {
                    MonitorId = monitor.Id,
                    Timestamp = now.AddMinutes(-10 + i),
                    LatencyMs = 500,
                    Success = false,
                    Error = $"seed failure {i + 1}"
                });
            }

            db.Incidents.Add(new Incident
            {
                MonitorId = monitor.Id,
                StartedAt = now.AddMinutes(-8),
                Reason = "seed open incident"
            });

            var tracked = await db.Monitors.SingleAsync(m => m.Id == monitor.Id);
            tracked.Status = MonitorStatus.Down;
            await db.SaveChangesAsync();
        }

        await _engine.InitializeAsync();

        var restored = _engine.GetRecentResults(monitor.Id);
        Assert.Equal(3, restored.Count);
        Assert.All(restored, r => Assert.False(r.Success));
        Assert.True(restored[0].TimestampUtc < restored[1].TimestampUtc);
        Assert.True(restored[1].TimestampUtc < restored[2].TimestampUtc);

        // The restored streak is 3, but an open incident already exists: a failure must not duplicate it.
        _checker.Enqueue(_checker.Failure("still down"));
        var failed = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(failed);
        Assert.Equal(MonitorStatus.Down, await GetStatusAsync(monitor.Id));
        var incident = Assert.Single(await GetIncidentsAsync(monitor.Id));
        Assert.Null(incident.EndedAt);
        Assert.Equal("seed open incident", incident.Reason);

        // Recovery closes the restored incident, and the buffer keeps the new result.
        _checker.Enqueue(_checker.Success());
        var recovered = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(recovered);
        Assert.True(recovered!.Success);
        Assert.Equal(MonitorStatus.Operational, await GetStatusAsync(monitor.Id));
        var closed = Assert.Single(await GetIncidentsAsync(monitor.Id));
        Assert.NotNull(closed.EndedAt);
        Assert.Equal(5, _engine.GetRecentResults(monitor.Id).Count);
        Assert.Equal(5, (await GetLogsAsync(monitor.Id)).Count);
    }

    [Fact]
    public async Task CheckMonitor_PersistsOptionalSignalsFromChecker()
    {
        var monitor = await SeedMonitorAsync();
        await _engine.InitializeAsync();

        var certExpiry = new DateTimeOffset(2027, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var checkTime = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        _checker.Enqueue(new CheckResult(checkTime, true, 123, 204, null, 17, false, certExpiry));

        var result = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(result);

        var log = Assert.Single(await GetLogsAsync(monitor.Id));
        Assert.Equal(checkTime, log.Timestamp);
        Assert.Equal(123, log.LatencyMs);
        Assert.Equal(204, log.StatusCode);
        Assert.True(log.Success);
        Assert.Equal(17, log.DnsMs);
        Assert.False(log.IcmpReachable);
        Assert.Equal(certExpiry, log.CertificateExpiresAt);
    }

    [Fact]
    public async Task CircularBuffer_KeepsOnlyLast50ResultsPerMonitor()
    {
        var monitor = await SeedMonitorAsync();
        await _engine.InitializeAsync();

        for (var latency = 1; latency <= 55; latency++)
        {
            _checker.Enqueue(_checker.Success(latencyMs: latency, statusCode: 200));
            var result = await _engine.CheckMonitorAsync(monitor.Id);
            Assert.NotNull(result);
        }

        var recent = _engine.GetRecentResults(monitor.Id);
        Assert.Equal(50, recent.Count);
        Assert.Equal(6, recent[0].LatencyMs);
        Assert.Equal(55, recent[^1].LatencyMs);
        Assert.Equal(Enumerable.Range(6, 50), recent.Select(r => r.LatencyMs));
        Assert.Equal(55, (await GetLogsAsync(monitor.Id)).Count);
    }

    [Fact]
    public async Task NotifyCreateUpdateDelete_KeepsScheduleInSyncWithApiChanges()
    {
        await _engine.InitializeAsync(); // empty database

        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
        var user = new User { Email = $"notify-{Guid.NewGuid():N}@example.com", PasswordHash = "hash", Plan = UserPlan.Free };
        var monitor = new Monitor
        {
            UserId = user.Id,
            Name = "Notified monitor",
            Url = "https://first.example.com/health",
            IntervalSeconds = 60,
            Status = MonitorStatus.Pending
        };
        db.Users.Add(user);
        db.Monitors.Add(monitor);
        await db.SaveChangesAsync();

        _engine.NotifyMonitorCreated(monitor);
        Assert.True(_engine.IsTracking(monitor.Id));

        _checker.Enqueue(_checker.Success());
        var first = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(first);
        Assert.Equal("https://first.example.com/health", _checker.RequestedUris[^1].ToString());
        Assert.Single(await GetLogsAsync(monitor.Id));

        // Update URL + notify -> next check uses the new URL.
        monitor.Url = "https://updated.example.com/status";
        monitor.IntervalSeconds = 120;
        await db.SaveChangesAsync();
        _engine.NotifyMonitorUpdated(monitor);
        Assert.True(_engine.IsTracking(monitor.Id));

        _checker.Enqueue(_checker.Success());
        var second = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(second);
        Assert.Equal("https://updated.example.com/status", _checker.RequestedUris[^1].ToString());
        Assert.Equal(2, (await GetLogsAsync(monitor.Id)).Count);

        // Delete + notify -> no longer tracked or checked.
        db.Monitors.Remove(monitor);
        await db.SaveChangesAsync();
        _engine.NotifyMonitorDeleted(monitor.Id);
        Assert.False(_engine.IsTracking(monitor.Id));
        Assert.Null(await _engine.CheckMonitorAsync(monitor.Id));
        Assert.Empty(_engine.GetRecentResults(monitor.Id));
    }

    [Fact]
    public async Task UpdateDuringInFlightCheck_DiscardsStaleResult_AndChecksNewUrl()
    {
        var monitor = await SeedMonitorAsync("https://old.example.com/");
        await _engine.InitializeAsync();

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _checker.Interceptor = async (_, _) =>
        {
            entered.TrySetResult();
            await release.Task;
            return _checker.Success();
        };

        var staleCheck = _engine.CheckMonitorAsync(monitor.Id);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
            var tracked = await db.Monitors.SingleAsync(m => m.Id == monitor.Id);
            tracked.Url = "https://new.example.com/";
            await db.SaveChangesAsync();
            _engine.NotifyMonitorUpdated(tracked);
        }

        release.SetResult();
        var staleResult = await staleCheck;
        Assert.Null(staleResult);
        Assert.Empty(await GetLogsAsync(monitor.Id));

        _checker.Interceptor = null;
        _checker.Enqueue(_checker.Success());
        var freshResult = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(freshResult);
        Assert.Equal("https://new.example.com/", _checker.RequestedUris[^1].ToString());
        Assert.Single(await GetLogsAsync(monitor.Id));
    }

    [Fact]
    public async Task ConcurrentChecks_RespectMaxConcurrentChecksLimit()
    {
        Assert.Equal(2, _options.EffectiveMaxConcurrentChecks);

        var monitors = new List<Monitor>();
        for (var i = 0; i < 6; i++)
        {
            monitors.Add(await SeedMonitorAsync($"https://site{i}.example.com/", intervalSeconds: 3600));
        }

        await _engine.InitializeAsync();

        _checker.Interceptor = async (_, ct) =>
        {
            await Task.Delay(80, ct);
            return _checker.Success();
        };

        var results = await Task.WhenAll(monitors.Select(m => _engine.CheckMonitorAsync(m.Id)));

        Assert.All(results, r => Assert.NotNull(r));
        Assert.Equal(6, _checker.TotalChecks);
        Assert.InRange(_checker.MaxConcurrentChecks, 1, 2);
        Assert.Equal(2, _checker.MaxConcurrentChecks);
        Assert.Equal(6, await WithDbAsync(db => db.PingLogs.CountAsync()));
    }

    [Fact]
    public async Task CheckMonitor_PublishesOwnerLiveUpdates_AndQueuesIncidentAlertsOnce()
    {
        var monitor = await SeedMonitorAsync("https://alerts.example.com/health");
        await _engine.InitializeAsync();

        _checker.Enqueue(
            _checker.Failure("timeout 1"),
            _checker.Failure("timeout 2"),
            _checker.Failure("HTTP 503 Service Unavailable"),
            _checker.Failure("still down"),
            _checker.Success(latencyMs: 120, statusCode: 200),
            _checker.Success(latencyMs: 110, statusCode: 200),
            _checker.Failure("refused"),
            _checker.Failure("refused"),
            _checker.Failure("refused"),
            _checker.Success(latencyMs: 90, statusCode: 200));

        // Two failures: no incident yet, so no alert — but every check still publishes a live event.
        await _engine.CheckMonitorAsync(monitor.Id);
        await _engine.CheckMonitorAsync(monitor.Id);
        Assert.Equal(2, _eventPublisher.Published.Count);
        Assert.All(_eventPublisher.Published, p => Assert.Equal(monitor.UserId, p.UserId));
        Assert.Equal(MonitorStatus.Degraded, _eventPublisher.Published[1].Event.Status);
        Assert.False(_eventPublisher.Published[1].Event.Success);
        Assert.Equal(5000, _eventPublisher.Published[1].Event.LatencyMs);
        Assert.Equal("timeout 2", _eventPublisher.Published[1].Event.Error);
        Assert.Empty(_alertQueue.Enqueued);

        // Third failure opens the incident exactly once.
        await _engine.CheckMonitorAsync(monitor.Id);
        var openAlert = Assert.Single(_alertQueue.Enqueued);
        Assert.Equal(AlertEventType.IncidentOpened, openAlert.Type);
        Assert.Equal(monitor.UserId, openAlert.UserId);
        Assert.Equal(monitor.Id, openAlert.MonitorId);
        Assert.Equal("Engine test monitor", openAlert.MonitorName);
        Assert.Equal("https://alerts.example.com/health", openAlert.MonitorUrl);
        Assert.Contains("3 consecutive failures", openAlert.Reason);
        Assert.Contains("HTTP 503", openAlert.Reason);
        Assert.Null(openAlert.DurationSeconds);
        var downEvent = _eventPublisher.Published[2].Event;
        Assert.Equal(MonitorStatus.Down, downEvent.Status);
        Assert.Null(downEvent.StatusCode);
        Assert.False(downEvent.Success);
        Assert.Equal(5000, downEvent.LatencyMs);
        Assert.Equal("HTTP 503 Service Unavailable", downEvent.Error);
        Assert.Equal(monitor.Id, downEvent.MonitorId);

        // A fourth failure while the incident is already open publishes an event but no duplicate alert.
        await _engine.CheckMonitorAsync(monitor.Id);
        Assert.Single(_alertQueue.Enqueued);
        Assert.Equal(4, _eventPublisher.Published.Count);
        Assert.Equal(MonitorStatus.Down, _eventPublisher.Published[3].Event.Status);

        // First success closes the incident and queues one close alert.
        var recovered = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(recovered);
        Assert.Equal(2, _alertQueue.Enqueued.Count);
        var closeAlert = _alertQueue.Enqueued[1];
        Assert.Equal(AlertEventType.IncidentClosed, closeAlert.Type);
        Assert.Equal(openAlert.IncidentId, closeAlert.IncidentId);
        Assert.Equal(openAlert.StartedAt, closeAlert.StartedAt);
        Assert.Equal(openAlert.Reason, closeAlert.Reason);
        Assert.NotNull(closeAlert.DurationSeconds);
        Assert.True(closeAlert.DurationSeconds >= 0);
        var operationalEvent = _eventPublisher.Published[4].Event;
        Assert.Equal(MonitorStatus.Operational, operationalEvent.Status);
        Assert.True(operationalEvent.Success);
        Assert.Equal(120, operationalEvent.LatencyMs);
        Assert.Equal(200, operationalEvent.StatusCode);

        // Another success sends no alert.
        await _engine.CheckMonitorAsync(monitor.Id);
        Assert.Equal(2, _alertQueue.Enqueued.Count);

        // A fresh 3-failure streak opens a second incident with a single new alert.
        await _engine.CheckMonitorAsync(monitor.Id);
        await _engine.CheckMonitorAsync(monitor.Id);
        Assert.Equal(2, _alertQueue.Enqueued.Count);
        await _engine.CheckMonitorAsync(monitor.Id);
        Assert.Equal(3, _alertQueue.Enqueued.Count);
        Assert.Equal(AlertEventType.IncidentOpened, _alertQueue.Enqueued[2].Type);
        Assert.NotEqual(openAlert.IncidentId, _alertQueue.Enqueued[2].IncidentId);

        // The first success of the second streak closes it with one more close alert.
        var recoveredAgain = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(recoveredAgain);
        Assert.Equal(4, _alertQueue.Enqueued.Count);
        Assert.Equal(AlertEventType.IncidentClosed, _alertQueue.Enqueued[3].Type);
        Assert.Equal(_alertQueue.Enqueued[2].IncidentId, _alertQueue.Enqueued[3].IncidentId);

        // Every check (10) produced exactly one live event, always scoped to the monitor owner.
        Assert.Equal(10, _eventPublisher.Published.Count);
        Assert.All(_eventPublisher.Published, p => Assert.Equal(monitor.UserId, p.UserId));
        Assert.All(_eventPublisher.Published, p => Assert.Equal(monitor.Id, p.Event.MonitorId));
    }

    [Fact]
    public async Task PublisherAndQueueFailures_DoNotBreakMonitoringOrIncidents()
    {
        var monitor = await SeedMonitorAsync();
        await _engine.InitializeAsync();

        _eventPublisher.ThrowOnPublish = new InvalidOperationException("hub unavailable");
        _alertQueue.ThrowOnEnqueue = true;
        _checker.Enqueue(_checker.Failure("f1"), _checker.Failure("f2"), _checker.Failure("f3"));

        var first = await _engine.CheckMonitorAsync(monitor.Id);
        var second = await _engine.CheckMonitorAsync(monitor.Id);
        var third = await _engine.CheckMonitorAsync(monitor.Id);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotNull(third);
        Assert.Equal(3, (await GetLogsAsync(monitor.Id)).Count);
        Assert.Equal(MonitorStatus.Down, await GetStatusAsync(monitor.Id));
        var incident = Assert.Single(await GetIncidentsAsync(monitor.Id));
        Assert.Null(incident.EndedAt);

        // Recovery still works with both side channels failing.
        _checker.Enqueue(_checker.Success());
        var recovered = await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(recovered);
        Assert.True(recovered!.Success);
        Assert.Equal(MonitorStatus.Operational, await GetStatusAsync(monitor.Id));
        Assert.NotNull((await GetIncidentsAsync(monitor.Id))[0].EndedAt);

        // A full queue is also harmless (alert dropped, monitoring continues).
        _alertQueue.ThrowOnEnqueue = false;
        _alertQueue.Full = true;
        _checker.Enqueue(_checker.Failure("f4"), _checker.Failure("f5"), _checker.Failure("f6"));
        await _engine.CheckMonitorAsync(monitor.Id);
        await _engine.CheckMonitorAsync(monitor.Id);
        Assert.NotNull(await _engine.CheckMonitorAsync(monitor.Id));
        Assert.Equal(MonitorStatus.Down, await GetStatusAsync(monitor.Id));
        Assert.Empty(_alertQueue.Enqueued);
    }

    [Fact]
    public async Task BackgroundLoop_ChecksLoadedMonitorsImmediately()
    {
        var monitor = await SeedMonitorAsync("https://loop.example.com/", intervalSeconds: 3600);
        _checker.Enqueue(_checker.Success());

        await _engine.StartAsync(CancellationToken.None);
        try
        {
            var stopwatch = Stopwatch.StartNew();
            var logs = 0;
            while (stopwatch.Elapsed < TimeSpan.FromSeconds(8))
            {
                logs = await WithDbAsync(db => db.PingLogs.CountAsync(p => p.MonitorId == monitor.Id));
                if (logs > 0)
                {
                    break;
                }

                await Task.Delay(50);
            }

            Assert.Equal(1, logs);
            Assert.Equal(MonitorStatus.Operational, await GetStatusAsync(monitor.Id));
            Assert.True(_checker.TotalChecks >= 1);
            Assert.Equal("https://loop.example.com/", _checker.RequestedUris[0].ToString());
        }
        finally
        {
            await _engine.StopAsync(CancellationToken.None);
        }
    }
}

internal sealed class ScriptedWebsiteChecker : IWebsiteChecker
{
    private readonly object _sync = new();
    private readonly Queue<CheckResult> _results = new();
    private int _activeChecks;
    private int _maxConcurrentChecks;
    private int _totalChecks;

    public List<Uri> RequestedUris { get; } = [];

    public Func<Uri, CancellationToken, Task<CheckResult>>? Interceptor { get; set; }

    public int TotalChecks => Volatile.Read(ref _totalChecks);

    public int MaxConcurrentChecks => Volatile.Read(ref _maxConcurrentChecks);

    public CheckResult Success(int latencyMs = 100, int statusCode = 200) =>
        new(DateTimeOffset.UtcNow, true, latencyMs, statusCode, null, 5, true, DateTimeOffset.UtcNow.AddDays(30));

    public CheckResult Failure(string error = "connection failed") =>
        new(DateTimeOffset.UtcNow, false, 5000, null, error, 5, false, null);

    public void Enqueue(params CheckResult[] results)
    {
        lock (_sync)
        {
            foreach (var result in results)
            {
                _results.Enqueue(result);
            }
        }
    }

    public async Task<CheckResult> CheckAsync(Uri target, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _totalChecks);
        var active = Interlocked.Increment(ref _activeChecks);
        UpdateMax(active);

        try
        {
            lock (_sync)
            {
                RequestedUris.Add(target);
            }

            if (Interceptor is not null)
            {
                return await Interceptor(target, cancellationToken);
            }

            lock (_sync)
            {
                if (_results.Count > 0)
                {
                    return _results.Dequeue();
                }
            }

            return Success();
        }
        finally
        {
            Interlocked.Decrement(ref _activeChecks);
        }
    }

    private void UpdateMax(int active)
    {
        while (true)
        {
            var current = Volatile.Read(ref _maxConcurrentChecks);
            if (active <= current)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _maxConcurrentChecks, active, current) == current)
            {
                return;
            }
        }
    }
}
