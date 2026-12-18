namespace PulseGuard.Data.Entities;

public enum MonitorStatus
{
    Pending,
    Operational,
    Degraded,
    Down
}

public class Monitor
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public User? User { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public int IntervalSeconds { get; set; } = 300;

    public MonitorStatus Status { get; set; } = MonitorStatus.Pending;

    public bool IsPublic { get; set; }

    /// <summary>Public status page slug (unique; auto-generated from the name when not set).</summary>
    public string? Slug { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<PingLog> PingLogs { get; set; } = [];

    public List<Incident> Incidents { get; set; } = [];
}
