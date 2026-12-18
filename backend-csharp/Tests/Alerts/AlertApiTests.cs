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

    private static string DiscordUrl(string token) =>
        $"https://discord.com/api/webhooks/123456789012345678/{token}";

    private static string SlackUrl(string token) =>
        $"https://hooks.slack.com/services/T00000000/B00000000/{token}";

    [Fact]
    public async Task GetSettings_ReturnsDefaultsForNewUser()
    {
        var (client, email, _) = await CreateUserAsync("alert-defaults");

        var response = await client.GetAsync("/api/alerts/settings");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);

        Assert.False(body.GetProperty("emailEnabled").GetBoolean());
        Assert.Equal(email, body.GetProperty("accountEmail").GetString());
        Assert.True(body.GetProperty("smtpConfigured").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("discordWebhookUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("slackWebhookUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("updatedAt").ValueKind);
    }

    [Fact]
    public async Task UpdateSettings_TrimsOfficialUrls_PersistsAndIsolatesUsers()
    {
        var (clientA, _, userIdA) = await CreateUserAsync("alert-save-a");
        var (clientB, _, _) = await CreateUserAsync("alert-save-b");
        var discord = DiscordUrl("abcdefghijklmnop");
        var slack = SlackUrl("XXXXXXXXXXXXXXXXXXXXXXXX");

        var update = await clientA.PutAsJsonAsync("/api/alerts/settings", new
        {
            emailEnabled = true,
            discordWebhookUrl = $"  {discord}  ",
            slackWebhookUrl = $"\t{slack}\n"
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var saved = await ApiTestHelpers.ReadJsonAsync(update);
        Assert.True(saved.GetProperty("emailEnabled").GetBoolean());
        Assert.Equal(discord, saved.GetProperty("discordWebhookUrl").GetString());
        Assert.Equal(slack, saved.GetProperty("slackWebhookUrl").GetString());
        Assert.Equal(JsonValueKind.String, saved.GetProperty("updatedAt").ValueKind);
        Assert.False(string.IsNullOrWhiteSpace(saved.GetProperty("updatedAt").GetString()));

        var read = await clientA.GetAsync("/api/alerts/settings");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var loaded = await ApiTestHelpers.ReadJsonAsync(read);
        Assert.True(loaded.GetProperty("emailEnabled").GetBoolean());
        Assert.Equal(discord, loaded.GetProperty("discordWebhookUrl").GetString());
        Assert.Equal(slack, loaded.GetProperty("slackWebhookUrl").GetString());

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
            var row = await db.AlertSettings.AsNoTracking().SingleAsync(a => a.UserId == userIdA);
            Assert.True(row.EmailEnabled);
            Assert.Equal(discord, row.DiscordWebhookUrl);
            Assert.Equal(slack, row.SlackWebhookUrl);
        }

        // Another user starts from defaults and never sees user A's webhook URLs.
        var otherRead = await clientB.GetAsync("/api/alerts/settings");
        Assert.Equal(HttpStatusCode.OK, otherRead.StatusCode);
        var other = await ApiTestHelpers.ReadJsonAsync(otherRead);
        Assert.False(other.GetProperty("emailEnabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, other.GetProperty("discordWebhookUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, other.GetProperty("slackWebhookUrl").ValueKind);

        // Blank webhook values clear channels (null in response).
        var clear = await clientA.PutAsJsonAsync("/api/alerts/settings", new
        {
            emailEnabled = false,
            discordWebhookUrl = "   ",
            slackWebhookUrl = ""
        });
        Assert.Equal(HttpStatusCode.OK, clear.StatusCode);
        var cleared = await ApiTestHelpers.ReadJsonAsync(clear);
        Assert.False(cleared.GetProperty("emailEnabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("discordWebhookUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("slackWebhookUrl").ValueKind);
    }

    [Theory]
    [InlineData("https://discord.com.evil.com/api/webhooks/123/abcdefgh", null)]
    [InlineData("https://evil.com/api/webhooks/123/abcdefgh", null)]
    [InlineData("http://discord.com/api/webhooks/123/abcdefgh", null)]
    [InlineData("https://hooks.slack.com/services/T000/B000/XXXXXXXX", null)]
    [InlineData(null, "https://hooks.slack.com.evil.com/services/T000/B000/XXXXXXXX")]
    [InlineData(null, "https://evil.com/services/T000/B000/XXXXXXXX")]
    [InlineData(null, "http://hooks.slack.com/services/T000/B000/XXXXXXXX")]
    [InlineData(null, "https://discord.com/api/webhooks/123/abcdefgh")]
    public async Task UpdateSettings_RejectsNonOfficialWebhookUrls(string? discord, string? slack)
    {
        var (client, _, _) = await CreateUserAsync("alert-invalid");

        var response = await client.PutAsJsonAsync("/api/alerts/settings", new
        {
            emailEnabled = true,
            discordWebhookUrl = discord,
            slackWebhookUrl = slack
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        var message = body.GetProperty("error").GetString();
        Assert.False(string.IsNullOrWhiteSpace(message));

        // Rejected request must not have saved anything.
        var read = await ApiTestHelpers.ReadJsonAsync(await client.GetAsync("/api/alerts/settings"));
        Assert.False(read.GetProperty("emailEnabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, read.GetProperty("discordWebhookUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, read.GetProperty("slackWebhookUrl").ValueKind);
    }

    [Fact]
    public async Task UpdateSettings_RejectsTooLongWebhookUrl()
    {
        var (client, _, _) = await CreateUserAsync("alert-long");
        var response = await client.PutAsJsonAsync("/api/alerts/settings", new
        {
            emailEnabled = false,
            discordWebhookUrl = "https://discord.com/api/webhooks/123/" + new string('a', 2100),
            slackWebhookUrl = (string?)null
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));
    }

    [Fact]
    public async Task AlertEndpoints_RequireAuthentication()
    {
        var client = _factory.CreateClient();

        var get = await client.GetAsync("/api/alerts/settings");
        Assert.Equal(HttpStatusCode.Unauthorized, get.StatusCode);

        var put = await client.PutAsJsonAsync("/api/alerts/settings", new
        {
            emailEnabled = true,
            discordWebhookUrl = DiscordUrl("abcdefgh"),
            slackWebhookUrl = SlackUrl("XXXXXXXX")
        });
        Assert.Equal(HttpStatusCode.Unauthorized, put.StatusCode);

        var test = await client.PostAsync("/api/alerts/test", null);
        Assert.Equal(HttpStatusCode.Unauthorized, test.StatusCode);
    }

    [Fact]
    public async Task TestAlert_WithNoChannelsConfigured_Returns400()
    {
        var (client, _, _) = await CreateUserAsync("alert-nochannels");

        var response = await client.PostAsync("/api/alerts/test", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.Contains("Enable email", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task TestAlert_SendsOncePerConfiguredChannel_AndReturnsPerChannelResults()
    {
        var (client, email, _) = await CreateUserAsync("alert-test-all");
        var discord = DiscordUrl("e2eDiscordToken_" + Guid.NewGuid().ToString("N"));
        var slack = SlackUrl("e2eSlackToken" + Guid.NewGuid().ToString("N"));

        var save = await client.PutAsJsonAsync("/api/alerts/settings", new
        {
            emailEnabled = true,
            discordWebhookUrl = discord,
            slackWebhookUrl = slack
        });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);

        var response = await client.PostAsync("/api/alerts/test", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        var results = body.GetProperty("results").EnumerateArray().ToList();

        Assert.Equal(3, results.Count);
        Assert.Equal(["email", "discord", "slack"], results.Select(r => r.GetProperty("channel").GetString()));

        var emailResult = results.Single(r => r.GetProperty("channel").GetString() == "email");
        Assert.True(emailResult.GetProperty("sent").GetBoolean());
        Assert.Contains(email, emailResult.GetProperty("detail").GetString());
        Assert.Equal(JsonValueKind.Null, emailResult.GetProperty("error").ValueKind);

        var discordResult = results.Single(r => r.GetProperty("channel").GetString() == "discord");
        Assert.True(discordResult.GetProperty("sent").GetBoolean());
        Assert.Contains("Discord", discordResult.GetProperty("detail").GetString());

        var slackResult = results.Single(r => r.GetProperty("channel").GetString() == "slack");
        Assert.True(slackResult.GetProperty("sent").GetBoolean());
        Assert.Contains("Slack", slackResult.GetProperty("detail").GetString());

        // Exactly one message per configured channel with the expected payloads.
        var sentEmail = Assert.Single(_factory.EmailSender.Sent, m => m.To == email);
        Assert.Equal("[PulseGuard] Test alert", sentEmail.Subject);
        Assert.Contains("test alert", sentEmail.Body, StringComparison.OrdinalIgnoreCase);

        var sentDiscord = Assert.Single(_factory.WebhookSender.DiscordSent, m => m.Url == discord);
        Assert.Contains("test alert", sentDiscord.Content, StringComparison.OrdinalIgnoreCase);

        var sentSlack = Assert.Single(_factory.WebhookSender.SlackSent, m => m.Url == slack);
        Assert.Contains("test alert", sentSlack.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TestAlert_OneFailingChannel_DoesNotStopOthers()
    {
        var (client, email, _) = await CreateUserAsync("alert-test-partial");
        var discord = DiscordUrl("failDiscordToken" + Guid.NewGuid().ToString("N"));
        var slack = SlackUrl("okSlackToken" + Guid.NewGuid().ToString("N"));

        var save = await client.PutAsJsonAsync("/api/alerts/settings", new
        {
            emailEnabled = true,
            discordWebhookUrl = discord,
            slackWebhookUrl = slack
        });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);

        _factory.WebhookSender.FailDiscordWith = new InvalidOperationException("discord is down");
        try
        {
            var response = await client.PostAsync("/api/alerts/test", null);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var results = (await ApiTestHelpers.ReadJsonAsync(response))
                .GetProperty("results").EnumerateArray().ToList();

            var emailResult = results.Single(r => r.GetProperty("channel").GetString() == "email");
            Assert.True(emailResult.GetProperty("sent").GetBoolean());

            var discordResult = results.Single(r => r.GetProperty("channel").GetString() == "discord");
            Assert.False(discordResult.GetProperty("sent").GetBoolean());
            Assert.False(string.IsNullOrWhiteSpace(discordResult.GetProperty("error").GetString()));

            var slackResult = results.Single(r => r.GetProperty("channel").GetString() == "slack");
            Assert.True(slackResult.GetProperty("sent").GetBoolean());

            Assert.Contains(_factory.EmailSender.Sent, m => m.To == email);
            Assert.Contains(_factory.WebhookSender.SlackSent, m => m.Url == slack);
        }
        finally
        {
            _factory.WebhookSender.FailDiscordWith = null;
        }
    }

    [Fact]
    public async Task TestAlert_EmailEnabledWithoutServerSmtp_ReportsChannelFailure()
    {
        var (client, _, _) = await CreateUserAsync("alert-test-smtp-missing");
        var save = await client.PutAsJsonAsync("/api/alerts/settings", new
        {
            emailEnabled = true,
            discordWebhookUrl = (string?)null,
            slackWebhookUrl = (string?)null
        });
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
            Assert.Contains("Gmail SMTP", emailResult.GetProperty("error").GetString());
        }
        finally
        {
            _factory.EmailSender.IsConfigured = original;
        }
    }
}
