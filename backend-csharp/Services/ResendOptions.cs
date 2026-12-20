namespace PulseGuard.Services;

/// <summary>
/// Resend email configuration for alert emails (section "Resend", env vars Resend__ApiKey and
/// Resend__FromEmail, optional Resend__FromName). Secrets come only from configuration.
/// </summary>
public sealed class ResendOptions
{
    public const string SectionName = "Resend";

    public string ApiKey { get; set; } = string.Empty;

    public string FromEmail { get; set; } = string.Empty;

    public string FromName { get; set; } = "PulseGuard";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(FromEmail);

    public string EffectiveApiKey => ApiKey.Trim();

    public string EffectiveFromEmail => FromEmail.Trim();

    public string EffectiveFromName => FromName.Trim();

    /// <summary>Display name + address sent as Resend's "from" field.</summary>
    public string EffectiveFrom => string.IsNullOrWhiteSpace(EffectiveFromName)
        ? EffectiveFromEmail
        : $"{EffectiveFromName} <{EffectiveFromEmail}>";
}
