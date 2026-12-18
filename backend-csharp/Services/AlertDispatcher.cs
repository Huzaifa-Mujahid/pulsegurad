using System.Collections.Concurrent;

namespace PulseGuard.Services;

/// <summary>Drains the alert queue off the monitoring path and dispatches each event independently.</summary>
public sealed class AlertDispatcher(
    IAlertQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<AlertDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var inFlight = new ConcurrentDictionary<Task, byte>();
        try
        {
            await foreach (var notification in queue.ReadAllAsync(stoppingToken))
            {
                var task = DeliverSafelyAsync(notification, stoppingToken);
                inFlight[task] = 0;
                _ = task.ContinueWith(
                    t => inFlight.TryRemove(t, out _),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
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
                    // Shutdown: never block the host on a slow alert channel.
                }
            }
        }
    }

    private async Task DeliverSafelyAsync(AlertNotification notification, CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var delivery = scope.ServiceProvider.GetRequiredService<AlertDeliveryService>();
            await delivery.DeliverIncidentAlertAsync(notification, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Unhandled error while delivering alert for monitor {MonitorId} ({Type}).",
                notification.MonitorId,
                notification.Type);
        }
    }
}
