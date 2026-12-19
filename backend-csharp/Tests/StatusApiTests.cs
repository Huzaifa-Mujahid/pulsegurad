using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PulseGuard.Data;
using PulseGuard.Data.Entities;

namespace PulseGuard.Tests;

public class StatusApiTests : IClassFixture<TestWebAppFactory>
{
    private readonly TestWebAppFactory _factory;

    public StatusApiTests(TestWebAppFactory factory)
    {
        _factory = factory;
        _factory.EnsureDatabaseCreated();
    }

    private static async Task<Guid> CreateMonitorAsync(
        HttpClient client,
        string name,
        string url = "https://example.com",
        bool isPublic = false,
        string? slug = null)
    {
        var response = await client.PostAsJsonAsync("/api/monitors", new
        {
            name,
            url,
            intervalSeconds = 300,
            isPublic,
            slug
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
    public async Task PublicStatus_Returns30DayAggregatesAndOnlyPublicMonitorData()
    {
        var email = ApiTestHelpers.UniqueEmail("status-public");
        var (token, _) = await ApiTestHelpers.CreateUserAsync(_factory.CreateClient(), email);
        using var authed = ApiTestHelpers.CreateAuthedClient(_factory, token);

        var publicId = await CreateMonitorAsync(
            authed, "Status Public API", "https://status-public.example.com/health",
            isPublic: true, slug: "status-public-main");
        var privateId = await CreateMonitorAsync(
            authed, "Secret Private", "https://private-secret.example.com/token-123");
        var otherUserId = Guid.NewGuid();
        var otherEmail = ApiTestHelpers.UniqueEmail("status-other");
        var (otherToken, _) = await ApiTestHelpers.CreateUserAsync(_factory.CreateClient(), otherEmail);
        using var other = ApiTestHelpers.CreateAuthedClient(_factory, otherToken);
        await CreateMonitorAsync(other, "Other User Site", "https://other.example.com", isPublic: true, slug: "status-other");

        var now = DateTimeOffset.UtcNow;
        await WithDbAsync(async db =>
        {
            var monitor = await db.Monitors.SingleAsync(m => m.Id == publicId);
            monitor.Status = MonitorStatus.Operational;

            db.PingLogs.AddRange(
                new PingLog { MonitorId = publicId, Timestamp = now.AddMinutes(-40), LatencyMs = 100, StatusCode = 200, Success = true },
                new PingLog { MonitorId = publicId, Timestamp = now.AddMinutes(-20), LatencyMs = 300, StatusCode = 200, Success = true },
                new PingLog { MonitorId = publicId, Timestamp = now.AddMinutes(-5), LatencyMs = 0, StatusCode = 503, Success = false, Error = "HTTP 503" },
                // Outside the 30-day window - must be ignored.
                new PingLog { MonitorId = publicId, Timestamp = now.AddDays(-31), LatencyMs = 9999, StatusCode = 200, Success = true },
                // Private monitor log - must never appear in the public payload.
                new PingLog { MonitorId = privateId, Timestamp = now.AddMinutes(-10), LatencyMs = 777, StatusCode = 200, Success = true });

            db.Incidents.AddRange(
                new Incident
                {
                    MonitorId = publicId,
                    StartedAt = now.AddHours(-3),
                    EndedAt = now.AddHours(-2).AddMinutes(-46),
                    Reason = "HTTP 503 from upstream"
                },
                new Incident
                {
                    MonitorId = publicId,
                    StartedAt = now.AddHours(-1),
                    EndedAt = null,
                    Reason = "Connection timeout"
                },
                new Incident
                {
                    MonitorId = privateId,
                    StartedAt = now.AddMinutes(-30),
                    EndedAt = null,
                    Reason = "Private monitor incident"
                });

            await db.SaveChangesAsync();
        });

        using var anon = _factory.CreateClient();
        var response = await anon.GetAsync("/api/status/status-public-main");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        var body = JsonDocument.Parse(raw).RootElement;

        Assert.Equal("status-public-main", body.GetProperty("slug").GetString());
        Assert.Equal("Status Public API", body.GetProperty("name").GetString());
        Assert.Equal("https://status-public.example.com/health", body.GetProperty("url").GetString());
        Assert.Equal("Operational", body.GetProperty("status").GetString());
        Assert.Equal(3, body.GetProperty("checkCount").GetInt32());
        Assert.Equal(66.67, body.GetProperty("uptimePercent").GetDouble(), 2);
        Assert.Equal(200, body.GetProperty("avgLatencyMs").GetDouble(), 1);
        Assert.True(body.GetProperty("lastCheckedAt").GetDateTimeOffset() > now.AddMinutes(-6));
        Assert.True(body.GetProperty("generatedAt").GetDateTimeOffset() > now.AddMinutes(-1));

        var buckets = body.GetProperty("buckets");
        Assert.Equal(30, buckets.GetArrayLength());
        Assert.Equal(3, buckets.EnumerateArray().Sum(b => b.GetProperty("checkCount").GetInt32()));

        var incidents = body.GetProperty("incidents");
        Assert.Equal(2, incidents.GetArrayLength());
        Assert.Equal("Connection timeout", incidents[0].GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, incidents[0].GetProperty("endedAt").ValueKind);
        Assert.True(incidents[0].GetProperty("durationSeconds").GetInt32() >= 1700);
        Assert.Equal("HTTP 503 from upstream", incidents[1].GetProperty("reason").GetString());
        Assert.Equal(840, incidents[1].GetProperty("durationSeconds").GetInt32());

        // No owner email, private monitor data or alert/webhook fields may leak.
        Assert.DoesNotContain(email, raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(otherEmail, raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Secret Private", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private-secret", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Private monitor incident", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("webhook", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("email", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PublicStatus_UnknownOrPrivateSlug_Returns404()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("status-private"));
        using var authed = ApiTestHelpers.CreateAuthedClient(_factory, token);
        await CreateMonitorAsync(authed, "Private Only", "https://private-only.example.com",
            isPublic: false, slug: "private-only-hidden");

        using var anon = _factory.CreateClient();

        var privateResponse = await anon.GetAsync("/api/status/private-only-hidden");
        Assert.Equal(HttpStatusCode.NotFound, privateResponse.StatusCode);
        var privateBody = await ApiTestHelpers.ReadJsonAsync(privateResponse);
        Assert.Equal("Status page not found.", privateBody.GetProperty("error").GetString());

        var unknownResponse = await anon.GetAsync("/api/status/no-such-slug");
        Assert.Equal(HttpStatusCode.NotFound, unknownResponse.StatusCode);
        Assert.Equal("Status page not found.",
            (await ApiTestHelpers.ReadJsonAsync(unknownResponse)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task PublicStatus_PublicMonitorWithNoChecks_ReturnsEmptyWindow()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("status-empty"));
        using var authed = ApiTestHelpers.CreateAuthedClient(_factory, token);
        await CreateMonitorAsync(authed, "Fresh Public Monitor", "https://fresh.example.com",
            isPublic: true, slug: "fresh-public-monitor");

        using var anon = _factory.CreateClient();
        var response = await anon.GetAsync("/api/status/fresh-public-monitor");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);

        Assert.Equal("Pending", body.GetProperty("status").GetString());
        Assert.Equal(0, body.GetProperty("checkCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("uptimePercent").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("avgLatencyMs").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("lastCheckedAt").ValueKind);
        Assert.Equal(30, body.GetProperty("buckets").GetArrayLength());
        Assert.Equal(0, body.GetProperty("incidents").GetArrayLength());
    }

    [Fact]
    public async Task Create_GeneratesUrlSafeUniqueSlugFromName()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("status-slug"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);

        var first = await client.PostAsJsonAsync("/api/monitors", new
        {
            name = "Zoverex  Production -- API!",
            url = "https://zoverex.example.com/health",
            intervalSeconds = 300,
            isPublic = true
        });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal("zoverex-production-api",
            (await ApiTestHelpers.ReadJsonAsync(first)).GetProperty("slug").GetString());

        var collision = await client.PostAsJsonAsync("/api/monitors", new
        {
            name = "Zoverex Production API",
            url = "https://zoverex2.example.com/health",
            intervalSeconds = 300,
            isPublic = false
        });
        Assert.Equal(HttpStatusCode.BadRequest, collision.StatusCode);
        Assert.Contains("slug 'zoverex-production-api' already exists",
            (await ApiTestHelpers.ReadJsonAsync(collision)).GetProperty("error").GetString());

        var custom = await client.PostAsJsonAsync("/api/monitors", new
        {
            name = "Custom Slug Monitor",
            url = "https://custom.example.com/health",
            intervalSeconds = 300,
            isPublic = true,
            slug = "My-Custom-Slug"
        });
        Assert.Equal(HttpStatusCode.Created, custom.StatusCode);
        Assert.Equal("my-custom-slug",
            (await ApiTestHelpers.ReadJsonAsync(custom)).GetProperty("slug").GetString());

        var invalid = await client.PostAsJsonAsync("/api/monitors", new
        {
            name = "Invalid Slug Monitor",
            url = "https://invalid.example.com/health",
            intervalSeconds = 300,
            isPublic = true,
            slug = "bad_slug"
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains("Slug must be",
            (await ApiTestHelpers.ReadJsonAsync(invalid)).GetProperty("error").GetString());

        var symbols = await client.PostAsJsonAsync("/api/monitors", new
        {
            name = "!!!",
            url = "https://symbols.example.com/health",
            intervalSeconds = 300,
            isPublic = false
        });
        Assert.Equal(HttpStatusCode.Created, symbols.StatusCode);
        var generated = (await ApiTestHelpers.ReadJsonAsync(symbols)).GetProperty("slug").GetString();
        Assert.NotNull(generated);
        Assert.StartsWith("monitor-", generated);
        Assert.Equal(16, generated!.Length);
    }

    [Fact]
    public async Task Search_RequiresAuth_AndMatchesOnlyOwnMonitorPrefixes()
    {
        var (tokenA, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("search-a"));
        var (tokenB, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("search-b"));
        using var clientA = ApiTestHelpers.CreateAuthedClient(_factory, tokenA);
        using var clientB = ApiTestHelpers.CreateAuthedClient(_factory, tokenB);

        var byName = await CreateMonitorAsync(clientA, "Nova Alpha API", "https://nova-alpha.example.com");
        var byDomain = await CreateMonitorAsync(clientA, "Site Two", "https://alpha-shop.example.com/health");
        await CreateMonitorAsync(clientA, "Beta Service", "https://beta.example.com");
        await CreateMonitorAsync(clientB, "Alpha Other User", "https://alpha-other.example.com");

        using var anon = _factory.CreateClient();
        var unauthorized = await anon.GetAsync("/api/monitors/search?q=alpha");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        var searchDomain = await clientA.GetAsync("/api/monitors/search?q=ALPHA");
        Assert.Equal(HttpStatusCode.OK, searchDomain.StatusCode);
        var domainResults = await ApiTestHelpers.ReadJsonAsync(searchDomain);
        Assert.Equal(1, domainResults.GetArrayLength());
        Assert.Equal(byDomain, domainResults[0].GetProperty("id").GetGuid());
        Assert.Equal("site-two", domainResults[0].GetProperty("slug").GetString());

        var searchName = await clientA.GetAsync("/api/monitors/search?q=nova");
        Assert.Equal(HttpStatusCode.OK, searchName.StatusCode);
        var nameResults = await ApiTestHelpers.ReadJsonAsync(searchName);
        Assert.Equal(1, nameResults.GetArrayLength());
        Assert.Equal(byName, nameResults[0].GetProperty("id").GetGuid());

        var searchNone = await clientA.GetAsync("/api/monitors/search?q=zzz");
        Assert.Equal(HttpStatusCode.OK, searchNone.StatusCode);
        Assert.Equal(0, (await ApiTestHelpers.ReadJsonAsync(searchNone)).GetArrayLength());

        var searchEmpty = await clientA.GetAsync("/api/monitors/search?q=");
        Assert.Equal(HttpStatusCode.OK, searchEmpty.StatusCode);
        Assert.Equal(0, (await ApiTestHelpers.ReadJsonAsync(searchEmpty)).GetArrayLength());
    }
}
