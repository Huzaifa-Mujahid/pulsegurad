using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using PulseGuard.Data;
using PulseGuard.Services;

namespace PulseGuard.Tests;

/// <summary>
/// Boots the real API with the real controllers/Supabase JWT pipeline, swapping PostgreSQL for an
/// in-memory SQLite database so tests run anywhere without Docker or a live Supabase project.
/// Tests mint HS256 Supabase-style access tokens using the test-only JwtSecret override.
/// </summary>
public class TestWebAppFactory : WebApplicationFactory<Program>
{
    public const string TestSupabaseUrl = "https://test.supabase.co";
    public const string TestSupabaseIssuer = TestSupabaseUrl + "/auth/v1";
    public const string TestSupabaseJwtSecret = "pulseguard-tests-supabase-legacy-jwt-secret-0123456789";
    public const string TestSupabaseAudience = "authenticated";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly IReadOnlyDictionary<string, string?>? _configOverrides;

    public TestWebAppFactory() : this(null)
    {
    }

    protected TestWebAppFactory(IReadOnlyDictionary<string, string?>? configOverrides)
    {
        _configOverrides = configOverrides;
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = "Host=localhost;Port=5432;Database=pulseguard_test;Username=test;Password=test",
                ["Supabase:Url"] = TestSupabaseUrl,
                ["Supabase:JwtSecret"] = TestSupabaseJwtSecret,
                ["Supabase:Audience"] = TestSupabaseAudience,
                // API tests use fakes/real network nothing; engine and retention are tested separately.
                ["Monitoring:Enabled"] = "false",
                ["Resend:ApiKey"] = "",
                ["Resend:FromEmail"] = ""
            };
            if (_configOverrides is not null)
            {
                foreach (var pair in _configOverrides)
                {
                    settings[pair.Key] = pair.Value;
                }
            }

            config.AddInMemoryCollection(settings);
        });

        builder.ConfigureServices(services =>
        {
            var toRemove = services.Where(d =>
                    d.ServiceType == typeof(DbContextOptions<PulseGuardDbContext>)
                    || d.ServiceType == typeof(DbContextOptions)
                    || d.ServiceType == typeof(PulseGuardDbContext)
                    || (d.ServiceType.IsGenericType
                        && d.ServiceType.GetGenericTypeDefinition() == typeof(IDbContextOptionsConfiguration<>))
                    || (d.ServiceType.FullName?.Contains(nameof(PulseGuardDbContext), StringComparison.Ordinal) == true
                        && d.ServiceType.FullName.Contains("DbContextOptions", StringComparison.Ordinal)))
                .ToList();

            foreach (var descriptor in toRemove)
            {
                services.Remove(descriptor);
            }

            services.AddDbContext<PulseGuardDbContext>(options => options.UseSqlite(_connection));
            ConfigureAdditionalServices(services);
        });
    }

    /// <summary>Overridden by focused test factories to swap senders/checkers with fakes.</summary>
    protected virtual void ConfigureAdditionalServices(IServiceCollection services)
    {
    }

    public void EnsureDatabaseCreated()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
        db.Database.EnsureCreated();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
        }
    }
}

public static class ApiTestHelpers
{
    /// <summary>Mints an HS256 access token with Supabase Auth claims for tests only.</summary>
    public static string CreateTestToken(
        Guid userId,
        string? email,
        DateTimeOffset? expiresAt = null,
        string issuer = TestWebAppFactory.TestSupabaseIssuer,
        string audience = TestWebAppFactory.TestSupabaseAudience,
        string? role = "authenticated",
        string? jwtSecret = null,
        bool includeSub = true,
        string? subject = null)
    {
        var now = DateTimeOffset.UtcNow;
        var expiry = expiresAt ?? now.AddHours(1);
        var notBefore = (expiry <= now ? expiry : now).AddMinutes(-1).UtcDateTime;
        var claims = new List<Claim>();
        if (includeSub)
        {
            claims.Add(new Claim(JwtRegisteredClaimNames.Sub, subject ?? userId.ToString()));
        }

        if (email is not null)
        {
            claims.Add(new Claim(JwtRegisteredClaimNames.Email, email));
        }

        if (role is not null)
        {
            claims.Add(new Claim("role", role));
        }

        var key = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes(jwtSecret ?? TestWebAppFactory.TestSupabaseJwtSecret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            notBefore: notBefore,
            expires: expiry.UtcDateTime,
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>
    /// Represents a Supabase Auth user: mints a valid access token and calls <c>/api/auth/me</c>
    /// so the API provisions the local <c>Users</c> profile row on first authenticated request.
    /// </summary>
    public static async Task<(string Token, Guid UserId)> CreateUserAsync(
        HttpClient client,
        string email)
    {
        var userId = Guid.NewGuid();
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var token = CreateTestToken(userId, normalizedEmail);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(userId, body.RootElement.GetProperty("id").GetGuid());
        Assert.Equal(normalizedEmail, body.RootElement.GetProperty("email").GetString());
        return (token, userId);
    }

    public static HttpClient CreateAuthedClient(TestWebAppFactory factory, string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@example.com";

    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
