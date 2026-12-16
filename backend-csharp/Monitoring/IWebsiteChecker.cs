namespace PulseGuard.Monitoring;

/// <summary>Result of one website check. All timestamps are UTC.</summary>
public sealed record CheckResult(
    DateTimeOffset TimestampUtc,
    bool Success,
    int LatencyMs,
    int? StatusCode,
    string? Error,
    int? DnsMs = null,
    bool? IcmpReachable = null,
    DateTimeOffset? CertificateExpiresAt = null);

public interface IWebsiteChecker
{
    Task<CheckResult> CheckAsync(Uri target, CancellationToken cancellationToken = default);
}
