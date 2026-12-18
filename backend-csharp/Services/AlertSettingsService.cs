using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PulseGuard.Contracts;
using PulseGuard.Data;
using PulseGuard.Data.Entities;

namespace PulseGuard.Services;

public enum AlertSettingsStatus
{
    Ok,
    BadRequest,
    NotFound
}

public sealed record AlertSettingsResult(
    AlertSettingsStatus Status,
    AlertSettingsResponse? Settings = null,
    string? Error = null)
{
    public static AlertSettingsResult Success(AlertSettingsResponse settings) =>
        new(AlertSettingsStatus.Ok, settings);

    public static AlertSettingsResult BadRequest(string error) =>
        new(AlertSettingsStatus.BadRequest, Error: error);

    public static AlertSettingsResult NotFound() =>
        new(AlertSettingsStatus.NotFound, Error: "User not found.");
}

/// <summary>Reads and updates the logged-in user's alert preferences. User-scoped only.</summary>
public sealed class AlertSettingsService(PulseGuardDbContext db, IOptions<GmailOptions> gmailOptions)
{
    private readonly GmailOptions _gmail = gmailOptions.Value;

    /// <summary>Returns the user's settings, creating none; null when the account no longer exists.</summary>
    public async Task<AlertSettingsResponse?> GetAsync(Guid userId, CancellationToken ct = default)
    {
        var userEmail = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.Email)
            .SingleOrDefaultAsync(ct);
        if (userEmail is null)
        {
            return null;
        }

        var settings = await db.AlertSettings
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.UserId == userId, ct);

        return ToResponse(userEmail, settings);
    }

    public async Task<AlertSettingsResult> UpdateAsync(
        Guid userId,
        UpdateAlertSettingsRequest request,
        CancellationToken ct = default)
    {
        var discord = NormalizeWebhook(request.DiscordWebhookUrl);
        if (discord is not null)
        {
            var error = WebhookUrlValidator.ValidateDiscord(discord);
            if (error is not null)
            {
                return AlertSettingsResult.BadRequest(error);
            }
        }

        var slack = NormalizeWebhook(request.SlackWebhookUrl);
        if (slack is not null)
        {
            var error = WebhookUrlValidator.ValidateSlack(slack);
            if (error is not null)
            {
                return AlertSettingsResult.BadRequest(error);
            }
        }

        var userEmail = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.Email)
            .SingleOrDefaultAsync(ct);
        if (userEmail is null)
        {
            return AlertSettingsResult.NotFound();
        }

        var settings = await db.AlertSettings.SingleOrDefaultAsync(a => a.UserId == userId, ct);
        if (settings is null)
        {
            settings = new AlertSettings { UserId = userId };
            db.AlertSettings.Add(settings);
        }

        settings.EmailEnabled = request.EmailEnabled;
        settings.DiscordWebhookUrl = discord;
        settings.SlackWebhookUrl = slack;
        settings.UpdatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);
        return AlertSettingsResult.Success(ToResponse(userEmail, settings));
    }

    private AlertSettingsResponse ToResponse(string accountEmail, AlertSettings? settings) =>
        new(
            EmailEnabled: settings?.EmailEnabled ?? false,
            AccountEmail: accountEmail,
            SmtpConfigured: _gmail.IsConfigured,
            DiscordWebhookUrl: settings?.DiscordWebhookUrl,
            SlackWebhookUrl: settings?.SlackWebhookUrl,
            UpdatedAt: settings?.UpdatedAt);

    private static string? NormalizeWebhook(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }
}
