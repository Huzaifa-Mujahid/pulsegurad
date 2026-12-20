namespace PulseGuard.Data.Entities;

/// <summary>Per-user alert preferences. One row per user; the email address comes from the account.</summary>
public class AlertSettings
{
    public Guid UserId { get; set; }

    public User? User { get; set; }

    /// <summary>Email alerts go to the account email through the server's Gmail SMTP settings.</summary>
    public bool EmailEnabled { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
