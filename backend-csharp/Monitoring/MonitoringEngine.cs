using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PulseGuard.Contracts;
using PulseGuard.Data;
using PulseGuard.Data.Entities;
using PulseGuard.DataStructures;
using PulseGuard.Services;
using Monitor = PulseGuard.Data.Entities.Monitor;

namespace PulseGuard.Monitoring;

/// <summary>
/// Background monitoring engine.
/// <list type="bullet">
/// <item>Loads all monitors on startup and rebuilds the last 50 results / failure streak from PingLogs.</item>
/// <item>Schedules checks in <see cref="CustomMinHeap"/> by NextCheckTime; API create/update/delete calls
/// <see cref="NotifyMonitorCreated"/>, <see cref="NotifyMonitorUpdated"/>, <see cref="NotifyMonitorDeleted"/>.</item>
/// <item>Runs checks with limited concurrency, saves PingLogs, keeps a <see cref="CircularBuffer{T}"/> of
/// the last 50 results per monitor, and updates Monitor.Status.</item>
/// <item>Opens one incident after 3 consecutive failures and closes it on the first success.</item>
/// </list>
/// </summary>
public sealed class MonitoringEngine : BackgroundService
{
    public const int FailuresBeforeIncident = 3;

    private sealed class MonitorRuntime(Monitor monitor)
    {
        public Guid MonitorId { get; } = monitor.Id;
        public Guid UserId { get; } = monitor.UserId;
        public string Name { get; set; } = monitor.Name;
        public string Url { get; set; } = monitor.Url;
        public int IntervalSeconds { get; set; } = monitor.IntervalSeconds;
        public int Version { get; set; }
        public int ConsecutiveFailures { get; set; }
        public Guid? OpenIncidentId { get; set; }
        public MonitorStatus LastStatus { get; set; } = monitor.Status;
        public CircularBuffer<CheckResult> RecentResults { get; } = new();
        public SemaphoreSlim CheckGate { get; } = new(1, 1);
    }

