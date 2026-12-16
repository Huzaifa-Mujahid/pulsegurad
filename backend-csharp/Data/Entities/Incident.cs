namespace PulseGuard.Data.Entities;

public class Incident
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid MonitorId { get; set; }

    public Monitor? Monitor { get; set; }

    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? EndedAt { get; set; }

    public string Reason { get; set; } = string.Empty;
}
