using Microsoft.Extensions.Options;
using PulseGuard.Services;

namespace PulseGuard.Tests.Alerts;

public class AlertSenderTests
{
    [Fact]
    public async Task GmailSender_NotConfigured_ThrowsBeforeTouchingNetwork()
    {
        var sender = new GmailSmtpEmailSender(Options.Create(new GmailOptions()));

        Assert.False(sender.IsConfigured);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sender.SendAsync("owner@example.com", "subject", "body"));
        Assert.Contains("Gmail__Email", error.Message);
    }

    [Fact]
    public void GmailOptions_IsConfiguredRequiresEmailAndAppPassword()
    {
        Assert.False(new GmailOptions().IsConfigured);
        Assert.False(new GmailOptions { Email = "bot@example.com" }.IsConfigured);
        Assert.False(new GmailOptions { AppPassword = "abcd efgh ijkl mnop" }.IsConfigured);
        Assert.True(new GmailOptions { Email = "bot@example.com", AppPassword = "abcd efgh ijkl mnop" }.IsConfigured);
    }

    [Fact]
    public void GmailOptions_StripsWhitespaceFromAppPassword()
    {
        var options = new GmailOptions { Email = "  bot@example.com ", AppPassword = " abcd efgh\tijkl mnop " };
        Assert.Equal("bot@example.com", options.EffectiveEmail);
        Assert.Equal("abcdefghijklmnop", options.EffectiveAppPassword);
    }
}
