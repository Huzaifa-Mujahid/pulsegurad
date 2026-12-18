using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PulseGuard.Data;
using PulseGuard.Data.Entities;

namespace PulseGuard.Tests;

public class MonitorsApiTests : IClassFixture<TestWebAppFactory>
{
    private readonly TestWebAppFactory _factory;

    public MonitorsApiTests(TestWebAppFactory factory)
    {
        _factory = factory;
        _factory.EnsureDatabaseCreated();
    }

    [Fact]
    public async Task Crud_OnOwnMonitors_WorksEndToEnd()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("crud"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);

        // Create
        var createResponse = await client.PostAsJsonAsync("/api/monitors", new
        {
            name = "Zoverex Production API",
            url = "https://api.zoverex.com/health",
            intervalSeconds = 300,
            isPublic = true
        });
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await ApiTestHelpers.ReadJsonAsync(createResponse);
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal("Zoverex Production API", created.GetProperty("name").GetString());
        Assert.Equal("https://api.zoverex.com/health", created.GetProperty("url").GetString());
        Assert.Equal(300, created.GetProperty("intervalSeconds").GetInt32());
        Assert.Equal("Pending", created.GetProperty("status").GetString());
        Assert.True(created.GetProperty("isPublic").GetBoolean());
        Assert.True(created.GetProperty("createdAt").GetDateTimeOffset() <= DateTimeOffset.UtcNow.AddSeconds(5));

        // List
        var listResponse = await client.GetAsync("/api/monitors");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var list = await ApiTestHelpers.ReadJsonAsync(listResponse);
        Assert.Equal(1, list.GetArrayLength());
        Assert.Equal(id, list[0].GetProperty("id").GetGuid());

        // Get by id
        var getResponse = await client.GetAsync($"/api/monitors/{id}");
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        var fetched = await ApiTestHelpers.ReadJsonAsync(getResponse);
        Assert.Equal(id, fetched.GetProperty("id").GetGuid());

        // Update
        var updateResponse = await client.PutAsJsonAsync($"/api/monitors/{id}", new
        {
            name = "Zoverex API (renamed)",
            url = "http://zoverex.com:8080/ping",
            intervalSeconds = 300,
            isPublic = false
        });
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        var updated = await ApiTestHelpers.ReadJsonAsync(updateResponse);
        Assert.Equal("Zoverex API (renamed)", updated.GetProperty("name").GetString());
        Assert.Equal("http://zoverex.com:8080/ping", updated.GetProperty("url").GetString());
        Assert.Equal(300, updated.GetProperty("intervalSeconds").GetInt32());
        Assert.False(updated.GetProperty("isPublic").GetBoolean());
        Assert.Equal(id, updated.GetProperty("id").GetGuid());

        var reread = await ApiTestHelpers.ReadJsonAsync(await client.GetAsync($"/api/monitors/{id}"));
        Assert.Equal("Zoverex API (renamed)", reread.GetProperty("name").GetString());

