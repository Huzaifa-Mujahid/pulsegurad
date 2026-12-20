namespace PulseGuard.Contracts;

/// <summary>Alert notification preferences for the logged-in user (never includes email provider credentials).</summary>
public record AlertSettingsResponse(
    bool EmailEnabled,
    string AccountEmail,
    bool EmailConfigured,
    DateTimeOffset? UpdatedAt);

/// <summary>Full replacement body for alert settings.</summary>
public class UpdateAlertSettingsRequest
{
    public bool EmailEnabled { get; set; }
}

/// <summary>Result of attempting to deliver a test alert through one channel.</summary>
public record AlertChannelResult(
    string Channel,
    bool Sent,
    string? Detail,
    string? Error);

/// <summary>Per-channel results of the alert test button. A failing channel does not hide the others.</summary>
public record AlertTestResponse(
    IReadOnlyList<AlertChannelResult> Results);
