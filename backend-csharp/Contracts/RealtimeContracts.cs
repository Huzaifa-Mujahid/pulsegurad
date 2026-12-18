namespace PulseGuard.Contracts;

/// <summary>Payload pushed over SignalR to the owning user's group after every check.</summary>
public record MonitorCheckedEvent(
    Guid MonitorId,
    Data.Entities.MonitorStatus Status,
    bool Success,
    int LatencyMs,
    int? StatusCode,
    string? Error,
    DateTimeOffset CheckedAt);