        // Delete
        var deleteResponse = await client.DeleteAsync($"/api/monitors/{id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/monitors/{id}")).StatusCode);
        var emptyList = await ApiTestHelpers.ReadJsonAsync(await client.GetAsync("/api/monitors"));
        Assert.Equal(0, emptyList.GetArrayLength());
    }

    [Fact]
    public async Task Monitors_AreIsolatedPerUser_OtherUsersGet404()
    {
        var (tokenA, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("owner"));
        var (tokenB, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("intruder"));

        using var clientA = ApiTestHelpers.CreateAuthedClient(_factory, tokenA);
        using var clientB = ApiTestHelpers.CreateAuthedClient(_factory, tokenB);

        var createResponse = await clientA.PostAsJsonAsync("/api/monitors", new
        {
            name = "Owner's site",
            url = "https://owner.example.com",
            intervalSeconds = 300,
            isPublic = false
        });
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var id = (await ApiTestHelpers.ReadJsonAsync(createResponse)).GetProperty("id").GetGuid();

        // User B cannot list, read, update or delete user A's monitor.
        var listB = await ApiTestHelpers.ReadJsonAsync(await clientB.GetAsync("/api/monitors"));
        Assert.Equal(0, listB.GetArrayLength());

        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/api/monitors/{id}")).StatusCode);

        var updateB = await clientB.PutAsJsonAsync($"/api/monitors/{id}", new
        {
            name = "Hijacked",
            url = "https://evil.example.com",
            intervalSeconds = 300,
            isPublic = true
        });
        Assert.Equal(HttpStatusCode.NotFound, updateB.StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await clientB.DeleteAsync($"/api/monitors/{id}")).StatusCode);

        // User A's monitor is untouched and still readable by its owner.
        var getA = await clientA.GetAsync($"/api/monitors/{id}");
        Assert.Equal(HttpStatusCode.OK, getA.StatusCode);
        var monitorA = await ApiTestHelpers.ReadJsonAsync(getA);
        Assert.Equal("Owner's site", monitorA.GetProperty("name").GetString());
        Assert.Equal("https://owner.example.com", monitorA.GetProperty("url").GetString());
    }

    [Fact]
    public async Task Create_WithDefaults_UsesPendingStatusAnd300SecondInterval()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("defaults"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);

        var response = await client.PostAsJsonAsync("/api/monitors", new
        {
            name = "Minimal monitor",
            url = "https://example.com"
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.Equal(300, body.GetProperty("intervalSeconds").GetInt32());
        Assert.False(body.GetProperty("isPublic").GetBoolean());
        Assert.Equal("Pending", body.GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("", "https://example.com", 300)]
    [InlineData("   ", "https://example.com", 300)]
    [InlineData("Site", "ftp://example.com", 300)]
    [InlineData("Site", "javascript:alert(1)", 300)]
    [InlineData("Site", "not a url", 300)]
    [InlineData("Site", "https://", 300)]
    [InlineData("Site", "https://example.com", 29)]
    [InlineData("Site", "https://example.com", 86401)]
    public async Task Create_WithInvalidInput_Returns400(string name, string url, int intervalSeconds)
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("invalid"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);

        var response = await client.PostAsJsonAsync("/api/monitors", new { name, url, intervalSeconds });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));
    }

    [Fact]
    public async Task UpdateOrDelete_MissingMonitor_Returns404()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("missing"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        var randomId = Guid.NewGuid();

        var update = await client.PutAsJsonAsync($"/api/monitors/{randomId}", new
        {
            name = "Nope",
            url = "https://example.com",
            intervalSeconds = 300
        });
        Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/monitors/{randomId}")).StatusCode);
    }

    [Fact]
    public async Task Create_ForFreePlan_RejectsIntervalBelow300AndMax5Monitors()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("free-plan"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);

        // Free plan requires a minimum interval of 300 seconds.
        var tooShort = await client.PostAsJsonAsync("/api/monitors", new
        {
            name = "Too short interval",
            url = "https://example.com",
            intervalSeconds = 60
        });
        Assert.Equal(HttpStatusCode.BadRequest, tooShort.StatusCode);
        var tooShortBody = await ApiTestHelpers.ReadJsonAsync(tooShort);
        Assert.Equal(
            "IntervalSeconds must be at least 300 for the Free plan.",
            tooShortBody.GetProperty("error").GetString());

        // Free plan allows at most 5 monitors.
        for (var i = 0; i < 5; i++)
        {
            var create = await client.PostAsJsonAsync("/api/monitors", new
            {
                name = $"Monitor {i}",
                url = $"https://example.com/{i}",
                intervalSeconds = 300
            });
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        }

        var sixth = await client.PostAsJsonAsync("/api/monitors", new
        {
            name = "Sixth",
            url = "https://example.com/sixth",
            intervalSeconds = 300
        });
        Assert.Equal(HttpStatusCode.BadRequest, sixth.StatusCode);
        var sixthBody = await ApiTestHelpers.ReadJsonAsync(sixth);
        Assert.Equal("This plan allows at most 5 monitors.", sixthBody.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Create_ForProPlan_Allows30sInterval()
    {
        var (token, userId) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("pro-plan"));
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == userId);
            user.Plan = UserPlan.Pro;
            await db.SaveChangesAsync();
        }

        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        var response = await client.PostAsJsonAsync("/api/monitors", new
        {
            name = "Pro monitor",
            url = "https://example.com",
            intervalSeconds = 30
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.Equal(30, body.GetProperty("intervalSeconds").GetInt32());
    }

    [Fact]
    public async Task Update_ForFreePlan_RejectsIntervalBelow300()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("free-update"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);

        var create = await client.PostAsJsonAsync("/api/monitors", new
        {
            name = "Update target",
            url = "https://example.com",
            intervalSeconds = 300
        });
        var id = (await ApiTestHelpers.ReadJsonAsync(create)).GetProperty("id").GetGuid();

        var update = await client.PutAsJsonAsync($"/api/monitors/{id}", new
        {
            name = "Update target",
            url = "https://example.com",
            intervalSeconds = 60
        });
        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(update);
        Assert.Equal(
            "IntervalSeconds must be at least 300 for the Free plan.",
            body.GetProperty("error").GetString());
    }
}
