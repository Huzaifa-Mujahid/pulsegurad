using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace PulseGuard.Tests;

/// <summary>API host configured in asymmetric JWKS mode (no legacy shared secret).</summary>
public sealed class JwksTestFactory : TestWebAppFactory
{
    public ECDsa SigningKey { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public string KeyId { get; } = "test-es256-kid";

    internal StaticJwksHandler Handler { get; }

    public JwksTestFactory()
        : base(new Dictionary<string, string?>
        {
            ["Supabase:JwtSecret"] = ""
        })
    {
        Handler = new StaticJwksHandler(BuildJwksJson(SigningKey, KeyId));
    }

    protected override void ConfigureAdditionalServices(IServiceCollection services)
    {
        services.RemoveAll<IHttpClientFactory>();
        services.AddSingleton<IHttpClientFactory>(new StaticHttpClientFactory(Handler));
    }

    internal static string BuildJwksJson(ECDsa key, string kid)
    {
        var parameters = key.ExportParameters(includePrivateParameters: false);
        var jwk = new Dictionary<string, string>
        {
            ["kty"] = "EC",
            ["crv"] = "P-256",
            ["x"] = Base64UrlEncoder.Encode(parameters.Q.X!),
            ["y"] = Base64UrlEncoder.Encode(parameters.Q.Y!),
            ["kid"] = kid,
            ["alg"] = "ES256",
            ["use"] = "sig"
        };
        return JsonSerializer.Serialize(new { keys = new[] { jwk } });
    }

    public static string CreateEs256Token(ECDsa key, string kid, Guid userId, string email)
    {
        var now = DateTimeOffset.UtcNow;
        var securityKey = new ECDsaSecurityKey(key) { KeyId = kid };
        var credentials = new SigningCredentials(securityKey, "ES256");
        var token = new JwtSecurityToken(
            issuer: TestWebAppFactory.TestSupabaseIssuer,
            audience: TestWebAppFactory.TestSupabaseAudience,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, email),
                new Claim("role", "authenticated")
            ],
            notBefore: now.AddMinutes(-1).UtcDateTime,
            expires: now.AddHours(1).UtcDateTime,
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    internal sealed class StaticJwksHandler(string json) : HttpMessageHandler
    {
        private int _requests;

        public int Requests => Volatile.Read(ref _requests);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            Assert.Equal("https://test.supabase.co/auth/v1/.well-known/jwks.json", request.RequestUri!.ToString());
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            return Task.FromResult(response);
        }
    }

    private sealed class StaticHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}

public class JwksAuthTests : IClassFixture<JwksTestFactory>
{
    private readonly JwksTestFactory _factory;

    public JwksAuthTests(JwksTestFactory factory)
    {
        _factory = factory;
        _factory.EnsureDatabaseCreated();
    }

    [Fact]
    public async Task Es256Token_IsVerifiedWithSupabaseJwks_AndProvisionsUser()
    {
        var userId = Guid.NewGuid();
        var email = ApiTestHelpers.UniqueEmail("jwks");
        var token = JwksTestFactory.CreateEs256Token(_factory.SigningKey, _factory.KeyId, userId, email);

        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var monitors = await client.GetAsync("/api/monitors");
        Assert.Equal(HttpStatusCode.OK, monitors.StatusCode);

        var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(me);
        Assert.Equal(userId, body.GetProperty("id").GetGuid());
        Assert.Equal(email, body.GetProperty("email").GetString());
        Assert.Equal("Free", body.GetProperty("plan").GetString());

        // JWKS is cached: a second request does not refetch the key set.
        Assert.Equal(1, _factory.Handler.Requests);
    }

    [Fact]
    public async Task Es256Token_SignedWithDifferentKey_Returns401()
    {
        using var attackerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var token = JwksTestFactory.CreateEs256Token(
            attackerKey,
            _factory.KeyId,
            Guid.NewGuid(),
            ApiTestHelpers.UniqueEmail("jwks-attacker"));

        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        var response = await client.GetAsync("/api/monitors");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
