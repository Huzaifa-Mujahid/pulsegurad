using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PulseGuard.Data;
using PulseGuard.Data.Entities;

namespace PulseGuard.Tests;

/// <summary>
/// The default test host has no ML configuration, so the real <c>MlAnomalyClient</c> must report
/// the feature as unavailable without making any network call or failing the endpoint.
/// </summary>
public class AnomalyFallbackTests : IClassFixture<TestWebAppFactory>
{
    private readonly TestWebAppFactory _factory;

    public AnomalyFallbackTests(TestWebAppFactory factory)
    {
        _factory = factory;
        _factory.EnsureDatabaseCreated();
    }

    [Fact]
    public async Task Anomalies_WithoutMlConfiguration_Returns200AvailableFalse()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("anomaly-unconfigured"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);

        var create = await client.PostAsJsonAsync("/api/monitors", new
        {
            name = $"Unconfigured ML {Guid.NewGuid():N}",
            url = "https://example.com",
            intervalSeconds = 300,
            isPublic = false
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var monitorId = (await ApiTestHelpers.ReadJsonAsync(create)).GetProperty("id").GetGuid();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
            var now = DateTimeOffset.UtcNow;
            for (var i = 0; i < 25; i++)
            {
                db.PingLogs.Add(new PingLog
                {
                    MonitorId = monitorId,
                    Timestamp = now.AddMinutes(-30 + i),
                    LatencyMs = 100,
                    StatusCode = 200,
                    Success = true
                });
            }

            await db.SaveChangesAsync();
        }

        var response = await client.GetAsync($"/api/monitors/{monitorId}/anomalies?hours=24");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.False(body.GetProperty("available").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("message").GetString()));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("baseline").ValueKind);
        Assert.Equal(0, body.GetProperty("anomalies").GetArrayLength());
    }
}
