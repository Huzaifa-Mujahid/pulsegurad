using PulseGuard.Services;

namespace PulseGuard.Tests.Alerts;

public class WebhookUrlValidatorTests
{
    [Theory]
    [InlineData("https://discord.com/api/webhooks/123456789012345678/abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-")]
    [InlineData("https://discordapp.com/api/webhooks/123456789012345678/abcdefghijklmnop")]
    [InlineData("https://discord.com/api/v10/webhooks/123456789012345678/abcdefghijklmnop")]
    [InlineData("  https://discord.com/api/webhooks/123/abc.def-ghi_jkl  ")]
    [InlineData("HTTPS://DISCORD.COM/api/webhooks/123/abcdefgh")]
    public void Discord_AcceptsOfficialWebhookUrls(string url)
    {
        Assert.Null(WebhookUrlValidator.ValidateDiscord(url));
        Assert.True(WebhookUrlValidator.IsOfficialDiscord(url));
    }

    [Theory]
    [InlineData("http://discord.com/api/webhooks/123/abcdefgh")]
    [InlineData("https://discord.com.evil.com/api/webhooks/123/abcdefgh")]
    [InlineData("https://evil-discord.com/api/webhooks/123/abcdefgh")]
    [InlineData("https://evil.com/discord.com/api/webhooks/123/abcdefgh")]
    [InlineData("https://user:pass@discord.com/api/webhooks/123/abcdefgh")]
    [InlineData("https://discord.com:8443/api/webhooks/123/abcdefgh")]
    [InlineData("https://discord.com/api/webhooks/123")]
    [InlineData("https://discord.com/api/webhooks/not-a-snowflake/abcdefgh")]
    [InlineData("https://discord.com/api/webhooks/123/abc%2Fdef")]
    [InlineData("https://discord.com/api/webhooks/123/abc?wait=true")]
    [InlineData("https://discord.com/api/webhooks/123/abc#fragment")]
    [InlineData("https://discord.com/api/webhooks/123/abc/extra")]
    [InlineData("https://discord.com/api/webhooks/123/")]
    [InlineData("https://discord.com/api/v10/notwebhooks/123/abc")]
    [InlineData("https://discord.com/api//webhooks/123/abc")]
    [InlineData("https://discord.com/api/webhooks/123/abc def")]
    [InlineData("https://discord.com@evil.com/api/webhooks/123/abc")]
    [InlineData("https://hooks.slack.com/services/T000/B000/XXXXXXXX")]
    [InlineData("")]
    [InlineData("   ")]
    public void Discord_RejectsNonOfficialOrMalformedUrls(string url)
    {
        Assert.NotNull(WebhookUrlValidator.ValidateDiscord(url));
        Assert.False(WebhookUrlValidator.IsOfficialDiscord(url));
    }

    [Fact]
    public void Discord_RejectsOverlongUrl()
    {
        var url = "https://discord.com/api/webhooks/123/" + new string('a', WebhookUrlValidator.MaxUrlLength);
        Assert.NotNull(WebhookUrlValidator.ValidateDiscord(url));
    }

    [Theory]
    [InlineData("https://hooks.slack.com/services/T123/B456/token-abc_123.def")]
    [InlineData("https://hooks.slack.com/services/T000-A/B000_B/abc.def-123")]
    [InlineData("  https://hooks.slack.com/services/T1/B2/Token_123  ")]
    [InlineData("HTTPS://HOOKS.SLACK.COM/services/T1/B2/Token")]
    public void Slack_AcceptsOfficialWebhookUrls(string url)
    {
        Assert.Null(WebhookUrlValidator.ValidateSlack(url));
        Assert.True(WebhookUrlValidator.IsOfficialSlack(url));
    }

    [Theory]
    [InlineData("http://hooks.slack.com/services/T000/B000/XXXXXXXX")]
    [InlineData("https://hooks.slack.com.evil.com/services/T000/B000/XXXXXXXX")]
    [InlineData("https://evil-hooks.slack.com/services/T000/B000/XXXXXXXX")]
    [InlineData("https://hooks.slack.com:444/services/T000/B000/XXXXXXXX")]
    [InlineData("https://user@hooks.slack.com/services/T000/B000/XXXXXXXX")]
    [InlineData("https://hooks.slack.com/services/T000/B000")]
    [InlineData("https://hooks.slack.com/services/T000/B000/XXXXXXXX/extra")]
    [InlineData("https://hooks.slack.com/workflows/T000/B000/XXXXXXXX")]
    [InlineData("https://hooks.slack.com/services/T000/B000/")]
    [InlineData("https://hooks.slack.com/services/T000//XXXXXXXX")]
    [InlineData("https://hooks.slack.com/services/T000/B000/XXXX%2fXXXX")]
    [InlineData("https://hooks.slack.com/services/T000/B000/XXXXXXXX?x=1")]
    [InlineData("https://hooks.slack.com/services/T000/B000/XXXXXXXX#x")]
    [InlineData("https://discord.com/api/webhooks/123/abcdefgh")]
    [InlineData("")]
    [InlineData("   ")]
    public void Slack_RejectsNonOfficialOrMalformedUrls(string url)
    {
        Assert.NotNull(WebhookUrlValidator.ValidateSlack(url));
        Assert.False(WebhookUrlValidator.IsOfficialSlack(url));
    }
}
