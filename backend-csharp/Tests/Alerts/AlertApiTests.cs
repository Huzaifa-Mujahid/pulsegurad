using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PulseGuard.Data;

namespace PulseGuard.Tests.Alerts;

public class AlertApiTests : IClassFixture<AlertApiTestFactory>
{
    private readonly AlertApiTestFactory _factory;

    public AlertApiTests(AlertApiTestFactory factory)
    {
        _factory = factory;
        _factory.EnsureDatabaseCreated();
    }

    private async Task<(HttpClient Client, string Email, Guid UserId)> CreateUserAsync(string prefix)
    {
        var email = ApiTestHelpers.UniqueEmail(prefix);
        var (token, userId) = await ApiTestHelpers.CreateUserAsync(_factory.CreateClient(), email);
        return (ApiTestHelpers.CreateAuthedClient(_factory, token), email, userId);
    }

    [Fact]
    public async Task GetSettings_ReturnsDefaultsForNewUser()
    {
        var (client, email, _) = await CreateUserAsync("alert-defaults");

        var response = await client.GetAsync("/api/alerts/settings");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);

        Assert.False(body.GetProperty("emailEnabled").GetBoolean());
        Assert.Equal(email, body.GetProperty("accountEmail").GetString());
        Assert.True(body.GetProperty("emailConfigured").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("updatedAt").ValueKind);

        // Webhook settings were removed; responses must not expose those fields anymore.
        Assert.False(body.TryGetProperty("discordWebhookUrl", out _));
        Assert.False(body.TryGetProperty("slackWebhookUrl", out _));
        Assert.False(body.TryGetProperty("smtpConfigured", out _));
    }

    [Fact]
    public async Task UpdateSettings_PersistsEmailToggleAndIsolatesUsers()
    {
        var (clientA, _, userIdA) = await CreateUserAsync("alert-save-a");
        var (clientB, _, _) = await CreateUserAsync("alert-save-b");

        var update = await clientA.PutAsJsonAsync("/api/alerts/settings", new { emailEnabled = true });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var saved = await ApiTestHelpers.ReadJsonAsync(update);
        Assert.True(saved.GetProperty("emailEnabled").GetBoolean());
        Assert.Equal(JsonValueKind.String, saved.GetProperty("updatedAt").ValueKind);
        Assert.False(string.IsNullOrWhiteSpace(saved.GetProperty("updatedAt").GetString()));

        var read = await clientA.GetAsync("/api/alerts/settings");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var loaded = await ApiTestHelpers.ReadJsonAsync(read);
        Assert.True(loaded.GetProperty("emailEnabled").GetBoolean());
        Assert.Equal(saved.GetProperty("updatedAt").GetString(), loaded.GetProperty("updatedAt").GetString());

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
            var row = await db.AlertSettings.AsNoTracking().SingleAsync(a => a.UserId == userIdA);
            Assert.True(row.EmailEnabled);
        }

        // Another user starts from defaults and never sees user A's settings.
        var otherRead = await clientB.GetAsync("/api/alerts/settings");
        Assert.Equal(HttpStatusCode.OK, otherRead.StatusCode);
        var other = await ApiTestHelpers.ReadJsonAsync(otherRead);
        Assert.False(other.GetProperty("emailEnabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, other.GetProperty("updatedAt").ValueKind);

        var disable = await clientA.PutAsJsonAsync("/api/alerts/settings", new { emailEnabled = false });
        Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
        var disabled = await ApiTestHelpers.ReadJsonAsync(disable);
        Assert.False(disabled.GetProperty("emailEnabled").GetBoolean());

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
            var row = await db.AlertSettings.AsNoTracking().SingleAsync(a => a.UserId == userIdA);
            Assert.False(row.EmailEnabled);
        }
    }

    [Fact]
    public async Task AlertEndpoints_RequireAuthentication()
    {
        var client = _factory.CreateClient();

        var get = await client.GetAsync("/api/alerts/settings");
        Assert.Equal(HttpStatusCode.Unauthorized, get.StatusCode);

        var put = await client.PutAsJsonAsync("/api/alerts/settings", new { emailEnabled = true });
        Assert.Equal(HttpStatusCode.Unauthorized, put.StatusCode);

        var test = await client.PostAsync("/api/alerts/test", null);
        Assert.Equal(HttpStatusCode.Unauthorized, test.StatusCode);
    }

    [Fact]
    public async Task TestAlert_WithEmailDisabled_Returns400()
    {
        var (client, _, _) = await CreateUserAsync("alert-nochannels");

        var response = await client.PostAsync("/api/alerts/test", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.Contains("Enable email", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task TestAlert_WithEmailEnabled_SendsOneEmailAndReturnsResult()
    {
        var (client, email, _) = await CreateUserAsync("alert-test-email");

        var save = await client.PutAsJsonAsync("/api/alerts/settings", new { emailEnabled = true });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);

        var response = await client.PostAsync("/api/alerts/test", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        var results = body.GetProperty("results").EnumerateArray().ToList();

        var emailResult = Assert.Single(results);
        Assert.Equal("email", emailResult.GetProperty("channel").GetString());
        Assert.True(emailResult.GetProperty("sent").GetBoolean());
        Assert.Contains(email, emailResult.GetProperty("detail").GetString());
        Assert.Equal(JsonValueKind.Null, emailResult.GetProperty("error").ValueKind);

        var sentEmail = Assert.Single(_factory.EmailSender.Sent, m => m.To == email);
        Assert.Equal("[PulseGuard] Test alert", sentEmail.Subject);
        Assert.Contains("test alert", sentEmail.Body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TestAlert_WhenEmailSendFails_ReturnsFailedResult()
    {
        var (client, _, _) = await CreateUserAsync("alert-test-failure");
        var save = await client.PutAsJsonAsync("/api/alerts/settings", new { emailEnabled = true });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);

        _factory.EmailSender.FailWith = new InvalidOperationException("resend unavailable");
        try
        {
            var response = await client.PostAsync("/api/alerts/test", null);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = Assert.Single(
                (await ApiTestHelpers.ReadJsonAsync(response)).GetProperty("results").EnumerateArray());

            Assert.Equal("email", result.GetProperty("channel").GetString());
            Assert.False(result.GetProperty("sent").GetBoolean());
            Assert.False(string.IsNullOrWhiteSpace(result.GetProperty("error").GetString()));
        }
        finally
        {
            _factory.EmailSender.FailWith = null;
        }
    }

    [Fact]
    public async Task TestAlert_EmailEnabledWithoutServerResend_ReportsChannelFailure()
    {
        var (client, _, _) = await CreateUserAsync("alert-test-resend-missing");
        var save = await client.PutAsJsonAsync("/api/alerts/settings", new { emailEnabled = true });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);

        var original = _factory.EmailSender.IsConfigured;
        _factory.EmailSender.IsConfigured = false;
        try
        {
            var response = await client.PostAsync("/api/alerts/test", null);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var results = (await ApiTestHelpers.ReadJsonAsync(response))
                .GetProperty("results").EnumerateArray().ToList();
            var emailResult = Assert.Single(results);
            Assert.Equal("email", emailResult.GetProperty("channel").GetString());
            Assert.False(emailResult.GetProperty("sent").GetBoolean());
            Assert.Contains("Resend", emailResult.GetProperty("error").GetString());
        }
        finally
        {
            _factory.EmailSender.IsConfigured = original;
        }
    }
}
