using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PulseGuard.Services;

namespace PulseGuard.Tests;

public class MlAnomalyClientTests
{
    private const string MonitorId = "11111111-1111-1111-1111-111111111111";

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

    private static MlDetectRequest SampleRequest() => new(
        MonitorId,
        "Example",
        [new MlDetectPoint(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero), 120, true)],
        3.0);

    private static MlAnomalyClient CreateClient(StubHandler handler, MlOptions? options = null) =>
        new(
            new StubHttpClientFactory(handler),
            Options.Create(options ?? new MlOptions
            {
                ServiceUrl = "http://ml.local/",
                InternalApiKey = " secret "
            }),
            NullLogger<MlAnomalyClient>.Instance);

    [Fact]
    public async Task Detect_WhenNotConfigured_ReturnsNullWithoutAnHttpCall()
    {
        var handler = new StubHandler(_ => throw new InvalidOperationException("HTTP must not be called"));
        var client = CreateClient(handler, new MlOptions());

        var result = await client.DetectAsync(SampleRequest());

        Assert.Null(result);
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task Detect_PostsCamelCaseJsonWithInternalKeyAndParsesResponse()
    {
        const string json = """
        {
          "monitorId": "11111111-1111-1111-1111-111111111111",
          "sufficientData": true,
          "method": "IsolationForest + z-score",
          "totalPoints": 25,
          "anomalyCount": 1,
          "baseline": { "count": 25, "meanMs": 120.5, "stdDevMs": 10.2, "medianMs": 119.0, "p95Ms": 140.0 },
          "anomalies": [
            { "timestamp": "2026-12-01T12:00:00Z", "latencyMs": 900.0, "score": 0.22, "zScore": 4.1, "flaggedBy": "both", "reason": "spike" }
          ]
        }
        """;
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });
        var client = CreateClient(handler);

        var result = await client.DetectAsync(SampleRequest());

        Assert.NotNull(result);
        Assert.True(result!.SufficientData);
        Assert.Equal("IsolationForest + z-score", result.Method);
        Assert.Equal(1, result.AnomalyCount);
        Assert.Equal(120.5, result.Baseline!.MeanMs);
        Assert.Equal("both", result.Anomalies[0].FlaggedBy);
        Assert.Equal(4.1, result.Anomalies[0].ZScore, 3);

        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal("http://ml.local/anomalies/detect", handler.LastRequest.RequestUri!.ToString());
        Assert.Equal("secret", handler.LastRequest.Headers.GetValues(MlAnomalyClient.ApiKeyHeader).Single());

        using var body = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal(MonitorId, body.RootElement.GetProperty("monitorId").GetString());
        Assert.Equal(3.0, body.RootElement.GetProperty("zThreshold").GetDouble());
        var point = body.RootElement.GetProperty("points")[0];
        Assert.Equal(120, point.GetProperty("latencyMs").GetDouble());
        Assert.True(point.GetProperty("success").GetBoolean());
        Assert.True(point.TryGetProperty("timestamp", out _));
    }

    [Fact]
    public async Task Detect_NonSuccessStatus_ReturnsNull()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var client = CreateClient(handler);

        Assert.Null(await client.DetectAsync(SampleRequest()));
    }

    [Fact]
    public async Task Detect_InvalidJson_ReturnsNull()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("not json", Encoding.UTF8, "application/json")
        });
        var client = CreateClient(handler);

        Assert.Null(await client.DetectAsync(SampleRequest()));
    }

    [Fact]
    public async Task Detect_HttpFailure_ReturnsNull()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection refused"));
        var client = CreateClient(handler);

        Assert.Null(await client.DetectAsync(SampleRequest()));
    }
}
