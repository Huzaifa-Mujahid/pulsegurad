namespace PulseGuard.Services;

/// <summary>
/// Python ML service settings (Task 7). Bound from the "Ml" configuration section, with raw
/// environment-variable fallbacks <c>ML_SERVICE_URL</c> / <c>ML_INTERNAL_API_KEY</c> (see
/// <c>.env.example</c>). The service is optional: when unconfigured or offline, monitoring and
/// alerts keep working and anomaly requests report <c>available: false</c>.
/// </summary>
public sealed class MlOptions
{
    public const string SectionName = "Ml";
    public const int DefaultTimeoutSeconds = 5;
    public const int MaxTimeoutSeconds = 30;
    public const int DefaultReportTimeoutSeconds = 20;
    public const int MaxReportTimeoutSeconds = 120;

    public string ServiceUrl { get; set; } = string.Empty;

    public string InternalApiKey { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

    /// <summary>Rendering PDF/PNG reports with Matplotlib is slower than anomaly detection.</summary>
    public int ReportTimeoutSeconds { get; set; } = DefaultReportTimeoutSeconds;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ServiceUrl) && !string.IsNullOrWhiteSpace(InternalApiKey);

    public string EffectiveServiceUrl => ServiceUrl.Trim().TrimEnd('/');

    public string EffectiveInternalApiKey => InternalApiKey.Trim();

    public TimeSpan Timeout => TimeSpan.FromSeconds(
        Math.Clamp(
            TimeoutSeconds <= 0 ? DefaultTimeoutSeconds : TimeoutSeconds,
            1,
            MaxTimeoutSeconds));

    public TimeSpan ReportTimeout => TimeSpan.FromSeconds(
        Math.Clamp(
            ReportTimeoutSeconds <= 0 ? DefaultReportTimeoutSeconds : ReportTimeoutSeconds,
            1,
            MaxReportTimeoutSeconds));
}
