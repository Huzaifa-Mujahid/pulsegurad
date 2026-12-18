using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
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

    [Fact]
    public async Task WebhookSender_PostsDiscordAndSlackPayloads()
    {
        var handler = new RecordingHttpMessageHandler();
        var sender = new HttpWebhookAlertSender(new SingleClientHttpClientFactory(handler), new NullLogger<HttpWebhookAlertSender>());
        var discord = "https://discord.com/api/webhooks/123456789012345678/abcdefgh";
        var slack = "https://hooks.slack.com/services/T000/B000/XXXXXXXX";

        await sender.SendDiscordAsync(discord, "PulseGuard: Incident OPENED");
        await sender.SendSlackAsync(slack, "PulseGuard: Incident CLOSED");

        Assert.Equal(2, handler.Requests.Count);

        Assert.Equal(HttpMethod.Post, handler.Requests[0].Method);
        Assert.Equal(discord, handler.Requests[0].Uri.ToString());
        Assert.Equal("application/json", handler.Requests[0].ContentType);
        Assert.Contains("\"content\":\"PulseGuard: Incident OPENED\"", handler.Requests[0].Body);

        Assert.Equal(HttpMethod.Post, handler.Requests[1].Method);
        Assert.Equal(slack, handler.Requests[1].Uri.ToString());
        Assert.Equal("application/json", handler.Requests[1].ContentType);
        Assert.Contains("\"text\":\"PulseGuard: Incident CLOSED\"", handler.Requests[1].Body);
    }

    [Fact]
    public async Task WebhookSender_TruncatesVeryLongContent()
    {
        var handler = new RecordingHttpMessageHandler();
        var sender = new HttpWebhookAlertSender(new SingleClientHttpClientFactory(handler), new NullLogger<HttpWebhookAlertSender>());

        await sender.SendDiscordAsync(
            "https://discord.com/api/webhooks/123456789012345678/abcdefgh",
            new string('x', 5000));

        var body = handler.Requests.Single().Body;
        Assert.True(body.Length < 2500, $"Payload was {body.Length} chars.");
        Assert.Contains(new string('x', 100), body);
    }

    [Theory]
    [InlineData("https://discord.com.evil.com/api/webhooks/123/abcdefgh")]
    [InlineData("http://discord.com/api/webhooks/123/abcdefgh")]
    public async Task WebhookSender_RejectsInvalidDiscordUrlsWithoutSending(string url)
    {
        var handler = new RecordingHttpMessageHandler();
        var sender = new HttpWebhookAlertSender(new SingleClientHttpClientFactory(handler), new NullLogger<HttpWebhookAlertSender>());

        await Assert.ThrowsAsync<InvalidOperationException>(() => sender.SendDiscordAsync(url, "hello"));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("https://hooks.slack.com.evil.com/services/T/B/X")]
    [InlineData("http://hooks.slack.com/services/T/B/X")]
    public async Task WebhookSender_RejectsInvalidSlackUrlsWithoutSending(string url)
    {
        var handler = new RecordingHttpMessageHandler();
        var sender = new HttpWebhookAlertSender(new SingleClientHttpClientFactory(handler), new NullLogger<HttpWebhookAlertSender>());

        await Assert.ThrowsAsync<InvalidOperationException>(() => sender.SendSlackAsync(url, "hello"));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task WebhookSender_NonSuccessStatus_Throws()
    {
        var handler = new RecordingHttpMessageHandler { StatusCode = HttpStatusCode.TooManyRequests };
        var sender = new HttpWebhookAlertSender(new SingleClientHttpClientFactory(handler), new NullLogger<HttpWebhookAlertSender>());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sender.SendSlackAsync("https://hooks.slack.com/services/T000/B000/XXXXXXXX", "hello"));
        Assert.Contains("429", error.Message);
    }

    private sealed record CapturedRequest(HttpMethod Method, Uri Uri, string ContentType, string Body);

    private sealed class RecordingHttpMessageHandler : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];

        public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.NoContent;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            var contentType = request.Content?.Headers.ContentType?.MediaType ?? string.Empty;
            Requests.Add(new CapturedRequest(
                request.Method,
                request.RequestUri!,
                contentType,
                body));
            return new HttpResponseMessage(StatusCode);
        }
    }

    private sealed class SingleClientHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class NullLogger<T> : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => false;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
        }
    }
}
