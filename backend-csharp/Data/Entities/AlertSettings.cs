namespace PulseGuard.Data.Entities;

/// <summary>Per-user alert preferences. One row per user; webhook URLs are stored only for the owner.</summary>
public class AlertSettings
{
    public Guid UserId { get; set; }

    public User? User { get; set; }

    /// <summary>Email alerts go to the account email through the server's Gmail SMTP settings.</summary>
    public bool EmailEnabled { get; set; }

    /// <summary>Official Discord webhook URL, or null when disabled.</summary>
    public string? DiscordWebhookUrl { get; set; }

    /// <summary>Official Slack webhook URL, or null when disabled.</summary>
    public string? SlackWebhookUrl { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
