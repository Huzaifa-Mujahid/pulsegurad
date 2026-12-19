using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace PulseGuard.Services;

/// <summary>One check result sent to the Python service. Failed checks are sent too.</summary>
public sealed record MlDetectPoint(DateTimeOffset Timestamp, double LatencyMs, bool Success);

/// <summary>Wire request for <c>POST /anomalies/detect</c> (camelCase via JsonSerializerDefaults.Web).</summary>
public sealed record MlDetectRequest(
    string MonitorId,
    string? MonitorName,
    IReadOnlyList<MlDetectPoint> Points,
    double ZThreshold);

/// <summary>Baseline latency statistics returned by the ML service.</summary>
public sealed record MlBaseline(
    int Count,
    double? MeanMs,
    double? StdDevMs,
    double? MedianMs,
    double? P95Ms);

/// <summary>One anomaly returned by the ML service.</summary>
public sealed record MlAnomaly(
    DateTimeOffset Timestamp,
    double LatencyMs,
    double Score,
    double ZScore,
    string FlaggedBy,
    string Reason);

/// <summary>Wire response from <c>POST /anomalies/detect</c>.</summary>
public sealed record MlDetectResponse(
    string MonitorId,
    bool SufficientData,
    string Method,
    int TotalPoints,
    int AnomalyCount,
    MlBaseline? Baseline,
    IReadOnlyList<MlAnomaly> Anomalies);

/// <summary>Talks to the internal Python ML service. Swapped for a fake in tests.</summary>
public interface IMlAnomalyClient
{
    Task<MlDetectResponse?> DetectAsync(
        MlDetectRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// HTTP client for the Python ML service. Every failure (unconfigured, timeout, non-2xx, bad JSON)
/// returns null so anomaly detection can never break monitoring. The internal API key is sent as a
/// header and never logged.
/// </summary>
public sealed class MlAnomalyClient(
    IHttpClientFactory httpClientFactory,
    IOptions<MlOptions> options,
    ILogger<MlAnomalyClient> logger) : IMlAnomalyClient
{
    public const string HttpClientName = "MlService";
    public const string ApiKeyHeader = "X-Internal-Api-Key";
    public const string DetectPath = "/anomalies/detect";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly MlOptions _options = options.Value;

    public async Task<MlDetectResponse?> DetectAsync(
        MlDetectRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_options.IsConfigured)
        {
            return null;
        }

        try
        {
            using var http = httpClientFactory.CreateClient(HttpClientName);
            using var message = new HttpRequestMessage(
                HttpMethod.Post,
                _options.EffectiveServiceUrl + DetectPath)
            {
                Content = JsonContent.Create(request, options: JsonOptions)
            };
            message.Headers.TryAddWithoutValidation(ApiKeyHeader, _options.EffectiveInternalApiKey);

            using var response = await http.SendAsync(message, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "ML service returned {StatusCode} for monitor {MonitorId}.",
                    (int)response.StatusCode,
                    request.MonitorId);
                return null;
            }

            return await response.Content.ReadFromJsonAsync<MlDetectResponse>(
                JsonOptions,
                cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("ML service timed out for monitor {MonitorId}.", request.MonitorId);
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException)
        {
            logger.LogWarning(ex, "ML service request failed for monitor {MonitorId}.", request.MonitorId);
            return null;
        }
    }
}
