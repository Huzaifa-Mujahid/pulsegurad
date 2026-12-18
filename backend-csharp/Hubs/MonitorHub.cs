using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using PulseGuard.Services;

namespace PulseGuard.Hubs;

/// <summary>
/// Live check updates. Each connection joins only the authenticated user's group; there are no
/// client-invokable methods, so clients can only receive events for their own monitors.
/// </summary>
[Authorize]
public sealed class MonitorHub : Hub
{
    public const string Route = "/hubs/monitors";
    public const string MonitorCheckedMethod = "monitorChecked";

    public static string GroupNameForUser(Guid userId) => $"user:{userId:D}";

    public override async Task OnConnectedAsync()
    {
        var userId = Context.User?.GetUserId();
        if (userId is null)
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(
            Context.ConnectionId,
            GroupNameForUser(userId.Value),
            Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }
}
