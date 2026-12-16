namespace PulseGuard.Services;

public class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "PulseGuard";

    public string Audience { get; set; } = "PulseGuard";

    public string Secret { get; set; } = string.Empty;

    /// <summary>Token lifetime in minutes. Defaults to 7 days.</summary>
    public int ExpiryMinutes { get; set; } = 7 * 24 * 60;
}
