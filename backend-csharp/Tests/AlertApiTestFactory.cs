using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PulseGuard.Services;

namespace PulseGuard.Tests;

/// <summary>Test host for alert tests: real API + fake email sender + Gmail SMTP config present.</summary>
public sealed class AlertApiTestFactory : TestWebAppFactory
{
    internal FakeEmailAlertSender EmailSender { get; } = new() { IsConfigured = true };

    public AlertApiTestFactory()
        : base(new Dictionary<string, string?>
        {
            ["Gmail:Email"] = "pulseguard-alerts-test@example.com",
            ["Gmail:AppPassword"] = "test-app-password"
        })
    {
    }

    protected override void ConfigureAdditionalServices(IServiceCollection services)
    {
        services.RemoveAll<IEmailAlertSender>();
        services.AddSingleton<IEmailAlertSender>(EmailSender);
    }
}
