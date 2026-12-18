using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PulseGuard.Data;
using PulseGuard.Data.Entities;
using PulseGuard.Services;

namespace PulseGuard.Tests.Alerts;

public class AlertDeliveryTests : IClassFixture<AlertApiTestFactory>
{
    private readonly AlertApiTestFactory _factory;

    public AlertDeliveryTests(AlertApiTestFactory factory)
    {
        _factory = factory;
        _factory.EnsureDatabaseCreated();
    }

    private async Task<(Guid UserId, string Email)> CreateUserAsync(string prefix)
    {
        var email = ApiTestHelpers.UniqueEmail(prefix);
        var (_, userId) = await ApiTestHelpers.CreateUserAsync(_factory.CreateClient(), email);
        return (userId, email);
    }

    private async Task SaveSettingsAsync(Guid userId, bool emailEnabled, string? discord, string? slack)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
        db.AlertSettings.Add(new AlertSettings
        {
            UserId = userId,
            EmailEnabled = emailEnabled,
            DiscordWebhookUrl = discord,
            SlackWebhookUrl = slack,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private async Task DeliverAsync(AlertNotification notification)
    {
        using var scope = _factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<AlertDeliveryService>();
        await delivery.DeliverIncidentAlertAsync(notification);
    }

    private static string DiscordUrl(string token) =>
        $"https://discord.com/api/webhooks/987654321098765432/{token}";

    private static string SlackUrl(string token) =>
        $"https://hooks.slack.com/services/T11111111/B22222222/{token}";

    private static AlertNotification Notification(
        Guid userId,
        AlertEventType type,
        Guid monitorId,
        string name = "Zoverex Production API",
        string url = "https://api.zoverex.com/health",
        string? reason = "3 consecutive failures: HTTP 503 Service Unavailable",
        int? durationSeconds = null) =>
        new(
            userId,
            monitorId,
            name,
            url,
            type,
            Guid.Parse("2b3c4d5e-6f70-8a9b-0c1d-2e3f4a5b6c7d"),
            reason,
            new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 18, 10, 8, 0, TimeSpan.Zero),
            durationSeconds);

    [Fact]
    public async Task DeliverIncidentAlert_OpenThenClose_SendsOnceToEachChannel()
    {
        var (userId, email) = await CreateUserAsync("deliver-once");
        var discord = DiscordUrl("onceDiscord" + Guid.NewGuid().ToString("N"));
        var slack = SlackUrl("onceSlack" + Guid.NewGuid().ToString("N"));
        await SaveSettingsAsync(userId, true, discord, slack);
        var monitorId = Guid.NewGuid();

        await DeliverAsync(Notification(userId, AlertEventType.IncidentOpened, monitorId));
        await DeliverAsync(Notification(
            userId,
            AlertEventType.IncidentClosed,
            monitorId,
            reason: "3 consecutive failures: HTTP 503 Service Unavailable",
            durationSeconds: 480));

        var emails = _factory.EmailSender.Sent.Where(m => m.To == email).ToList();
        Assert.Equal(2, emails.Count);
        Assert.Equal("[PulseGuard] Incident opened: Zoverex Production API is down", emails[0].Subject);
        Assert.Contains("Reason: 3 consecutive failures", emails[0].Body);
        Assert.Contains("https://api.zoverex.com/health", emails[0].Body);
        Assert.Contains("UTC", emails[0].Body);
        Assert.Equal("[PulseGuard] Incident resolved: Zoverex Production API is back up", emails[1].Subject);
        Assert.Contains("Duration: 8m 0s", emails[1].Body);

        var discordMessages = _factory.WebhookSender.DiscordSent.Where(m => m.Url == discord).ToList();
        Assert.Equal(2, discordMessages.Count);
        Assert.Contains("Incident OPENED", discordMessages[0].Content);
        Assert.Contains("Zoverex Production API", discordMessages[0].Content);
        Assert.Contains("https://api.zoverex.com/health", discordMessages[0].Content);
        Assert.Contains("Reason:", discordMessages[0].Content);
        Assert.Contains("Incident RESOLVED", discordMessages[1].Content);
        Assert.Contains("Duration: 8m 0s", discordMessages[1].Content);

        var slackMessages = _factory.WebhookSender.SlackSent.Where(m => m.Url == slack).ToList();
        Assert.Equal(2, slackMessages.Count);
        Assert.Contains("Incident OPENED", slackMessages[0].Content);
        Assert.Contains("Incident RESOLVED", slackMessages[1].Content);
    }

    [Fact]
    public async Task DeliverIncidentAlert_FailingChannels_DoNotStopOthersOrThrow()
    {
        var (userId, email) = await CreateUserAsync("deliver-failure");
        var discord = DiscordUrl("failDiscord" + Guid.NewGuid().ToString("N"));
        var slack = SlackUrl("stillWorksSlack" + Guid.NewGuid().ToString("N"));
        await SaveSettingsAsync(userId, true, discord, slack);

        var emailBefore = _factory.EmailSender.Attempts;
        var discordBefore = _factory.WebhookSender.DiscordAttempts;
        var slackBefore = _factory.WebhookSender.SlackAttempts;
        _factory.EmailSender.FailWith = new InvalidOperationException("smtp unavailable");
        _factory.WebhookSender.FailDiscordWith = new InvalidOperationException("discord rejected");
        try
        {
            await DeliverAsync(Notification(userId, AlertEventType.IncidentOpened, Guid.NewGuid()));
        }
        finally
        {
            _factory.EmailSender.FailWith = null;
            _factory.WebhookSender.FailDiscordWith = null;
        }

        // All three channels were attempted independently; the failing ones were swallowed.
        Assert.Equal(emailBefore + 1, _factory.EmailSender.Attempts);
        Assert.Equal(discordBefore + 1, _factory.WebhookSender.DiscordAttempts);
        Assert.Equal(slackBefore + 1, _factory.WebhookSender.SlackAttempts);
        Assert.DoesNotContain(_factory.EmailSender.Sent, m => m.To == email);
        Assert.DoesNotContain(_factory.WebhookSender.DiscordSent, m => m.Url == discord);
        Assert.Contains(_factory.WebhookSender.SlackSent, m => m.Url == slack);
    }

    [Fact]
    public async Task DeliverIncidentAlert_SkipsDisabledChannels()
    {
        var (userId, email) = await CreateUserAsync("deliver-disabled");
        var slack = SlackUrl("disabledSlack" + Guid.NewGuid().ToString("N"));
        await SaveSettingsAsync(userId, emailEnabled: false, discord: null, slack: slack);

        var emailBefore = _factory.EmailSender.Attempts;
        var slackBefore = _factory.WebhookSender.SlackAttempts;

        await DeliverAsync(Notification(userId, AlertEventType.IncidentOpened, Guid.NewGuid()));

        Assert.Equal(emailBefore, _factory.EmailSender.Attempts);
        Assert.DoesNotContain(_factory.EmailSender.Sent, m => m.To == email);
        Assert.Equal(slackBefore + 1, _factory.WebhookSender.SlackAttempts);
        Assert.Contains(_factory.WebhookSender.SlackSent, m => m.Url == slack);
    }

    [Fact]
    public async Task DeliverIncidentAlert_IgnoresInvalidStoredWebhookUrls()
    {
        var (userId, email) = await CreateUserAsync("deliver-invalid");
        var evilDiscord = "https://discord.com.evil.com/api/webhooks/123/abcdefgh";
        var evilSlack = "https://hooks.slack.com.evil.com/services/T1/B2/XXXXXXXX";
        await SaveSettingsAsync(userId, emailEnabled: false, discord: evilDiscord, slack: evilSlack);

        var discordBefore = _factory.WebhookSender.DiscordAttempts;
        var slackBefore = _factory.WebhookSender.SlackAttempts;

        await DeliverAsync(Notification(userId, AlertEventType.IncidentOpened, Guid.NewGuid()));

        Assert.Equal(discordBefore, _factory.WebhookSender.DiscordAttempts);
        Assert.Equal(slackBefore, _factory.WebhookSender.SlackAttempts);
        Assert.DoesNotContain(_factory.WebhookSender.DiscordSent, m => m.Url == evilDiscord);
        Assert.DoesNotContain(_factory.WebhookSender.SlackSent, m => m.Url == evilSlack);
        Assert.DoesNotContain(_factory.EmailSender.Sent, m => m.To == email);
    }

    [Fact]
    public async Task SendTest_IgnoresInvalidStoredWebhookUrls_AndReportsPerChannelFailures()
    {
        var (userId, _) = await CreateUserAsync("deliver-test-invalid");
        await SaveSettingsAsync(
            userId,
            emailEnabled: false,
            discord: "https://evil.example/api/webhooks/123/abcdefgh",
            slack: "http://hooks.slack.com/services/T1/B2/XXXXXXXX");

        using var scope = _factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<AlertDeliveryService>();
        var outcome = await delivery.SendTestAsync(userId);

        Assert.Equal(AlertTestStatus.Ok, outcome.Status);
        Assert.Equal(2, outcome.Results.Count);
        Assert.All(outcome.Results, r => Assert.False(r.Sent));
        Assert.All(outcome.Results, r => Assert.False(string.IsNullOrWhiteSpace(r.Error)));
        Assert.Equal(["discord", "slack"], outcome.Results.Select(r => r.Channel));
    }

    [Fact]
    public async Task AlertQueue_BackgroundDispatcherDeliversWithoutBlockingCaller()
    {
        var (userId, email) = await CreateUserAsync("deliver-queued");
        var discord = DiscordUrl("queuedDiscord" + Guid.NewGuid().ToString("N"));
        await SaveSettingsAsync(userId, emailEnabled: true, discord: discord, slack: null);

        // Make the fake email send slow: enqueueing must still complete immediately.
        _factory.EmailSender.Delay = TimeSpan.FromMilliseconds(150);
        try
        {
            var queue = _factory.Services.GetRequiredService<IAlertQueue>();
            var started = DateTimeOffset.UtcNow;
            var queued = queue.TryEnqueue(Notification(userId, AlertEventType.IncidentOpened, Guid.NewGuid()));
            var enqueueElapsed = DateTimeOffset.UtcNow - started;

            Assert.True(queued);
            Assert.True(enqueueElapsed < TimeSpan.FromMilliseconds(100), $"Enqueue took {enqueueElapsed.TotalMilliseconds} ms.");

            var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
            while (DateTimeOffset.UtcNow < deadline
                   && !_factory.EmailSender.Sent.Any(m => m.To == email)
                   && !_factory.WebhookSender.DiscordSent.Any(m => m.Url == discord))
            {
                await Task.Delay(25);
            }

            Assert.Contains(_factory.EmailSender.Sent, m => m.To == email);
            Assert.Contains(_factory.WebhookSender.DiscordSent, m => m.Url == discord);

            // Give the dispatcher a moment; each alert is delivered once, never retried/repeated.
            await Task.Delay(250);
            Assert.Single(_factory.EmailSender.Sent, m => m.To == email);
            Assert.Single(_factory.WebhookSender.DiscordSent, m => m.Url == discord);
        }
        finally
        {
            _factory.EmailSender.Delay = TimeSpan.Zero;
        }
    }
}
