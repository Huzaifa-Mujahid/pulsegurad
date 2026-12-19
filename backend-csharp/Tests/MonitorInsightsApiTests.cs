using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PulseGuard.Data;
using PulseGuard.Data.Entities;

namespace PulseGuard.Tests;

public class MonitorInsightsApiTests : IClassFixture<TestWebAppFactory>
{
    private readonly TestWebAppFactory _factory;

    public MonitorInsightsApiTests(TestWebAppFactory factory)
    {
        _factory = factory;
        _factory.EnsureDatabaseCreated();
    }

    private async Task<Guid> CreateMonitorAsync(HttpClient client, string name, string url = "https://example.com")
    {
        var response = await client.PostAsJsonAsync("/api/monitors", new
        {
            name,
            url,
            intervalSeconds = 300,
            isPublic = false
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ApiTestHelpers.ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private async Task WithDbAsync(Func<PulseGuardDbContext, Task> action)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
        await action(db);
    }

    [Fact]
    public async Task Overview_ComputesRollupCountsBucketsAndLastCheck()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("overview"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);

        var monitorA = await CreateMonitorAsync(client, "Alpha API");
        var monitorB = await CreateMonitorAsync(client, "Beta Site");
        var now = DateTimeOffset.UtcNow;
        var certExpiry = now.AddDays(60);

        await WithDbAsync(async db =>
        {
            var a = await db.Monitors.SingleAsync(m => m.Id == monitorA);
            a.Status = MonitorStatus.Operational;

            db.PingLogs.AddRange(
                new PingLog { MonitorId = monitorA, Timestamp = now.AddMinutes(-30), LatencyMs = 100, StatusCode = 200, Success = true, DnsMs = 10, CertificateExpiresAt = certExpiry },
                new PingLog { MonitorId = monitorA, Timestamp = now.AddMinutes(-20), LatencyMs = 300, StatusCode = 200, Success = true, DnsMs = 20, CertificateExpiresAt = certExpiry },
                new PingLog { MonitorId = monitorA, Timestamp = now.AddMinutes(-10), LatencyMs = 0, StatusCode = 500, Success = false, Error = "HTTP 500" },
                // Outside the 24h window — must be ignored.
                new PingLog { MonitorId = monitorA, Timestamp = now.AddHours(-30), LatencyMs = 9999, Success = true });
            await db.SaveChangesAsync();
        });

        var response = await client.GetAsync("/api/monitors/overview?hours=24&buckets=4");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);

        Assert.Equal(24, body.GetProperty("hours").GetInt32());
        Assert.Equal(4, body.GetProperty("bucketCount").GetInt32());
        Assert.Equal(2, body.GetProperty("totalMonitors").GetInt32());
        Assert.Equal(1, body.GetProperty("operationalCount").GetInt32());
        Assert.Equal(0, body.GetProperty("degradedCount").GetInt32());
        Assert.Equal(0, body.GetProperty("downCount").GetInt32());
        Assert.Equal(1, body.GetProperty("pendingCount").GetInt32());
        Assert.Equal(66.67, body.GetProperty("uptimePercent").GetDouble(), 2);
        Assert.Equal(200, body.GetProperty("avgLatencyMs").GetDouble(), 1);

        var monitors = body.GetProperty("monitors");
        Assert.Equal(2, monitors.GetArrayLength());

        var itemA = monitors.EnumerateArray().Single(m => m.GetProperty("id").GetGuid() == monitorA);
        Assert.Equal("Alpha API", itemA.GetProperty("name").GetString());
        Assert.Equal("Operational", itemA.GetProperty("status").GetString());
        Assert.Equal(3, itemA.GetProperty("checkCount").GetInt32());
        Assert.Equal(66.67, itemA.GetProperty("uptimePercent").GetDouble(), 2);
        Assert.Equal(200, itemA.GetProperty("avgLatencyMs").GetDouble(), 1);
        Assert.False(itemA.GetProperty("lastSuccess").GetBoolean());
        Assert.Equal(0, itemA.GetProperty("lastLatencyMs").GetInt32());
        Assert.True(itemA.GetProperty("lastCheckedAt").GetDateTimeOffset() > now.AddMinutes(-11));

        // All three in-window checks fall in the final 6-hour bucket.
        var bucketsA = itemA.GetProperty("buckets");
        Assert.Equal(4, bucketsA.GetArrayLength());
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(0, bucketsA[i].GetProperty("checkCount").GetInt32());
            Assert.Equal(System.Text.Json.JsonValueKind.Null, bucketsA[i].GetProperty("uptimePercent").ValueKind);
            Assert.Equal(System.Text.Json.JsonValueKind.Null, bucketsA[i].GetProperty("avgLatencyMs").ValueKind);
        }

