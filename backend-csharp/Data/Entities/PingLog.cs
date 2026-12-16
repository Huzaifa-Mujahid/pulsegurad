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

    /// <summary>DNS resolution time in milliseconds, when resolution ran.</summary>
    public int? DnsMs { get; set; }

    /// <summary>ICMP reachability as an extra signal only — never the sole reason a check fails.</summary>
    public bool? IcmpReachable { get; set; }

    /// <summary>UTC expiry of the HTTPS certificate, read with SslStream (null for http or probe failure).</summary>
    public DateTimeOffset? CertificateExpiresAt { get; set; }
}
