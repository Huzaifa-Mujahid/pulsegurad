using System.ComponentModel.DataAnnotations;

namespace PulseGuard.Contracts;

/// <summary>Alert notification preferences for the logged-in user (never includes SMTP credentials).</summary>
public record AlertSettingsResponse(
    bool EmailEnabled,
    string AccountEmail,
    bool SmtpConfigured,
    string? DiscordWebhookUrl,
    string? SlackWebhookUrl,
    DateTimeOffset? UpdatedAt);

/// <summary>Full replacement body for alert settings. Blank webhook URLs clear that channel.</summary>
public class UpdateAlertSettingsRequest
{
    public bool EmailEnabled { get; set; }

    [StringLength(2048, ErrorMessage = "Discord webhook URL must be at most 2048 characters.")]
    public string? DiscordWebhookUrl { get; set; }

    [StringLength(2048, ErrorMessage = "Slack webhook URL must be at most 2048 characters.")]
    public string? SlackWebhookUrl { get; set; }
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
