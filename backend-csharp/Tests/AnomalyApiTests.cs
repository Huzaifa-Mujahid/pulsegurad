using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PulseGuard.Data;
using PulseGuard.Data.Entities;
using PulseGuard.Services;

namespace PulseGuard.Tests;

public class AnomalyApiTests : IClassFixture<MlApiTestFactory>
{
    private readonly MlApiTestFactory _factory;

    public AnomalyApiTests(MlApiTestFactory factory)
    {
        _factory = factory;
        _factory.EnsureDatabaseCreated();
    }

    private async Task<Guid> CreateMonitorAsync(HttpClient client, string name = "Anomaly monitor")
    {
        var response = await client.PostAsJsonAsync("/api/monitors", new
        {
            name = $"{name} {Guid.NewGuid():N}",
            url = "https://example.com",
            intervalSeconds = 300,
            isPublic = false
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ApiTestHelpers.ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private async Task SeedLogsAsync(
        Guid monitorId,
        int count,
        DateTimeOffset start,
        bool success = true,
        int latencyMs = 100)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
        for (var i = 0; i < count; i++)
        {
            db.PingLogs.Add(new PingLog
            {
                MonitorId = monitorId,
                Timestamp = start.AddMinutes(i),
                LatencyMs = latencyMs,
                StatusCode = success ? 200 : 500,
                Success = success
            });
        }

        await db.SaveChangesAsync();
    }

    private void ResetFake(MlDetectResponse? response)
    {
        _factory.MlClient.ThrowWith = null;
        _factory.MlClient.Response = response;
    }

    [Fact]
    public async Task Anomalies_ReturnsMlResultAndSendsOnlyTheRequestedWindow()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("anomaly"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        var monitorId = await CreateMonitorAsync(client);

        var now = DateTimeOffset.UtcNow;
        await SeedLogsAsync(monitorId, 3, now.AddMinutes(-10));
        // Outside the 24h window — must not be sent to the ML service.
        await SeedLogsAsync(monitorId, 1, now.AddHours(-30), latencyMs: 9999);

        var anomalyTime = now.AddMinutes(-5);
        ResetFake(new MlDetectResponse(
            monitorId.ToString("D"),
            true,
            "IsolationForest + z-score",
            3,
            1,
            new MlBaseline(3, 150, 10, 150, 170),
            [new MlAnomaly(
                anomalyTime,
                500,
                0.21,
                4.2,
                "both",
                "Latency 500 ms is 4.20σ from the baseline mean of 150 ms.")]));

        var response = await client.GetAsync($"/api/monitors/{monitorId}/anomalies?hours=24");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);

        Assert.Equal(monitorId, body.GetProperty("monitorId").GetGuid());
        Assert.Equal(24, body.GetProperty("hours").GetInt32());
        Assert.True(body.GetProperty("available").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("message").ValueKind);
        Assert.True(body.GetProperty("sufficientData").GetBoolean());
        Assert.Equal("IsolationForest + z-score", body.GetProperty("method").GetString());
        Assert.Equal(3, body.GetProperty("totalPoints").GetInt32());
        Assert.Equal(1, body.GetProperty("anomalyCount").GetInt32());

        var baseline = body.GetProperty("baseline");
        Assert.Equal(3, baseline.GetProperty("count").GetInt32());
        Assert.Equal(150, baseline.GetProperty("meanMs").GetDouble());
        Assert.Equal(10, baseline.GetProperty("stdDevMs").GetDouble());
        Assert.Equal(150, baseline.GetProperty("medianMs").GetDouble());
        Assert.Equal(170, baseline.GetProperty("p95Ms").GetDouble());

        var anomaly = body.GetProperty("anomalies")[0];
        Assert.Equal(anomalyTime, anomaly.GetProperty("timestamp").GetDateTimeOffset());
        Assert.Equal(500, anomaly.GetProperty("latencyMs").GetDouble());
        Assert.Equal(0.21, anomaly.GetProperty("score").GetDouble());
        Assert.Equal(4.2, anomaly.GetProperty("zScore").GetDouble());
        Assert.Equal("both", anomaly.GetProperty("flaggedBy").GetString());
        Assert.Contains("4.20σ", anomaly.GetProperty("reason").GetString());

        var sent = _factory.MlClient.Requests.Last();
        Assert.Equal(monitorId.ToString("D"), sent.MonitorId);
        Assert.Equal(3, sent.Points.Count);
        Assert.Equal(3.0, sent.ZThreshold);
        Assert.All(sent.Points, point => Assert.True(point.Timestamp >= now.AddHours(-24)));
        Assert.All(sent.Points, point => Assert.Equal(100, point.LatencyMs));
    }

    [Fact]
    public async Task Anomalies_WhenMlIsUnavailable_Returns200WithAvailableFalse()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("anomaly-offline"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        var monitorId = await CreateMonitorAsync(client);
        await SeedLogsAsync(monitorId, 25, DateTimeOffset.UtcNow.AddHours(-2));

        ResetFake(null);

        var response = await client.GetAsync($"/api/monitors/{monitorId}/anomalies");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.False(body.GetProperty("available").GetBoolean());
        Assert.Equal(MlAnomalyService.UnavailableMessage, body.GetProperty("message").GetString());
        Assert.False(body.GetProperty("sufficientData").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("method").ValueKind);
        Assert.Equal(0, body.GetProperty("totalPoints").GetInt32());
        Assert.Equal(0, body.GetProperty("anomalyCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("baseline").ValueKind);
        Assert.Equal(0, body.GetProperty("anomalies").GetArrayLength());
    }

    [Fact]
    public async Task Anomalies_WhenClientThrows_Returns200WithAvailableFalse()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("anomaly-error"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        var monitorId = await CreateMonitorAsync(client);
        await SeedLogsAsync(monitorId, 25, DateTimeOffset.UtcNow.AddHours(-2));

        ResetFake(null);
        _factory.MlClient.ThrowWith = new InvalidOperationException("ml exploded");

        var response = await client.GetAsync($"/api/monitors/{monitorId}/anomalies");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.False(body.GetProperty("available").GetBoolean());
        Assert.Equal(MlAnomalyService.UnavailableMessage, body.GetProperty("message").GetString());

        _factory.MlClient.ThrowWith = null;
    }

    [Fact]
    public async Task Anomalies_InsufficientDataIsPassedThrough()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("anomaly-few"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        var monitorId = await CreateMonitorAsync(client);
        await SeedLogsAsync(monitorId, 5, DateTimeOffset.UtcNow.AddHours(-1));

        ResetFake(new MlDetectResponse(
            monitorId.ToString("D"),
            false,
            "IsolationForest + z-score",
            5,
            0,
            new MlBaseline(5, 100, 0, 100, 100),
            []));

        var response = await client.GetAsync($"/api/monitors/{monitorId}/anomalies");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.True(body.GetProperty("available").GetBoolean());
        Assert.False(body.GetProperty("sufficientData").GetBoolean());
        Assert.Equal(5, body.GetProperty("totalPoints").GetInt32());
        Assert.Equal(0, body.GetProperty("anomalyCount").GetInt32());
        Assert.Equal(0, body.GetProperty("anomalies").GetArrayLength());
    }

    [Fact]
    public async Task Anomalies_ForeignMonitor_Returns404()
    {
        var (ownerToken, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("anomaly-owner"));
        using var ownerClient = ApiTestHelpers.CreateAuthedClient(_factory, ownerToken);
        var monitorId = await CreateMonitorAsync(ownerClient);

        var (otherToken, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("anomaly-other"));
        using var otherClient = ApiTestHelpers.CreateAuthedClient(_factory, otherToken);

        ResetFake(null);

        var response = await otherClient.GetAsync($"/api/monitors/{monitorId}/anomalies");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.Equal("Monitor not found.", body.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("721")]
    [InlineData("abc")]
    public async Task Anomalies_WithInvalidHours_Returns400(string hours)
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("anomaly-bad-hours"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        var monitorId = await CreateMonitorAsync(client);

        ResetFake(null);

        var response = await client.GetAsync($"/api/monitors/{monitorId}/anomalies?hours={hours}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));
    }

    [Fact]
    public async Task Anomalies_RequiresAuthentication()
    {
        using var anonymous = _factory.CreateClient();

        var response = await anonymous.GetAsync($"/api/monitors/{Guid.NewGuid()}/anomalies");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
