using System.Net.Http.Headers;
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

/// <summary>Sends alert emails through the Resend HTTP API using configuration from ResendOptions.</summary>
public sealed class ResendEmailSender(
    IHttpClientFactory httpClientFactory,
    IOptions<ResendOptions> options) : IEmailAlertSender
{
    public const string HttpClientName = "Resend";
    public static readonly Uri EmailsEndpoint = new("https://api.resend.com/emails");

    private readonly ResendOptions _options = options.Value;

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
                "Resend is not configured. Set Resend__ApiKey and Resend__FromEmail.");
        }

        var payload = new
        {
            from = _options.EffectiveFrom,
            to = new[] { toEmail.Trim() },
            subject,
            text = body
        };
        var json = JsonSerializer.Serialize(payload);

        using var request = new HttpRequestMessage(HttpMethod.Post, EmailsEndpoint)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.EffectiveApiKey);

        var client = httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Resend rejected the alert email with HTTP {(int)response.StatusCode}.");
        }
    }
}
