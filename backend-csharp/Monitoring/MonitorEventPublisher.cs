using Microsoft.AspNetCore.SignalR;
using PulseGuard.Contracts;
using PulseGuard.Hubs;

namespace PulseGuard.Monitoring;

/// <summary>Publishes live monitor updates. Implementations must not throw into monitoring.</summary>
public interface IMonitorEventPublisher
{
    Task PublishMonitorCheckedAsync(Guid userId, MonitorCheckedEvent evt, CancellationToken cancellationToken = default);
}

/// <summary>Sends each check result only to the owner's SignalR group.</summary>
public sealed class SignalRMonitorEventPublisher(
    IHubContext<MonitorHub> hubContext,
    ILogger<SignalRMonitorEventPublisher> logger) : IMonitorEventPublisher
{
    public async Task PublishMonitorCheckedAsync(
        Guid userId,
        MonitorCheckedEvent evt,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await hubContext.Clients
                .Group(MonitorHub.GroupNameForUser(userId))
                .SendAsync(MonitorHub.MonitorCheckedMethod, evt, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // Live updates are best-effort; a hub failure must never fail or delay monitoring.
            logger.LogWarning(
                ex,
                "Failed to publish live update for monitor {MonitorId}.",
                evt.MonitorId);
        }
    }
}
