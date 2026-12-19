using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PulseGuard.Services;

namespace PulseGuard.Tests;

public class MlReportClientTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequest = request;
            if (request.Content is not null)
            {
                LastBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return responder(request);
        }
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static MlWeeklyReportRequest SampleRequest(string format = "pdf") => new(
        format,
        new DateTimeOffset(2026, 12, 13, 0, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero),
        [
            new MlReportMonitor(
                "11111111-1111-1111-1111-111111111111",
                "Main API",
                "https://api.example.com/health",
                10,
                9,
                1,
                90.0,
                120.5,
                [new MlReportDaily("2026-12-19", 10, 9, 90.0, 120.5)])
        ]);

    private static MlReportClient CreateClient(StubHandler handler, MlOptions? options = null) =>
        new(
            new StubHttpClientFactory(handler),
            Options.Create(options ?? new MlOptions
            {
                ServiceUrl = "http://ml.local/",
                InternalApiKey = " secret "
            }),
            NullLogger<MlReportClient>.Instance);

    private static HttpResponseMessage BinaryResponse(byte[] bytes, string? mediaType = null)
    {
        var content = new ByteArrayContent(bytes);
        if (mediaType is not null)
        {
            content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        }

        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    [Fact]
    public async Task Render_WhenNotConfigured_ReturnsNullWithoutAnHttpCall()
    {
        var handler = new StubHandler(_ => throw new InvalidOperationException("HTTP must not be called"));
        var client = CreateClient(handler, new MlOptions());

        var result = await client.RenderWeeklyReportAsync(SampleRequest());

        Assert.Null(result);
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task Render_PostsCamelCaseJsonWithInternalKeyAndReadsBinaryResponse()
    {
        var bytes = Encoding.ASCII.GetBytes("%PDF-1.7 rendered report");
        var handler = new StubHandler(_ => BinaryResponse(bytes, "application/pdf"));
        var client = CreateClient(handler);

        var result = await client.RenderWeeklyReportAsync(SampleRequest());

        Assert.NotNull(result);
        Assert.Equal(bytes, result!.Content);
        Assert.Equal("application/pdf", result.ContentType);

        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal("http://ml.local/reports/weekly", handler.LastRequest.RequestUri!.ToString());
        Assert.Equal("secret", handler.LastRequest.Headers.GetValues(MlReportClient.ApiKeyHeader).Single());

        using var body = JsonDocument.Parse(handler.LastBody!);
        var root = body.RootElement;
        Assert.Equal("pdf", root.GetProperty("format").GetString());
        Assert.True(root.TryGetProperty("weekStart", out _));
        Assert.True(root.TryGetProperty("weekEnd", out _));
        Assert.True(root.TryGetProperty("generatedAt", out _));

        var monitor = root.GetProperty("monitors")[0];
        Assert.Equal("11111111-1111-1111-1111-111111111111", monitor.GetProperty("id").GetString());
        Assert.Equal("Main API", monitor.GetProperty("name").GetString());
        Assert.Equal("https://api.example.com/health", monitor.GetProperty("url").GetString());
        Assert.Equal(10, monitor.GetProperty("checkCount").GetInt32());
        Assert.Equal(9, monitor.GetProperty("successCount").GetInt32());
        Assert.Equal(1, monitor.GetProperty("failureCount").GetInt32());
        Assert.Equal(90.0, monitor.GetProperty("uptimePercent").GetDouble());
        Assert.Equal(120.5, monitor.GetProperty("avgLatencyMs").GetDouble());

        var day = monitor.GetProperty("daily")[0];
        Assert.Equal("2026-12-19", day.GetProperty("date").GetString());
        Assert.Equal(10, day.GetProperty("checkCount").GetInt32());
        Assert.Equal(9, day.GetProperty("successCount").GetInt32());
        Assert.Equal(90.0, day.GetProperty("uptimePercent").GetDouble());
        Assert.Equal(120.5, day.GetProperty("avgLatencyMs").GetDouble());
    }

    [Fact]
    public async Task Render_MissingResponseContentType_FallsBackToRequestedFormat()
    {
        var handler = new StubHandler(_ => BinaryResponse([0x89, 0x50, 0x4E, 0x47]));
        var client = CreateClient(handler);

        var result = await client.RenderWeeklyReportAsync(SampleRequest("png"));

        Assert.NotNull(result);
        Assert.Equal("image/png", result!.ContentType);
    }

    [Fact]
    public async Task Render_NonSuccessStatus_ReturnsNull()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var client = CreateClient(handler);

        Assert.Null(await client.RenderWeeklyReportAsync(SampleRequest()));
    }

    [Fact]
    public async Task Render_EmptyBody_ReturnsNull()
    {
        var handler = new StubHandler(_ => BinaryResponse([]));
        var client = CreateClient(handler);

        Assert.Null(await client.RenderWeeklyReportAsync(SampleRequest()));
    }

    [Fact]
    public async Task Render_HttpFailure_ReturnsNull()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection refused"));
        var client = CreateClient(handler);

        Assert.Null(await client.RenderWeeklyReportAsync(SampleRequest()));
    }

    [Fact]
    public async Task Render_Timeout_ReturnsNull()
    {
        var handler = new StubHandler(_ => throw new TaskCanceledException("request timed out"));
        var client = CreateClient(handler);

        Assert.Null(await client.RenderWeeklyReportAsync(SampleRequest()));
    }

    [Fact]
    public async Task Render_CallerCancellation_Propagates()
    {
        var handler = new StubHandler(_ => throw new TaskCanceledException("cancelled"));
        var client = CreateClient(handler);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.RenderWeeklyReportAsync(SampleRequest(), cts.Token));
    }

    [Fact]
    public void ReportTimeout_DefaultsAndClamps()
    {
        Assert.Equal(TimeSpan.FromSeconds(20), new MlOptions().ReportTimeout);
        Assert.Equal(TimeSpan.FromSeconds(20), new MlOptions { ReportTimeoutSeconds = -5 }.ReportTimeout);
        Assert.Equal(TimeSpan.FromSeconds(20), new MlOptions { ReportTimeoutSeconds = 0 }.ReportTimeout);
        Assert.Equal(TimeSpan.FromSeconds(120), new MlOptions { ReportTimeoutSeconds = 999 }.ReportTimeout);
        Assert.Equal(TimeSpan.FromSeconds(45), new MlOptions { ReportTimeoutSeconds = 45 }.ReportTimeout);
    }
}
