using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PulseGuard.Monitoring;
using PulseGuard.Tests.Monitoring;

namespace PulseGuard.Tests;

/// <summary>API host with a scripted website checker so engine checks never hit the network.</summary>
public sealed class RealtimeTestFactory : TestWebAppFactory
{
    internal ScriptedWebsiteChecker Checker { get; } = new();

    protected override void ConfigureAdditionalServices(IServiceCollection services)
    {
        services.RemoveAll<IWebsiteChecker>();
        services.AddSingleton<IWebsiteChecker>(Checker);
    }
}

public class RealtimeTests : IClassFixture<RealtimeTestFactory>
{
    private readonly RealtimeTestFactory _factory;

    public RealtimeTests(RealtimeTestFactory factory)
    {
        _factory = factory;
        _factory.EnsureDatabaseCreated();
    }

    private sealed class MonitorCheckedPayload
    {
        [JsonPropertyName("monitorId")]
        public Guid MonitorId { get; set; }

        [JsonPropertyName("status")]
        public string Status { get; set; } = string.Empty;

        [JsonPropertyName("success")]
        public bool Success { get; set; }

        [JsonPropertyName("latencyMs")]
        public int LatencyMs { get; set; }

        [JsonPropertyName("statusCode")]
        public int? StatusCode { get; set; }

        [JsonPropertyName("error")]
        public string? Error { get; set; }

        [JsonPropertyName("checkedAt")]
        public DateTimeOffset CheckedAt { get; set; }
    }

    private async Task<Guid> CreateMonitorAsync(HttpClient client, string name, string url)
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

    private async Task<HubConnection> ConnectAsync(string token)
    {
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, "hubs/monitors"), options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .Build();

