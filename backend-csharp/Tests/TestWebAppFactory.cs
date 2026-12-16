using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PulseGuard.Data;

namespace PulseGuard.Tests;

/// <summary>
/// Boots the real API with the real controllers/JWT pipeline, swapping PostgreSQL for an in-memory
/// SQLite database so tests run anywhere without Docker.
/// </summary>
public class TestWebAppFactory : WebApplicationFactory<Program>
{
    public const string TestJwtSecret = "pulseguard-test-secret-key-0123456789-abcdef";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public TestWebAppFactory()
    {
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = "Host=localhost;Port=5432;Database=pulseguard_test;Username=test;Password=test",
                ["Jwt:Secret"] = TestJwtSecret,
                ["Jwt:Issuer"] = "PulseGuard",
                ["Jwt:Audience"] = "PulseGuard",
                ["Jwt:ExpiryMinutes"] = "60",
                // API tests use fakes/real network nothing; engine and retention are tested separately.
                ["Monitoring:Enabled"] = "false"
            });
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
        });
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
    public static async Task<(string Token, Guid UserId)> RegisterAsync(
        HttpClient client,
        string email,
        string password = "Password123!")
    {
        var response = await client.PostAsJsonAsync("/api/auth/register", new { email, password });
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var token = body.RootElement.GetProperty("token").GetString();
        var userId = body.RootElement.GetProperty("user").GetProperty("id").GetGuid();
        Assert.False(string.IsNullOrWhiteSpace(token));
        return (token!, userId);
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
