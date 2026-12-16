namespace PulseGuard.Data.Entities;

public class PingLog
{
    public long Id { get; set; }

    public Guid MonitorId { get; set; }

    public Monitor? Monitor { get; set; }

    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;

    public int LatencyMs { get; set; }

    public int? StatusCode { get; set; }

    public bool Success { get; set; }

    public string? Error { get; set; }
}
