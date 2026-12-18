using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PulseGuard.Data;

namespace PulseGuard.Tests;

public class AuthApiTests : IClassFixture<TestWebAppFactory>
{
    private readonly TestWebAppFactory _factory;

    public AuthApiTests(TestWebAppFactory factory)
    {
        _factory = factory;
        _factory.EnsureDatabaseCreated();
    }

    [Fact]
    public async Task Me_WithValidSupabaseToken_ProvisionsFreeUser()
    {
        var email = ApiTestHelpers.UniqueEmail("huzaifa");
        var userId = Guid.NewGuid();
        var token = ApiTestHelpers.CreateTestToken(userId, $"  {email.ToUpperInvariant()}  ");

        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        var response = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.Equal(userId, body.GetProperty("id").GetGuid());
        Assert.Equal(email, body.GetProperty("email").GetString());
        Assert.Equal("Free", body.GetProperty("plan").GetString());
        Assert.True(body.GetProperty("createdAt").GetDateTimeOffset() <= DateTimeOffset.UtcNow.AddSeconds(5));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
        var saved = await db.Users.SingleAsync(u => u.Id == userId);
        Assert.Equal(email, saved.Email);
        Assert.Equal(PulseGuard.Data.Entities.UserPlan.Free, saved.Plan);

        // Calling /me again reuses the same local profile row.
        var second = await ApiTestHelpers.ReadJsonAsync(await client.GetAsync("/api/auth/me"));
        Assert.Equal(userId, second.GetProperty("id").GetGuid());
        Assert.Equal(1, await db.Users.CountAsync(u => u.Id == userId));
    }

    [Fact]
    public async Task AuthenticatedRequest_WithoutProfile_IsProvisionedBeforeProtectedEndpoint()
    {
        // A brand-new Supabase user calling monitors directly (without /api/auth/me first) still works.
        var userId = Guid.NewGuid();
        var email = ApiTestHelpers.UniqueEmail("direct-provision");
        var token = ApiTestHelpers.CreateTestToken(userId, email);
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);

        var response = await client.GetAsync("/api/monitors");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
        Assert.True(await db.Users.AnyAsync(u => u.Id == userId && u.Email == email));
    }

    [Fact]
    public async Task ProtectedEndpoints_WithoutToken_Return401()
    {
        using var client = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/monitors")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-real-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/monitors")).StatusCode);
    }

    [Fact]
    public async Task InvalidSupabaseTokens_Return401()
    {
        var userId = Guid.NewGuid();
        var email = ApiTestHelpers.UniqueEmail("invalid-token");
        var now = DateTimeOffset.UtcNow;

        var invalidTokens = new Dictionary<string, string>
        {
            ["expired"] = ApiTestHelpers.CreateTestToken(userId, email, expiresAt: now.AddMinutes(-10)),
            ["wrong-issuer"] = ApiTestHelpers.CreateTestToken(userId, email, issuer: "https://other.supabase.co/auth/v1"),
            ["wrong-audience"] = ApiTestHelpers.CreateTestToken(userId, email, audience: "anon"),
            ["wrong-secret"] = ApiTestHelpers.CreateTestToken(userId, email, jwtSecret: "a-different-secret-key-0123456789-abcdef"),
            ["missing-sub"] = ApiTestHelpers.CreateTestToken(userId, email, includeSub: false),
            ["non-guid-sub"] = ApiTestHelpers.CreateTestToken(Guid.NewGuid(), email, subject: "not-a-guid"),
            ["missing-email"] = ApiTestHelpers.CreateTestToken(userId, email: null),
            ["anon-role"] = ApiTestHelpers.CreateTestToken(userId, email, role: "anon"),
            ["service-role"] = ApiTestHelpers.CreateTestToken(userId, email, role: "service_role")
        };

        foreach (var (name, token) in invalidTokens)
        {
            using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
            var response = await client.GetAsync("/api/monitors");
            Assert.True(
                response.StatusCode == HttpStatusCode.Unauthorized,
                $"Expected 401 for token '{name}', got {(int)response.StatusCode}.");
            var content = await response.Content.ReadAsStringAsync();
            if (!string.IsNullOrWhiteSpace(content))
            {
                using var doc = System.Text.Json.JsonDocument.Parse(content);
                Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("error").GetString()));
            }
        }
    }

    [Fact]
    public async Task LocalRegisterAndLoginEndpoints_AreRemoved()
    {
        using var client = _factory.CreateClient();

        var register = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email = ApiTestHelpers.UniqueEmail("removed-register"),
            password = "Password123!"
        });
        var login = await client.PostAsJsonAsync("/api/auth/login", new
        {
            email = ApiTestHelpers.UniqueEmail("removed-login"),
            password = "Password123!"
        });

        Assert.Equal(HttpStatusCode.NotFound, register.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
    }

    [Fact]
    public async Task Health_ReturnsOk()
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.Equal("ok", body.GetProperty("status").GetString());
    }
}
