namespace PulseGuard.Services;

/// <summary>
/// Supabase project configuration. The frontend signs users in with Supabase Auth; this API
/// verifies the Supabase-issued access tokens (asymmetric JWKS by default, or legacy HS256 JWT
/// secret when explicitly configured) and stores app data in the project's PostgreSQL database.
/// </summary>
public class SupabaseOptions
{
    public const string SectionName = "Supabase";

    /// <summary>Project URL, e.g. <c>https://abcdefghijklm.supabase.co</c>.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// Optional legacy shared JWT secret (HS256). Leave empty to verify tokens with the project's
    /// JWKS endpoint (<c>/auth/v1/.well-known/jwks.json</c>), which is the recommended setup.
    /// </summary>
    public string JwtSecret { get; set; } = string.Empty;

    public string Audience { get; set; } = "authenticated";

    public string NormalizedUrl => Url.Trim().TrimEnd('/');

    public string Issuer => $"{NormalizedUrl}/auth/v1";

    public string JwksUrl => $"{Issuer}/.well-known/jwks.json";

    public bool UsesJwks => string.IsNullOrWhiteSpace(JwtSecret);
}