        await connection.StartAsync();
        return connection;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string because, TimeSpan? timeout = null)
    {
        var deadline = DateTimeOffset.UtcNow.Add(timeout ?? TimeSpan.FromSeconds(8));
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                Assert.Fail($"Timed out waiting until {because}.");
            }

            await Task.Delay(25);
        }
    }

    [Fact]
    public async Task Negotiate_RequiresValidJwt_AndRestRejectsQueryToken()
    {
        var client = _factory.CreateClient();

        var anonymous = await client.PostAsync("/hubs/monitors/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var invalid = await client.PostAsync(
            "/hubs/monitors/negotiate?negotiateVersion=1&access_token=not-a-jwt",
            null);
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);

        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(),
            ApiTestHelpers.UniqueEmail("realtime-negotiate"));

        var valid = await client.PostAsync(
            $"/hubs/monitors/negotiate?negotiateVersion=1&access_token={Uri.EscapeDataString(token)}",
            null);
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(valid);
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("connectionId").GetString()));

        // The query-string token is accepted only for the hub path, never for REST endpoints.
        var restWithQueryToken = await client.GetAsync($"/api/auth/me?access_token={Uri.EscapeDataString(token)}");
        Assert.Equal(HttpStatusCode.Unauthorized, restWithQueryToken.StatusCode);
    }

    [Fact]
    public async Task MonitorChecked_DeliversOnlyToOwnerGroup_WithStatusAndLatency()
    {
        var (tokenA, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(),
            ApiTestHelpers.UniqueEmail("realtime-a"));
        var (tokenB, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(),
            ApiTestHelpers.UniqueEmail("realtime-b"));
        using var clientA = ApiTestHelpers.CreateAuthedClient(_factory, tokenA);
        using var clientB = ApiTestHelpers.CreateAuthedClient(_factory, tokenB);

        var monitorA = await CreateMonitorAsync(clientA, "Live monitor A", "https://live-a.example.com/health");
        var monitorB = await CreateMonitorAsync(clientB, "Live monitor B", "https://live-b.example.com/health");

        var receivedA = new List<MonitorCheckedPayload>();
        var receivedB = new List<MonitorCheckedPayload>();
        var sync = new object();

        HubConnection? connectionA = null;
        HubConnection? connectionB = null;
        try
        {
            connectionA = await ConnectAsync(tokenA);
            connectionB = await ConnectAsync(tokenB);
            connectionA.On<MonitorCheckedPayload>("monitorChecked", payload =>
            {
                lock (sync)
                {
                    receivedA.Add(payload);
                }
            });
            connectionB.On<MonitorCheckedPayload>("monitorChecked", payload =>
            {
                lock (sync)
                {
                    receivedB.Add(payload);
                }
            });

            // Let both OnConnectedAsync group registrations complete.
            await Task.Delay(150);

            var engine = _factory.Services.GetRequiredService<MonitoringEngine>();
            await engine.InitializeAsync();

            _factory.Checker.Enqueue(_factory.Checker.Success(latencyMs: 150, statusCode: 200));
            var resultA = await engine.CheckMonitorAsync(monitorA);
            Assert.NotNull(resultA);

            await WaitUntilAsync(
                () =>
                {
                    lock (sync)
                    {
                        return receivedA.Count >= 1;
                    }
                },
                "user A received monitorChecked");

            MonitorCheckedPayload eventA;
            lock (sync)
            {
                eventA = Assert.Single(receivedA);
                Assert.Empty(receivedB);
            }

            Assert.Equal(monitorA, eventA.MonitorId);
            Assert.Equal("Operational", eventA.Status);
            Assert.True(eventA.Success);
            Assert.Equal(150, eventA.LatencyMs);
            Assert.Equal(200, eventA.StatusCode);
            Assert.Null(eventA.Error);
            Assert.NotEqual(default, eventA.CheckedAt);
            Assert.NotEqual(monitorB, eventA.MonitorId);

            // A failing check for user B reaches only B, with the Degraded status and latency.
            _factory.Checker.Enqueue(_factory.Checker.Failure("connection refused"));
            var resultB = await engine.CheckMonitorAsync(monitorB);
            Assert.NotNull(resultB);
            Assert.False(resultB!.Success);

            await WaitUntilAsync(
                () =>
                {
                    lock (sync)
                    {
                        return receivedB.Count >= 1;
                    }
                },
                "user B received monitorChecked");

            await Task.Delay(250);
            lock (sync)
            {
                var eventB = Assert.Single(receivedB);
                Assert.Equal(monitorB, eventB.MonitorId);
                Assert.Equal("Degraded", eventB.Status);
                Assert.False(eventB.Success);
                Assert.Equal(5000, eventB.LatencyMs);
                Assert.Equal("connection refused", eventB.Error);

                // User B never received user A's monitor event.
                Assert.Single(receivedA);
                Assert.Equal(monitorA, receivedA[0].MonitorId);
            }
        }
        finally
        {
            if (connectionA is not null)
            {
                try
                {
                    await connectionA.StopAsync();
                }
                catch
                {
                    // Best-effort cleanup.
                }

                await connectionA.DisposeAsync();
            }

            if (connectionB is not null)
            {
                try
                {
                    await connectionB.StopAsync();
                }
                catch
                {
                    // Best-effort cleanup.
                }

                await connectionB.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task HubConnection_AfterReconnect_RejoinsUsersGroupAndReceivesEvents()
    {
        var email = ApiTestHelpers.UniqueEmail("realtime-reconnect");
        var (token, userId) = await ApiTestHelpers.CreateUserAsync(_factory.CreateClient(), email);
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        var monitorId = await CreateMonitorAsync(client, "Reconnect monitor", "https://reconnect.example.com/");

        var received = new List<MonitorCheckedPayload>();
        var connection = await ConnectAsync(token);
        try
        {
            connection.On<MonitorCheckedPayload>("monitorChecked", payload => received.Add(payload));
            Assert.Equal(HubConnectionState.Connected, connection.State);

            // Drop and reconnect: the hub's OnConnectedAsync must add the new connection to the
            // user's group again so live updates keep arriving.
            await connection.StopAsync();
            Assert.Equal(HubConnectionState.Disconnected, connection.State);
            await connection.StartAsync();
            Assert.Equal(HubConnectionState.Connected, connection.State);
            await Task.Delay(150);

            var publisher = _factory.Services.GetRequiredService<IMonitorEventPublisher>();
            await publisher.PublishMonitorCheckedAsync(
                userId,
                new PulseGuard.Contracts.MonitorCheckedEvent(
                    monitorId,
                    PulseGuard.Data.Entities.MonitorStatus.Operational,
                    true,
                    88,
                    200,
                    null,
                    DateTimeOffset.UtcNow),
                CancellationToken.None);

            await WaitUntilAsync(() => received.Count >= 1, "reconnected client received monitorChecked");
            var payload = Assert.Single(received);
            Assert.Equal(monitorId, payload.MonitorId);
            Assert.Equal("Operational", payload.Status);
            Assert.Equal(88, payload.LatencyMs);
        }
        finally
        {
            await connection.DisposeAsync();
        }
    }
}
