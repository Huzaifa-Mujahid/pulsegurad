using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PulseGuard.Contracts;
using PulseGuard.Data;

namespace PulseGuard.Services;

public enum AlertTestStatus
{
    Ok,
    NoChannels,
    UserNotFound
}

public sealed record AlertTestOutcome(
    AlertTestStatus Status,
    IReadOnlyList<AlertChannelResult> Results,
    string? Error = null)
{
    public static AlertTestOutcome Success(IReadOnlyList<AlertChannelResult> results) =>
        new(AlertTestStatus.Ok, results);

    public static AlertTestOutcome NoChannels(string error) =>
        new(AlertTestStatus.NoChannels, [], error);

    public static AlertTestOutcome UserNotFound() =>
        new(AlertTestStatus.UserNotFound, [], "User not found.");
}

/// <summary>
/// Delivers incident open/close alerts to the owner's enabled channels and sends test alerts.
/// Each channel is attempted independently; failures are logged and never block other channels
/// or the monitoring engine.
/// </summary>
public sealed class AlertDeliveryService(
    PulseGuardDbContext db,
    IEmailAlertSender emailSender,
    IAlertWebhookSender webhookSender,
    ILogger<AlertDeliveryService> logger)
{
    public async Task DeliverIncidentAlertAsync(AlertNotification notification, CancellationToken ct = default)
    {
        var recipient = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == notification.UserId)
            .Select(u => new { u.Email })
            .SingleOrDefaultAsync(ct);
        if (recipient is null)
        {
            logger.LogInformation(
                "Skipping alert for monitor {MonitorId}: owner account no longer exists.",
                notification.MonitorId);
            return;
        }

        var settings = await db.AlertSettings
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.UserId == notification.UserId, ct);
        if (settings is null)
        {
            return;
        }

        var subject = BuildSubject(notification);
        var emailBody = BuildEmailBody(notification);
        var chatText = BuildChatText(notification);

        if (settings.EmailEnabled)
        {
            if (!emailSender.IsConfigured)
            {
                logger.LogWarning(
                    "Email alert skipped for monitor {MonitorId}: Gmail SMTP is not configured.",
                    notification.MonitorId);
            }
            else
            {
                await TrySendAsync(
                    "Email",
                    notification,
                    () => emailSender.SendAsync(recipient.Email, subject, emailBody, ct),
                    ct);
            }
        }

        if (!string.IsNullOrWhiteSpace(settings.DiscordWebhookUrl))
        {
            var error = WebhookUrlValidator.ValidateDiscord(settings.DiscordWebhookUrl);
            if (error is not null)
            {
                logger.LogWarning(
                    "Discord alert skipped for monitor {MonitorId}: stored webhook URL is not an official Discord URL.",
                    notification.MonitorId);
            }
            else
            {
                await TrySendAsync(
                    "Discord",
                    notification,
                    () => webhookSender.SendDiscordAsync(settings.DiscordWebhookUrl, chatText, ct),
                    ct);
            }
        }

        if (!string.IsNullOrWhiteSpace(settings.SlackWebhookUrl))
        {
            var error = WebhookUrlValidator.ValidateSlack(settings.SlackWebhookUrl);
            if (error is not null)
            {
                logger.LogWarning(
                    "Slack alert skipped for monitor {MonitorId}: stored webhook URL is not an official Slack URL.",
                    notification.MonitorId);
            }
            else
            {
                await TrySendAsync(
                    "Slack",
                    notification,
                    () => webhookSender.SendSlackAsync(settings.SlackWebhookUrl, chatText, ct),
                    ct);
            }
        }
    }

    public async Task<AlertTestOutcome> SendTestAsync(Guid userId, CancellationToken ct = default)
    {
        var recipient = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Email })
            .SingleOrDefaultAsync(ct);
        if (recipient is null)
        {
            return AlertTestOutcome.UserNotFound();
        }

        var settings = await db.AlertSettings
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.UserId == userId, ct);

        var emailEnabled = settings?.EmailEnabled ?? false;
        var discordUrl = settings?.DiscordWebhookUrl;
        var slackUrl = settings?.SlackWebhookUrl;
        var hasDiscord = !string.IsNullOrWhiteSpace(discordUrl);
        var hasSlack = !string.IsNullOrWhiteSpace(slackUrl);

        if (!emailEnabled && !hasDiscord && !hasSlack)
        {
            return AlertTestOutcome.NoChannels(
                "Enable email alerts or add a Discord or Slack webhook before sending a test.");
        }

        var now = DateTimeOffset.UtcNow;
        var results = new List<AlertChannelResult>();

        if (emailEnabled)
        {
            if (!emailSender.IsConfigured)
            {
                results.Add(new AlertChannelResult(
                    "email",
                    false,
                    null,
                    "Gmail SMTP is not configured on the server. Set Gmail__Email and Gmail__AppPassword."));
            }
            else
            {
                try
                {
                    await emailSender.SendAsync(
                        recipient.Email,
                        "[PulseGuard] Test alert",
                        BuildTestEmailBody(now),
                        ct);
                    results.Add(new AlertChannelResult(
                        "email",
                        true,
                        $"Test email sent to {recipient.Email}.",
                        null));
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Test email alert failed for user {UserId}.", userId);
                    results.Add(new AlertChannelResult(
                        "email",
                        false,
                        null,
                        "Could not send the test email. Check the server's Gmail SMTP settings."));
                }
            }
        }

        if (hasDiscord)
        {
            try
            {
                var error = WebhookUrlValidator.ValidateDiscord(discordUrl);
                if (error is not null)
                {
                    results.Add(new AlertChannelResult("discord", false, null, error));
                }
                else
                {
                    await webhookSender.SendDiscordAsync(discordUrl!, BuildTestChatText(now), ct);
                    results.Add(new AlertChannelResult(
                        "discord",
                        true,
                        "Discord webhook accepted the test message.",
                        null));
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Test Discord alert failed for user {UserId}.", userId);
                results.Add(new AlertChannelResult(
                    "discord",
                    false,
                    null,
                    "Discord webhook did not accept the test message."));
            }
        }

        if (hasSlack)
        {
            try
            {
                var error = WebhookUrlValidator.ValidateSlack(slackUrl);
                if (error is not null)
                {
                    results.Add(new AlertChannelResult("slack", false, null, error));
                }
                else
                {
                    await webhookSender.SendSlackAsync(slackUrl!, BuildTestChatText(now), ct);
                    results.Add(new AlertChannelResult(
                        "slack",
                        true,
                        "Slack webhook accepted the test message.",
                        null));
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Test Slack alert failed for user {UserId}.", userId);
                results.Add(new AlertChannelResult(
                    "slack",
                    false,
                    null,
                    "Slack webhook did not accept the test message."));
            }
        }

        return AlertTestOutcome.Success(results);
    }

    private async Task TrySendAsync(
        string channel,
        AlertNotification notification,
        Func<Task> send,
        CancellationToken ct)
    {
        try
        {
            await send();
            logger.LogInformation(
                "{Channel} alert sent for monitor {MonitorId} ({Type}).",
                channel,
                notification.MonitorId,
                notification.Type);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "{Channel} alert failed for monitor {MonitorId} ({Type}); delivery is best-effort and not retried.",
                channel,
                notification.MonitorId,
                notification.Type);
        }
    }

    private static string BuildSubject(AlertNotification n) => n.Type == AlertEventType.IncidentOpened
        ? $"[PulseGuard] Incident opened: {n.MonitorName} is down"
        : $"[PulseGuard] Incident resolved: {n.MonitorName} is back up";

    private static string BuildEmailBody(AlertNotification n)
    {
        var lines = new List<string>
        {
            "PulseGuard incident alert",
            string.Empty,
            $"Monitor: {n.MonitorName}",
            $"URL: {n.MonitorUrl}",
        };

        if (n.Type == AlertEventType.IncidentOpened)
        {
            lines.Add("Status: Incident opened");
            lines.Add($"Reason: {n.Reason ?? "Monitor check failed."}");
            lines.Add($"Started (UTC): {FormatUtc(n.StartedAt)}");
            lines.Add($"Detected (UTC): {FormatUtc(n.OccurredAt)}");
        }
        else
        {
            lines.Add("Status: Incident resolved");
            lines.Add($"Started (UTC): {FormatUtc(n.StartedAt)}");
            lines.Add($"Resolved (UTC): {FormatUtc(n.OccurredAt)}");
            lines.Add($"Duration: {FormatDuration(n.DurationSeconds ?? 0)}");
        }

        lines.Add($"Incident ID: {n.IncidentId}");
        lines.Add(string.Empty);
        lines.Add("You are receiving this because alerts are enabled in your PulseGuard account.");
        return string.Join('\n', lines);
    }

    private static string BuildChatText(AlertNotification n)
    {
        if (n.Type == AlertEventType.IncidentOpened)
        {
            return $"PulseGuard: Incident OPENED for {n.MonitorName}\n" +
                   $"{n.MonitorUrl}\n" +
                   $"Reason: {n.Reason ?? "Monitor check failed."}\n" +
                   $"Started (UTC): {FormatUtc(n.StartedAt)}";
        }

        return $"PulseGuard: Incident RESOLVED for {n.MonitorName}\n" +
               $"{n.MonitorUrl}\n" +
               $"Resolved (UTC): {FormatUtc(n.OccurredAt)}\n" +
               $"Duration: {FormatDuration(n.DurationSeconds ?? 0)}";
    }

    private static string BuildTestEmailBody(DateTimeOffset now) =>
        "PulseGuard test alert\n\n" +
        "If you received this message, alert emails are configured correctly for your account.\n" +
        $"Time (UTC): {FormatUtc(now)}\n";

    private static string BuildTestChatText(DateTimeOffset now) =>
        $"PulseGuard test alert: this webhook is configured correctly. Time (UTC): {FormatUtc(now)}";

    private static string FormatUtc(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);

    private static string FormatDuration(int totalSeconds)
    {
        var seconds = Math.Max(0, totalSeconds);
        if (seconds < 60) return $"{seconds}s";
        var minutes = seconds / 60;
        if (minutes < 60) return $"{minutes}m {seconds % 60}s";
        var hours = minutes / 60;
        if (hours < 24) return $"{hours}h {minutes % 60}m";
        var days = hours / 24;
        return $"{days}d {hours % 24}h";
    }
}
