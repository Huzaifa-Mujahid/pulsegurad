namespace PulseGuard.Services;

/// <summary>
/// Gmail SMTP credentials for alert emails (section "Gmail", env vars Gmail__Email and
/// Gmail__AppPassword). Secrets come only from configuration; never hard-code them.
/// </summary>
public sealed class GmailOptions
{
    public const string SectionName = "Gmail";

    public string Email { get; set; } = string.Empty;

    public string AppPassword { get; set; } = string.Empty;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Email) && !string.IsNullOrWhiteSpace(AppPassword);

    public string EffectiveEmail => Email.Trim();

    /// <summary>Gmail app passwords are shown with spaces; strip all whitespace before signing in.</summary>
    public string EffectiveAppPassword => new string(AppPassword.Where(c => !char.IsWhiteSpace(c)).ToArray());
}
