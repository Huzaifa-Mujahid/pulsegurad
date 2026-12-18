using System.Threading.Channels;

namespace PulseGuard.Services;

public enum AlertEventType
{
    IncidentOpened,
    IncidentClosed
}

/// <summary>One incident transition alert snapshot captured by the monitoring engine.</summary>
public sealed record AlertNotification(
    Guid UserId,
    Guid MonitorId,
    string MonitorName,
    string MonitorUrl,
    AlertEventType Type,
    Guid IncidentId,
    string? Reason,
    DateTimeOffset StartedAt,
    DateTimeOffset OccurredAt,
    int? DurationSeconds);

/// <summary>Non-blocking hand-off between the monitoring engine and alert delivery.</summary>
public interface IAlertQueue
{
    /// <summary>Queues one alert without waiting on any network send. Returns false if the queue is full.</summary>
    bool TryEnqueue(AlertNotification notification);

    IAsyncEnumerable<AlertNotification> ReadAllAsync(CancellationToken cancellationToken);
}

/// <summary>Bounded in-memory queue so a slow/failing alert channel never blocks monitoring.</summary>
public sealed class AlertQueue : IAlertQueue
{
    public const int Capacity = 1000;

    private readonly Channel<AlertNotification> _channel = Channel.CreateBounded<AlertNotification>(
        new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = false,
            SingleWriter = false
        });

    public bool TryEnqueue(AlertNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return _channel.Writer.TryWrite(notification);
    }

    public IAsyncEnumerable<AlertNotification> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}
