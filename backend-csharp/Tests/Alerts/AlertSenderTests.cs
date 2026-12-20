using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PulseGuard.Services;

namespace PulseGuard.Tests.Alerts;

public class AlertSenderTests
{
    [Fact]
    public async Task ResendSender_NotConfigured_ThrowsBeforeTouchingNetwork()
    {
        var handler = new RecordingHttpMessageHandler();
        var sender = new ResendEmailSender(
            new SingleClientHttpClientFactory(handler),
            Options.Create(new ResendOptions()));

        Assert.False(sender.IsConfigured);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sender.SendAsync("owner@example.com", "subject", "body"));
        Assert.Contains("Resend__ApiKey", error.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void ResendOptions_IsConfiguredRequiresApiKeyAndFromEmail()
    {
        Assert.False(new ResendOptions().IsConfigured);
        Assert.False(new ResendOptions { ApiKey = "re_key" }.IsConfigured);
        Assert.False(new ResendOptions { FromEmail = "alerts@example.com" }.IsConfigured);
        Assert.True(new ResendOptions { ApiKey = "re_key", FromEmail = "alerts@example.com" }.IsConfigured);
    }

    [Fact]
    public void ResendOptions_BuildsFromHeaderAndTrimsWhitespace()
    {
        var options = new ResendOptions
        {
            ApiKey = "  re_test_key ",
            FromEmail = " alerts@example.com ",
            FromName = " PulseGuard "
        };

        Assert.Equal("re_test_key", options.EffectiveApiKey);
        Assert.Equal("alerts@example.com", options.EffectiveFromEmail);
        Assert.Equal("PulseGuard <alerts@example.com>", options.EffectiveFrom);

        var noName = new ResendOptions { FromEmail = " alerts@example.com ", FromName = "   " };
        Assert.Equal("alerts@example.com", noName.EffectiveFrom);
    }

    [Fact]
    public async Task ResendSender_PostsEmailPayloadToResend()
    {
        var handler = new RecordingHttpMessageHandler();
        var sender = new ResendEmailSender(
            new SingleClientHttpClientFactory(handler),
            Options.Create(new ResendOptions
            {
                ApiKey = "re_test_key",
                FromEmail = "alerts@example.com",
                FromName = "PulseGuard"
            }));

        await sender.SendAsync("owner@example.com", "[PulseGuard] Incident opened", "line one\nline two");

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api.resend.com/emails", request.Uri.ToString());
        Assert.Equal("application/json", request.ContentType);
        Assert.Equal("Bearer", request.AuthorizationScheme);
        Assert.Equal("re_test_key", request.AuthorizationParameter);

        using var doc = JsonDocument.Parse(request.Body);
        var root = doc.RootElement;
        Assert.Equal("PulseGuard <alerts@example.com>", root.GetProperty("from").GetString());
        Assert.Equal("owner@example.com", Assert.Single(root.GetProperty("to").EnumerateArray()).GetString());
        Assert.Equal("[PulseGuard] Incident opened", root.GetProperty("subject").GetString());
        Assert.Equal("line one\nline two", root.GetProperty("text").GetString());
    }

    [Fact]
    public async Task ResendSender_NonSuccessStatus_ThrowsWithoutLeakingApiKey()
    {
        var handler = new RecordingHttpMessageHandler { StatusCode = HttpStatusCode.TooManyRequests };
        var sender = new ResendEmailSender(
            new SingleClientHttpClientFactory(handler),
            Options.Create(new ResendOptions
            {
                ApiKey = "re_secret_key",
                FromEmail = "alerts@example.com"
            }));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sender.SendAsync("owner@example.com", "subject", "body"));
        Assert.Contains("429", error.Message);
        Assert.DoesNotContain("re_secret_key", error.Message);
    }

    private sealed record CapturedRequest(
        HttpMethod Method,
        Uri Uri,
        string ContentType,
        string? AuthorizationScheme,
        string? AuthorizationParameter,
        string Body);

    private sealed class RecordingHttpMessageHandler : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];

        public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            var contentType = request.Content?.Headers.ContentType?.MediaType ?? string.Empty;
            var auth = request.Headers.Authorization;
            Requests.Add(new CapturedRequest(
                request.Method,
                request.RequestUri!,
                contentType,
                auth?.Scheme,
                auth?.Parameter,
                body));
            return new HttpResponseMessage(StatusCode);
        }
    }

    private sealed class SingleClientHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
