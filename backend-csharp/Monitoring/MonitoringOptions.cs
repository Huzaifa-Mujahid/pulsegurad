namespace PulseGuard.Monitoring;

/// <summary>Configuration for the monitoring engine, checks and log retention (section "Monitoring").</summary>
public sealed class MonitoringOptions
{
    public const string SectionName = "Monitoring";

    /// <summary>When false the background services idle and no checks run (used by API tests).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>End-to-end HTTP timeout for one check, in seconds.</summary>
    public int RequestTimeoutSeconds { get; set; } = 10;

    /// <summary>Maximum number of checks running at the same time.</summary>
    public int MaxConcurrentChecks { get; set; } = 10;

    /// <summary>Successful responses at or above this latency are reported as Degraded.</summary>
    public int SlowThresholdMs { get; set; } = 2000;

    /// <summary>ICMP ping is an optional extra signal and never decides success on its own.</summary>
    public bool EnableIcmp { get; set; } = true;

    public int IcmpTimeoutMs { get; set; } = 2000;

    public int MaxRedirects { get; set; } = 5;

    public int LogRetentionDays { get; set; } = 30;

    public int RetentionSweepMinutes { get; set; } = 60;

    public TimeSpan RequestTimeout => TimeSpan.FromSeconds(Math.Clamp(RequestTimeoutSeconds, 1, 120));

    public TimeSpan IcmpTimeout => TimeSpan.FromMilliseconds(Math.Clamp(IcmpTimeoutMs, 100, 30000));

    public int EffectiveMaxConcurrentChecks => Math.Clamp(MaxConcurrentChecks, 1, 200);

    public int EffectiveMaxRedirects => Math.Clamp(MaxRedirects, 0, 20);

    public int EffectiveSlowThresholdMs => Math.Max(1, SlowThresholdMs);

    public int EffectiveLogRetentionDays => Math.Clamp(LogRetentionDays, 1, 3650);

    public int EffectiveRetentionSweepMinutes => Math.Clamp(RetentionSweepMinutes, 1, 1440);
}