        Assert.Equal(3, bucketsA[3].GetProperty("checkCount").GetInt32());
        Assert.Equal(66.67, bucketsA[3].GetProperty("uptimePercent").GetDouble(), 2);
        Assert.Equal(200, bucketsA[3].GetProperty("avgLatencyMs").GetDouble(), 1);

        var itemB = monitors.EnumerateArray().Single(m => m.GetProperty("id").GetGuid() == monitorB);
        Assert.Equal("Pending", itemB.GetProperty("status").GetString());
        Assert.Equal(0, itemB.GetProperty("checkCount").GetInt32());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, itemB.GetProperty("uptimePercent").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, itemB.GetProperty("avgLatencyMs").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, itemB.GetProperty("lastCheckedAt").ValueKind);
        Assert.Equal(0, itemB.GetProperty("buckets").EnumerateArray().Sum(b => b.GetProperty("checkCount").GetInt32()));
    }

    [Fact]
    public async Task Detail_ReturnsStatsSeriesRecentLogsAndIncidents()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("detail"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        var monitorId = await CreateMonitorAsync(client, "Zoverex API", "https://api.zoverex.com/health");

        var now = DateTimeOffset.UtcNow;
        var certExpiry = now.AddDays(90);
        var closedStart = now.AddDays(-5);
        var openStart = now.AddMinutes(-2);
        var openIncidentId = Guid.NewGuid();

        await WithDbAsync(async db =>
        {
            db.PingLogs.AddRange(
                new PingLog { MonitorId = monitorId, Timestamp = now.AddHours(-25), LatencyMs = 7777, Success = true },
                new PingLog { MonitorId = monitorId, Timestamp = now.AddMinutes(-20), LatencyMs = 120, StatusCode = 200, Success = true, DnsMs = 12, CertificateExpiresAt = certExpiry },
                new PingLog { MonitorId = monitorId, Timestamp = now.AddMinutes(-10), LatencyMs = 5000, StatusCode = null, Success = false, Error = "Request timed out." },
                new PingLog { MonitorId = monitorId, Timestamp = now.AddMinutes(-5), LatencyMs = 180, StatusCode = 200, Success = true, DnsMs = 8, CertificateExpiresAt = certExpiry });

            db.Incidents.AddRange(
                new Incident { Id = Guid.NewGuid(), MonitorId = monitorId, StartedAt = closedStart, EndedAt = closedStart.AddMinutes(10), Reason = "HTTP 503" },
                new Incident { Id = openIncidentId, MonitorId = monitorId, StartedAt = openStart, EndedAt = null, Reason = "3 consecutive failures" });
            await db.SaveChangesAsync();
        });

        var response = await client.GetAsync(
            $"/api/monitors/{monitorId}/detail?hours=24&buckets=6&logLimit=2&incidentLimit=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);

        var monitor = body.GetProperty("monitor");
        Assert.Equal(monitorId, monitor.GetProperty("id").GetGuid());
        Assert.Equal("Zoverex API", monitor.GetProperty("name").GetString());
        Assert.Equal("https://api.zoverex.com/health", monitor.GetProperty("url").GetString());

        var stats = body.GetProperty("stats");
        Assert.Equal(24, stats.GetProperty("hours").GetInt32());
        Assert.Equal(2000, stats.GetProperty("slowThresholdMs").GetInt32());
        Assert.Equal(3, stats.GetProperty("checkCount").GetInt32());
        Assert.Equal(2, stats.GetProperty("successCount").GetInt32());
        Assert.Equal(1, stats.GetProperty("failureCount").GetInt32());
        Assert.Equal(66.67, stats.GetProperty("uptimePercent").GetDouble(), 2);
        Assert.Equal(150, stats.GetProperty("avgLatencyMs").GetDouble(), 1);
        Assert.Equal(10, stats.GetProperty("avgDnsMs").GetDouble(), 1);
        Assert.True(stats.GetProperty("lastCheckedAt").GetDateTimeOffset() > now.AddMinutes(-6));
        Assert.Equal(180, stats.GetProperty("lastLatencyMs").GetInt32());
        Assert.True(stats.GetProperty("lastSuccess").GetBoolean());
        Assert.Equal(200, stats.GetProperty("lastStatusCode").GetInt32());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, stats.GetProperty("lastError").ValueKind);
        Assert.True(Math.Abs((stats.GetProperty("certificateExpiresAt").GetDateTimeOffset() - certExpiry).TotalSeconds) < 1);
        Assert.Equal(1, stats.GetProperty("openIncidentCount").GetInt32());
        Assert.True(Math.Abs((stats.GetProperty("lastIncidentAt").GetDateTimeOffset() - openStart).TotalSeconds) < 1);

        var series = body.GetProperty("series");
        Assert.Equal(6, series.GetArrayLength());
        Assert.Equal(3, series.EnumerateArray().Sum(b => b.GetProperty("checkCount").GetInt32()));

        // Newest first, limited to 2, and the 25h-old log is excluded.
        var logs = body.GetProperty("logs");
        Assert.Equal(2, logs.GetArrayLength());
        Assert.Equal(180, logs[0].GetProperty("latencyMs").GetInt32());
        Assert.True(logs[0].GetProperty("success").GetBoolean());
        Assert.Equal(8, logs[0].GetProperty("dnsMs").GetInt32());
        Assert.Equal(5000, logs[1].GetProperty("latencyMs").GetInt32());
        Assert.False(logs[1].GetProperty("success").GetBoolean());
        Assert.Equal("Request timed out.", logs[1].GetProperty("error").GetString());

        var incidents = body.GetProperty("incidents");
        Assert.Equal(1, incidents.GetArrayLength());
        Assert.Equal(openIncidentId, incidents[0].GetProperty("id").GetGuid());
        Assert.Equal("3 consecutive failures", incidents[0].GetProperty("reason").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, incidents[0].GetProperty("endedAt").ValueKind);
        Assert.True(incidents[0].GetProperty("durationSeconds").GetInt32() >= 90);
    }

    [Fact]
    public async Task Detail_ForOtherUsersMonitorOrMissing_Returns404()
    {
        var (ownerToken, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("detail-owner"));
        var (intruderToken, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("detail-intruder"));
        using var owner = ApiTestHelpers.CreateAuthedClient(_factory, ownerToken);
        using var intruder = ApiTestHelpers.CreateAuthedClient(_factory, intruderToken);

        var monitorId = await CreateMonitorAsync(owner, "Private API");
        await WithDbAsync(async db =>
        {
            db.PingLogs.Add(new PingLog
            {
                MonitorId = monitorId,
                Timestamp = DateTimeOffset.UtcNow.AddMinutes(-1),
                LatencyMs = 99,
                Success = true
            });
            await db.SaveChangesAsync();
        });

        var hidden = await intruder.GetAsync($"/api/monitors/{monitorId}/detail");
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        var hiddenBody = await ApiTestHelpers.ReadJsonAsync(hidden);
        Assert.False(string.IsNullOrWhiteSpace(hiddenBody.GetProperty("error").GetString()));

        var missing = await owner.GetAsync($"/api/monitors/{Guid.NewGuid()}/detail");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Overview_ForNewUser_ReturnsEmptyRollup()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("empty-overview"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);

        var response = await client.GetAsync("/api/monitors/overview");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);

        Assert.Equal(24, body.GetProperty("hours").GetInt32());
        Assert.Equal(30, body.GetProperty("bucketCount").GetInt32());
        Assert.Equal(0, body.GetProperty("totalMonitors").GetInt32());
        Assert.Equal(0, body.GetProperty("monitors").GetArrayLength());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, body.GetProperty("uptimePercent").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, body.GetProperty("avgLatencyMs").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, body.GetProperty("lastCheckedAt").ValueKind);
    }

    [Theory]
    [InlineData("overview?hours=0")]
    [InlineData("overview?hours=721")]
    [InlineData("overview?buckets=0")]
    [InlineData("overview?buckets=61")]
    [InlineData("overview?hours=abc")]
    public async Task Overview_WithInvalidQuery_Returns400(string query)
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("bad-overview"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);

        var response = await client.GetAsync($"/api/monitors/{query}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));
    }

    [Theory]
    [InlineData("hours=0")]
    [InlineData("hours=721")]
    [InlineData("buckets=0")]
    [InlineData("buckets=61")]
    [InlineData("logLimit=0")]
    [InlineData("logLimit=201")]
    [InlineData("incidentLimit=0")]
    [InlineData("incidentLimit=101")]
    public async Task Detail_WithInvalidQuery_Returns400(string query)
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("bad-detail"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        // Slugs are globally unique (public status pages), so each theory row needs its own name.
        var monitorId = await CreateMonitorAsync(client, $"Bad query target {Guid.NewGuid():N}");

        var response = await client.GetAsync($"/api/monitors/{monitorId}/detail?{query}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));
    }

    [Fact]
    public async Task InsightsEndpoints_RequireAuthentication()
    {
        using var anonymous = _factory.CreateClient();

        var overview = await anonymous.GetAsync("/api/monitors/overview");
        Assert.Equal(HttpStatusCode.Unauthorized, overview.StatusCode);

        var detail = await anonymous.GetAsync($"/api/monitors/{Guid.NewGuid()}/detail");
        Assert.Equal(HttpStatusCode.Unauthorized, detail.StatusCode);
    }

    [Fact]
    public async Task Cors_PreflightAllowsConfiguredFrontendOrigin()
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/monitors");
        request.Headers.Add("Origin", "http://localhost:5173");
        request.Headers.Add("Access-Control-Request-Method", "GET");
        request.Headers.Add("Access-Control-Request-Headers", "authorization");

        var response = await client.SendAsync(request);

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal("http://localhost:5173", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }
}
