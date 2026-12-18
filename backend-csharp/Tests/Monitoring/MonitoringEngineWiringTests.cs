using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using PulseGuard.Monitoring;

namespace PulseGuard.Tests.Monitoring;

public class MonitoringEngineWiringTests : IClassFixture<TestWebAppFactory>
{
    private readonly TestWebAppFactory _factory;

    public MonitoringEngineWiringTests(TestWebAppFactory factory)
    {
        _factory = factory;
        _factory.EnsureDatabaseCreated();
    }

    [Fact]
    public async Task MonitorCreateUpdateDelete_NotifiesMonitoringEngine()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("engine-wiring"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        var engine = _factory.Services.GetRequiredService<MonitoringEngine>();

        var create = await client.PostAsJsonAsync("/api/monitors", new
        {
            name = "Wiring monitor",
            url = "https://wiring.example.com/health",
            intervalSeconds = 300,
            isPublic = false
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var id = (await ApiTestHelpers.ReadJsonAsync(create)).GetProperty("id").GetGuid();
        Assert.True(engine.IsTracking(id));

        var update = await client.PutAsJsonAsync($"/api/monitors/{id}", new
        {
            name = "Wiring monitor updated",
            url = "https://wiring.example.com/status",
            intervalSeconds = 300,
            isPublic = true
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.True(engine.IsTracking(id));

        var delete = await client.DeleteAsync($"/api/monitors/{id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.False(engine.IsTracking(id));
    }
}