    private sealed record PersistOutcome(
        int ConsecutiveFailures,
        Guid? OpenIncidentId,
        MonitorStatus Status,
        AlertNotification? Alert);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IWebsiteChecker _checker;
    private readonly MonitoringOptions _options;
    private readonly IMonitorEventPublisher _eventPublisher;
    private readonly IAlertQueue _alertQueue;
    private readonly ILogger<MonitoringEngine> _logger;
    private readonly CustomMinHeap _heap = new();
    private readonly Dictionary<Guid, MonitorRuntime> _monitors = [];
    private readonly object _sync = new();
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);
    private readonly SemaphoreSlim _checkSlots;
    private readonly SemaphoreSlim _initLock = new(1, 1);

    public MonitoringEngine(
        IServiceScopeFactory scopeFactory,
        IWebsiteChecker checker,
        IOptions<MonitoringOptions> options,
        IMonitorEventPublisher eventPublisher,
        IAlertQueue alertQueue,
        ILogger<MonitoringEngine> logger)
    {
        _scopeFactory = scopeFactory;
        _checker = checker;
        _options = options.Value;
        _eventPublisher = eventPublisher;
        _alertQueue = alertQueue;
        _logger = logger;
        _checkSlots = new SemaphoreSlim(_options.EffectiveMaxConcurrentChecks, _options.EffectiveMaxConcurrentChecks);
    }

    /// <summary>
    /// Loads monitors, active incidents and the most recent 50 PingLogs per monitor from the database
    /// and schedules every monitor immediately. Safe to call from tests and on startup.
    /// </summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _initLock.WaitAsync(cancellationToken);
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();

            var monitors = await db.Monitors.AsNoTracking().ToListAsync(cancellationToken);

            var bufferLogs = new Dictionary<Guid, List<PingLog>>();
            foreach (var monitor in monitors)
            {
                // Id is monotonic identity, so ordering by Id desc is a cheap "latest 50" query and
                // works on every provider (SQLite tests cannot ORDER BY DateTimeOffset).
                var recent = await db.PingLogs.AsNoTracking()
                    .Where(p => p.MonitorId == monitor.Id)
                    .OrderByDescending(p => p.Id)
                    .Take(CircularBuffer<CheckResult>.DefaultCapacity)
                    .ToListAsync(cancellationToken);
                recent.Reverse();
                bufferLogs[monitor.Id] = recent;
            }

            var activeIncidents = await db.Incidents.AsNoTracking()
                .Where(i => i.EndedAt == null)
                .Select(i => new { i.MonitorId, i.Id, i.StartedAt })
                .ToListAsync(cancellationToken);
            var activeIncidentByMonitor = activeIncidents
                .GroupBy(i => i.MonitorId)
                .ToDictionary(g => g.Key, g => g.OrderBy(i => i.StartedAt).ThenBy(i => i.Id).First().Id);

            var now = DateTimeOffset.UtcNow;
            lock (_sync)
            {
                _monitors.Clear();
                _heap.Clear();

                foreach (var monitor in monitors)
                {
                    var runtime = new MonitorRuntime(monitor);

                    if (activeIncidentByMonitor.TryGetValue(monitor.Id, out var incidentId))
                    {
                        runtime.OpenIncidentId = incidentId;
                    }

                    if (bufferLogs.TryGetValue(monitor.Id, out var logs) && logs.Count > 0)
                    {
                        foreach (var log in logs)
                        {
                            runtime.RecentResults.Add(new CheckResult(
                                log.Timestamp, log.Success, log.LatencyMs, log.StatusCode, log.Error,
                                log.DnsMs, log.IcmpReachable, log.CertificateExpiresAt));
                        }

                        var trailingFailures = 0;
                        for (var i = logs.Count - 1; i >= 0 && !logs[i].Success; i--)
                        {
                            trailingFailures++;
                        }

                        runtime.ConsecutiveFailures = trailingFailures;
                    }

                    runtime.LastStatus = monitor.Status;
                    _monitors[monitor.Id] = runtime;
                    _heap.Insert(new MonitorScheduleItem(monitor.Id, now));
                }
            }

            _logger.LogInformation("Monitoring engine loaded {Count} monitor(s).", monitors.Count);
        }
        finally
        {
            _initLock.Release();
        }

        SignalWake();
    }

    /// <summary>Adds a newly created monitor to the schedule (first check runs right away).</summary>
    public void NotifyMonitorCreated(Monitor monitor)
    {
        ArgumentNullException.ThrowIfNull(monitor);

        lock (_sync)
        {
            _monitors[monitor.Id] = new MonitorRuntime(monitor);
            _heap.Upsert(new MonitorScheduleItem(monitor.Id, DateTimeOffset.UtcNow));
        }

        SignalWake();
    }

    /// <summary>
    /// Applies an update and schedules an immediate re-check. Incrementing the runtime version makes
    /// any in-flight check for the old URL discard its result instead of overwriting newer state.
    /// </summary>
    public void NotifyMonitorUpdated(Monitor monitor)
    {
        ArgumentNullException.ThrowIfNull(monitor);

        lock (_sync)
        {
            if (_monitors.TryGetValue(monitor.Id, out var runtime))
            {
                runtime.Name = monitor.Name;
                runtime.Url = monitor.Url;
                runtime.IntervalSeconds = monitor.IntervalSeconds;
                runtime.Version++;
            }
            else
            {
                _monitors[monitor.Id] = new MonitorRuntime(monitor);
            }

            _heap.Upsert(new MonitorScheduleItem(monitor.Id, DateTimeOffset.UtcNow));
        }

        SignalWake();
    }

    /// <summary>Removes a deleted monitor from the heap and runtime state.</summary>
    public void NotifyMonitorDeleted(Guid monitorId)
    {
        lock (_sync)
        {
            _monitors.Remove(monitorId);
            _heap.Remove(monitorId);
        }

        SignalWake();
    }

    public bool IsTracking(Guid monitorId)
    {
        lock (_sync)
        {
            return _monitors.ContainsKey(monitorId);
        }
    }

    /// <summary>Copy of the last (up to 50) results kept for a monitor, oldest first.</summary>
    public IReadOnlyList<CheckResult> GetRecentResults(Guid monitorId)
    {
        lock (_sync)
        {
            return _monitors.TryGetValue(monitorId, out var runtime)
                ? runtime.RecentResults.Snapshot()
                : [];
        }
    }

    /// <summary>
    /// Runs one check for a scheduled monitor, saves the PingLog, updates status/incidents and
    /// re-inserts the next check time into the heap. Returns null if the monitor is no longer tracked
    /// or was updated/deleted while the check was running.
    /// </summary>
    public async Task<CheckResult?> CheckMonitorAsync(Guid monitorId, CancellationToken cancellationToken = default)
    {
        MonitorRuntime state;
        int version;
        lock (_sync)
        {
            if (!_monitors.TryGetValue(monitorId, out state!))
            {
                return null;
            }

            version = state.Version;
        }

        await _checkSlots.WaitAsync(cancellationToken);
        try
        {
            await state.CheckGate.WaitAsync(cancellationToken);
            try
            {
                string url;
                int intervalSeconds;
                lock (_sync)
                {
                    if (!IsCurrentLocked(monitorId, state, version))
                    {
                        return null;
                    }

                    url = state.Url;
                    intervalSeconds = state.IntervalSeconds;
                }

                if (!Uri.TryCreate(url, UriKind.Absolute, out var target))
                {
                    _logger.LogWarning("Monitor {MonitorId} has an invalid URL; scheduling a later retry.", monitorId);
                    lock (_sync)
                    {
                        TryScheduleLocked(monitorId, state, version,
                            DateTimeOffset.UtcNow.AddSeconds(Math.Max(30, intervalSeconds)));
                    }

                    return null;
                }

                var result = await _checker.CheckAsync(target, cancellationToken);

                // Discard stale results if the monitor changed or was deleted during the check:
                // an update has already queued an immediate check for the new configuration.
                lock (_sync)
                {
                    if (!IsCurrentLocked(monitorId, state, version))
                    {
                        return null;
                    }
                }

                var outcome = await PersistResultAsync(monitorId, state, result, cancellationToken);
                if (outcome is null)
                {
                    // The monitor row disappeared (deleted) while the check was in flight.
                    lock (_sync)
                    {
                        if (_monitors.TryGetValue(monitorId, out var current) && ReferenceEquals(current, state))
                        {
                            _monitors.Remove(monitorId);
                            _heap.Remove(monitorId);
                        }
                    }

                    return null;
                }

                lock (_sync)
                {
                    state.RecentResults.Add(result);
                    state.ConsecutiveFailures = outcome.ConsecutiveFailures;
                    state.OpenIncidentId = outcome.OpenIncidentId;
                    state.LastStatus = outcome.Status;

                    // Only schedule the next check if no update/delete overtook this one.
                    TryScheduleLocked(monitorId, state, version,
                        DateTimeOffset.UtcNow.AddSeconds(Math.Max(1, state.IntervalSeconds)));
                }

                if (!result.Success)
                {
                    _logger.LogWarning(
                        "Monitor {MonitorId} failed ({Failures} consecutive): {Error}",
                        monitorId, outcome.ConsecutiveFailures, result.Error);
                }

                await PublishCheckedAsync(state.UserId, monitorId, result, outcome.Status, cancellationToken);
                if (outcome.Alert is not null)
                {
                    EnqueueAlert(outcome.Alert);
                }

                SignalWake();
                return result;
            }
            finally
            {
                state.CheckGate.Release();
            }
        }
        finally
        {
            _checkSlots.Release();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("Monitoring engine is disabled (Monitoring:Enabled=false).");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await InitializeAsync(stoppingToken);
                break;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to initialize monitoring engine; retrying in 5 seconds.");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        var inFlight = new ConcurrentDictionary<Task, byte>();
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                while (_heap.TryPeek(out var next) && next.NextCheckTime <= DateTimeOffset.UtcNow)
                {
                    if (!_heap.TryExtractMin(out var due))
                    {
                        break;
                    }

                    var task = RunScheduledCheckAsync(due.MonitorId, stoppingToken);
                    inFlight[task] = 0;
                    _ = task.ContinueWith(
                        t => inFlight.TryRemove(t, out _),
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                }

                var delay = GetDelayUntilNextDue();
                await WaitForNextWakeOrDelayAsync(delay, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            var pending = inFlight.Keys.ToArray();
            if (pending.Length > 0)
            {
                try
                {
                    await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(5));
                }
                catch
                {
                    // Shutdown: do not block the host on stuck checks.
                }
            }
        }
    }

    private async Task RunScheduledCheckAsync(Guid monitorId, CancellationToken stoppingToken)
    {
        try
        {
            await CheckMonitorAsync(monitorId, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled error while checking monitor {MonitorId}.", monitorId);
            ScheduleRetryAfterError(monitorId);
        }
        finally
        {
            EnsureScheduledIfTracked(monitorId);
            SignalWake();
        }
    }

    private async Task<PersistOutcome?> PersistResultAsync(
        Guid monitorId,
        MonitorRuntime state,
        CheckResult result,
        CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();

        var monitor = await db.Monitors.SingleOrDefaultAsync(m => m.Id == monitorId, cancellationToken);
        if (monitor is null)
        {
            return null;
        }

        var openIncidents = await db.Incidents
            .Where(i => i.MonitorId == monitorId && i.EndedAt == null)
            .ToListAsync(cancellationToken);

        int failuresBefore;
        lock (_sync)
        {
            failuresBefore = state.ConsecutiveFailures;
        }

        int newFailures;
        Guid? openIncidentId;
        MonitorStatus newStatus;
        AlertNotification? alert = null;
        var eventTime = result.TimestampUtc;

        if (result.Success)
        {
            newFailures = 0;
            openIncidentId = null;
            newStatus = result.LatencyMs >= _options.EffectiveSlowThresholdMs
                ? MonitorStatus.Degraded
                : MonitorStatus.Operational;

            if (openIncidents.Count > 0)
            {
                var closedIncident = openIncidents[0];
                foreach (var incident in openIncidents)
                {
                    incident.EndedAt = eventTime;
                }

                _logger.LogInformation(
                    "Incident closed for monitor {MonitorId} on recovery after {Duration}.",
                    monitorId, eventTime - closedIncident.StartedAt);

                alert = new AlertNotification(
                    monitor.UserId,
                    monitorId,
                    monitor.Name,
                    monitor.Url,
                    AlertEventType.IncidentClosed,
                    closedIncident.Id,
                    closedIncident.Reason,
                    closedIncident.StartedAt,
                    eventTime,
                    Math.Max(0, (int)(eventTime - closedIncident.StartedAt).TotalSeconds));
            }
        }
        else
        {
            newFailures = failuresBefore + 1;
            if (newFailures >= FailuresBeforeIncident)
            {
                newStatus = MonitorStatus.Down;
                var incident = openIncidents.FirstOrDefault();
                if (incident is null)
                {
                    incident = new Incident
                    {
                        MonitorId = monitorId,
                        StartedAt = eventTime,
                        Reason = BuildIncidentReason(result, newFailures)
                    };
                    db.Incidents.Add(incident);
                    openIncidents.Add(incident);
                    _logger.LogWarning(
                        "Incident opened for monitor {MonitorId} after {Failures} consecutive failures: {Reason}",
                        monitorId, newFailures, incident.Reason);

                    // Only a newly opened incident produces an alert; repeated failures while it is
                    // open must not send duplicates.
                    alert = new AlertNotification(
                        monitor.UserId,
                        monitorId,
                        monitor.Name,
                        monitor.Url,
                        AlertEventType.IncidentOpened,
                        incident.Id,
                        incident.Reason,
                        incident.StartedAt,
                        eventTime,
                        null);
                }

                openIncidentId = incident.Id;
            }
            else
            {
                newStatus = MonitorStatus.Degraded;
                openIncidentId = openIncidents.FirstOrDefault()?.Id;
            }
        }

        monitor.Status = newStatus;

        db.PingLogs.Add(new PingLog
        {
            MonitorId = monitorId,
            Timestamp = result.TimestampUtc,
            LatencyMs = result.LatencyMs,
            StatusCode = result.StatusCode,
            Success = result.Success,
            Error = Truncate(result.Error, 500),
            DnsMs = result.DnsMs,
            IcmpReachable = result.IcmpReachable,
            CertificateExpiresAt = result.CertificateExpiresAt
        });

        await db.SaveChangesAsync(cancellationToken);
        return new PersistOutcome(newFailures, openIncidentId, newStatus, alert);
    }

    private async Task PublishCheckedAsync(
        Guid userId,
        Guid monitorId,
        CheckResult result,
        MonitorStatus status,
        CancellationToken cancellationToken)
    {
        try
        {
            await _eventPublisher.PublishMonitorCheckedAsync(
                userId,
                new MonitorCheckedEvent(
                    monitorId,
                    status,
                    result.Success,
                    result.LatencyMs,
                    result.StatusCode,
                    result.Error,
                    result.TimestampUtc),
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to publish live update for monitor {MonitorId}.", monitorId);
        }
    }

    private void EnqueueAlert(AlertNotification notification)
    {
        try
        {
            if (!_alertQueue.TryEnqueue(notification))
            {
                _logger.LogWarning(
                    "Alert queue is full; dropped {Type} alert for monitor {MonitorId}.",
                    notification.Type,
                    notification.MonitorId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to queue {Type} alert for monitor {MonitorId}.",
                notification.Type,
                notification.MonitorId);
        }
    }

    private async Task WaitForNextWakeOrDelayAsync(TimeSpan delay, CancellationToken stoppingToken)
    {
        // Drop stale wake-ups so we only wait for a signal that arrives from here on.
        while (_wake.Wait(0))
        {
        }

        if (delay <= TimeSpan.Zero)
        {
            return;
        }

        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var wakeTask = _wake.WaitAsync(waitCts.Token);
        var delayTask = Task.Delay(delay, waitCts.Token);

        await Task.WhenAny(wakeTask, delayTask);
        waitCts.Cancel();

        try
        {
            await Task.WhenAll(wakeTask, delayTask);
        }
        catch (OperationCanceledException)
        {
        }

        if (stoppingToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(stoppingToken);
        }
    }

    private TimeSpan GetDelayUntilNextDue()
    {
        if (!_heap.TryPeek(out var next))
        {
            return Timeout.InfiniteTimeSpan;
        }

        var delta = next.NextCheckTime - DateTimeOffset.UtcNow;
        return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;
    }

    private void ScheduleRetryAfterError(Guid monitorId)
    {
        lock (_sync)
        {
            if (_monitors.TryGetValue(monitorId, out var state))
            {
                var retrySeconds = Math.Clamp(state.IntervalSeconds, 30, 300);
                _heap.Upsert(new MonitorScheduleItem(monitorId, DateTimeOffset.UtcNow.AddSeconds(retrySeconds)));
            }
        }
    }

    private void EnsureScheduledIfTracked(Guid monitorId)
    {
        lock (_sync)
        {
            if (_monitors.TryGetValue(monitorId, out var state) && !_heap.Contains(monitorId))
            {
                _heap.Upsert(new MonitorScheduleItem(
                    monitorId,
                    DateTimeOffset.UtcNow.AddSeconds(Math.Max(1, state.IntervalSeconds))));
            }
        }
    }

    private void SignalWake()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private bool IsCurrentLocked(Guid monitorId, MonitorRuntime state, int version) =>
        _monitors.TryGetValue(monitorId, out var current)
        && ReferenceEquals(current, state)
        && state.Version == version;

    private void TryScheduleLocked(Guid monitorId, MonitorRuntime state, int version, DateTimeOffset nextCheck)
    {
        if (IsCurrentLocked(monitorId, state, version))
        {
            _heap.Upsert(new MonitorScheduleItem(monitorId, nextCheck));
        }
    }

    private static string BuildIncidentReason(CheckResult result, int failures)
    {
        var detail = string.IsNullOrWhiteSpace(result.Error) ? "check failed" : result.Error;
        return Truncate($"{failures} consecutive failures: {detail}", 500) ?? "check failed";
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
