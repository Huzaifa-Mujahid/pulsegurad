using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace PulseGuard.Services;

/// <summary>Sends plain-text alert emails. Swapped for a fake in tests.</summary>
public interface IEmailAlertSender
{
    bool IsConfigured { get; }

    Task SendAsync(string toEmail, string subject, string body, CancellationToken cancellationToken = default);
}

/// <summary>Posts alert messages to Discord and Slack incoming webhooks. Swapped for a fake in tests.</summary>
public interface IAlertWebhookSender
{
    Task SendDiscordAsync(string webhookUrl, string content, CancellationToken cancellationToken = default);

    Task SendSlackAsync(string webhookUrl, string content, CancellationToken cancellationToken = default);
}

/// <summary>Sends alert emails through Gmail SMTP using an app password from configuration.</summary>
public sealed class GmailSmtpEmailSender(IOptions<GmailOptions> options) : IEmailAlertSender
{
    public const string GmailHost = "smtp.gmail.com";
    public const int GmailPort = 587;

    private readonly GmailOptions _options = options.Value;

    public bool IsConfigured => _options.IsConfigured;

    public async Task SendAsync(
        string toEmail,
        string subject,
        string body,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException(
                "Gmail SMTP is not configured. Set Gmail__Email and Gmail__AppPassword.");
        }

        using var message = new MailMessage
        {
            From = new MailAddress(_options.EffectiveEmail),
            Subject = subject,
            Body = body,
            IsBodyHtml = false
        };
        message.To.Add(new MailAddress(toEmail.Trim()));

        using var client = new SmtpClient(GmailHost, GmailPort)
        {
            EnableSsl = true,
            UseDefaultCredentials = false,
            Credentials = new NetworkCredential(_options.EffectiveEmail, _options.EffectiveAppPassword),
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = 10_000
        };

        await client.SendMailAsync(message, cancellationToken);
    }
}

/// <summary>Posts JSON payloads to validated official Discord/Slack webhook URLs.</summary>
public sealed class HttpWebhookAlertSender(
    IHttpClientFactory httpClientFactory,
    ILogger<HttpWebhookAlertSender> logger) : IAlertWebhookSender
{
    public const string HttpClientName = "AlertWebhooks";
    private const int MaxContentLength = 1800;

    public async Task SendDiscordAsync(
        string webhookUrl,
        string content,
        CancellationToken cancellationToken = default)
    {
        var error = WebhookUrlValidator.ValidateDiscord(webhookUrl);
        if (error is not null)
        {
            throw new InvalidOperationException(error);
        }

        await PostAsync(
            webhookUrl.Trim(),
            new { content = Truncate(content, MaxContentLength) },
            "Discord",
            cancellationToken);
    }

    public async Task SendSlackAsync(
        string webhookUrl,
        string content,
        CancellationToken cancellationToken = default)
    {
        var error = WebhookUrlValidator.ValidateSlack(webhookUrl);
        if (error is not null)
        {
            throw new InvalidOperationException(error);
        }

        await PostAsync(
            webhookUrl.Trim(),
            new { text = Truncate(content, MaxContentLength) },
            "Slack",
            cancellationToken);
    }

    private async Task PostAsync(
        string webhookUrl,
        object payload,
        string channel,
        CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(payload);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(webhookUrl, UriKind.Absolute))
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

        var client = httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning(
                "{Channel} webhook rejected an alert with HTTP {StatusCode}.",
                channel,
                (int)response.StatusCode);
            throw new InvalidOperationException(
                $"{channel} webhook returned HTTP {(int)response.StatusCode}.");
        }
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
