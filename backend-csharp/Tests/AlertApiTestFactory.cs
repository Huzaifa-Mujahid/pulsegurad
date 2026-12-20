using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PulseGuard.Services;

namespace PulseGuard.Tests;

/// <summary>Test host for alert tests: real API + fake email sender + Resend config present.</summary>
public sealed class AlertApiTestFactory : TestWebAppFactory
{
    internal FakeEmailAlertSender EmailSender { get; } = new() { IsConfigured = true };

    public AlertApiTestFactory()
        : base(new Dictionary<string, string?>
        {
            ["Resend:ApiKey"] = "re_test_key",
            ["Resend:FromEmail"] = "pulseguard-alerts-test@example.com",
            ["Resend:FromName"] = "PulseGuard"
        })
    {
    }

    protected override void ConfigureAdditionalServices(IServiceCollection services)
    {
        services.RemoveAll<IEmailAlertSender>();
        services.AddSingleton<IEmailAlertSender>(EmailSender);
    }
}
