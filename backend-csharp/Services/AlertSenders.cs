using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace PulseGuard.Services;

/// <summary>Sends plain-text alert emails. Swapped for a fake in tests.</summary>
public interface IEmailAlertSender
{
    bool IsConfigured { get; }

    Task SendAsync(string toEmail, string subject, string body, CancellationToken cancellationToken = default);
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
