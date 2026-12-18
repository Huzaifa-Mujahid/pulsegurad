using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace PulseGuard.Services;

/// <summary>
/// Loads and caches the Supabase project's JWKS (asymmetric signing keys) so the API can verify
/// Supabase Auth access tokens locally. Keys are refreshed after 10 minutes or on demand.
/// </summary>
public sealed class SupabaseJwksConfigurationManager : IConfigurationManager<OpenIdConnectConfiguration>
{
    public const string HttpClientName = "SupabaseJwks";

    private static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(10);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptions<SupabaseOptions> _optionsAccessor;
    private readonly ILogger<SupabaseJwksConfigurationManager> _logger;
    private readonly SemaphoreSlim _sync = new(1, 1);
    private OpenIdConnectConfiguration? _configuration;
    private DateTimeOffset _expiresAt = DateTimeOffset.MinValue;

    public SupabaseJwksConfigurationManager(
        IHttpClientFactory httpClientFactory,
        IOptions<SupabaseOptions> optionsAccessor,
        ILogger<SupabaseJwksConfigurationManager> logger)
    {
        _httpClientFactory = httpClientFactory;
        _optionsAccessor = optionsAccessor;
        _logger = logger;
    }

    public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancel)
    {
        if (_configuration is not null && DateTimeOffset.UtcNow < _expiresAt)
        {
            return _configuration;
        }

        await _sync.WaitAsync(cancel);
        try
        {
            if (_configuration is not null && DateTimeOffset.UtcNow < _expiresAt)
            {
                return _configuration;
            }

            var options = _optionsAccessor.Value;
            using var client = _httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.GetAsync(options.JwksUrl, cancel);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(cancel);
            var keySet = new JsonWebKeySet(json);
            var signingKeys = keySet.GetSigningKeys();
            if (signingKeys.Count == 0)
            {
                throw new InvalidOperationException(
                    $"Supabase JWKS at {options.JwksUrl} did not contain any signing keys. " +
                    "Enable asymmetric JWT signing keys in Supabase or configure Supabase__JwtSecret.");
            }

            var configuration = new OpenIdConnectConfiguration { Issuer = options.Issuer };
            foreach (var key in signingKeys)
            {
                configuration.SigningKeys.Add(key);
            }

            _configuration = configuration;
            _expiresAt = DateTimeOffset.UtcNow.Add(CacheLifetime);
            _logger.LogDebug("Loaded {KeyCount} Supabase JWT signing key(s).", signingKeys.Count);
            return configuration;
        }
        finally
        {
            _sync.Release();
        }
    }

    public void RequestRefresh() => _expiresAt = DateTimeOffset.MinValue;
}
