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

    private async Task SaveSettingsAsync(Guid userId, bool emailEnabled)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
        db.AlertSettings.Add(new AlertSettings
        {
            UserId = userId,
            EmailEnabled = emailEnabled,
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
    public async Task DeliverIncidentAlert_OpenThenClose_SendsOneEmailPerTransition()
    {
        var (userId, email) = await CreateUserAsync("deliver-once");
        await SaveSettingsAsync(userId, emailEnabled: true);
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
    }

    [Fact]
    public async Task DeliverIncidentAlert_FailingEmail_IsSwallowedAndNotRetried()
    {
        var (userId, email) = await CreateUserAsync("deliver-failure");
        await SaveSettingsAsync(userId, emailEnabled: true);

        var attemptsBefore = _factory.EmailSender.Attempts;
        _factory.EmailSender.FailWith = new InvalidOperationException("resend unavailable");
        try
        {
            await DeliverAsync(Notification(userId, AlertEventType.IncidentOpened, Guid.NewGuid()));
        }
        finally
        {
            _factory.EmailSender.FailWith = null;
        }

        Assert.Equal(attemptsBefore + 1, _factory.EmailSender.Attempts);
        Assert.DoesNotContain(_factory.EmailSender.Sent, m => m.To == email);
    }

    [Fact]
    public async Task DeliverIncidentAlert_SkipsWhenEmailDisabled()
    {
        var (userId, email) = await CreateUserAsync("deliver-disabled");
        await SaveSettingsAsync(userId, emailEnabled: false);

        var attemptsBefore = _factory.EmailSender.Attempts;
        await DeliverAsync(Notification(userId, AlertEventType.IncidentOpened, Guid.NewGuid()));

        Assert.Equal(attemptsBefore, _factory.EmailSender.Attempts);
        Assert.DoesNotContain(_factory.EmailSender.Sent, m => m.To == email);
    }

    [Fact]
    public async Task DeliverIncidentAlert_SkipsWhenResendIsNotConfigured()
    {
        var (userId, email) = await CreateUserAsync("deliver-unconfigured");
        await SaveSettingsAsync(userId, emailEnabled: true);

        var original = _factory.EmailSender.IsConfigured;
        var attemptsBefore = _factory.EmailSender.Attempts;
        _factory.EmailSender.IsConfigured = false;
        try
        {
            await DeliverAsync(Notification(userId, AlertEventType.IncidentOpened, Guid.NewGuid()));
        }
        finally
        {
            _factory.EmailSender.IsConfigured = original;
        }

        Assert.Equal(attemptsBefore, _factory.EmailSender.Attempts);
        Assert.DoesNotContain(_factory.EmailSender.Sent, m => m.To == email);
    }

    [Fact]
    public async Task SendTest_WhenEmailDisabled_ReturnsNoChannels()
    {
        var (userId, _) = await CreateUserAsync("deliver-test-disabled");
        await SaveSettingsAsync(userId, emailEnabled: false);

        using var scope = _factory.Services.CreateScope();
        var delivery = scope.ServiceProvider.GetRequiredService<AlertDeliveryService>();
        var outcome = await delivery.SendTestAsync(userId);

        Assert.Equal(AlertTestStatus.NoChannels, outcome.Status);
        Assert.Empty(outcome.Results);
        Assert.Contains("Enable email", outcome.Error);
    }

    [Fact]
    public async Task SendTest_WhenEmailSendFails_ReturnsFailedResult()
    {
        var (userId, _) = await CreateUserAsync("deliver-test-failure");
        await SaveSettingsAsync(userId, emailEnabled: true);

        _factory.EmailSender.FailWith = new InvalidOperationException("resend unavailable");
        try
        {
            using var scope = _factory.Services.CreateScope();
            var delivery = scope.ServiceProvider.GetRequiredService<AlertDeliveryService>();
            var outcome = await delivery.SendTestAsync(userId);

            Assert.Equal(AlertTestStatus.Ok, outcome.Status);
            var result = Assert.Single(outcome.Results);
            Assert.Equal("email", result.Channel);
            Assert.False(result.Sent);
            Assert.False(string.IsNullOrWhiteSpace(result.Error));
        }
        finally
        {
            _factory.EmailSender.FailWith = null;
        }
    }

    [Fact]
    public async Task AlertQueue_BackgroundDispatcherDeliversWithoutBlockingCaller()
    {
        var (userId, email) = await CreateUserAsync("deliver-queued");
        await SaveSettingsAsync(userId, emailEnabled: true);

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
                   && !_factory.EmailSender.Sent.Any(m => m.To == email))
            {
                await Task.Delay(25);
            }

            Assert.Contains(_factory.EmailSender.Sent, m => m.To == email);

            // Give the dispatcher a moment; each alert is delivered once, never retried/repeated.
            await Task.Delay(250);
            Assert.Single(_factory.EmailSender.Sent, m => m.To == email);
        }
        finally
        {
            _factory.EmailSender.Delay = TimeSpan.Zero;
        }
    }
}
