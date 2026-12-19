using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace PulseGuard.Services;

/// <summary>One UTC day in the weekly rollup sent to the Python report renderer.</summary>
public sealed record MlReportDaily(
    string Date,
    int CheckCount,
    int SuccessCount,
    double? UptimePercent,
    double? AvgLatencyMs);

/// <summary>One monitor's user-scoped weekly rollup (response times average successes only).</summary>
public sealed record MlReportMonitor(
    string Id,
    string Name,
    string Url,
    int CheckCount,
    int SuccessCount,
    int FailureCount,
    double? UptimePercent,
    double? AvgLatencyMs,
    IReadOnlyList<MlReportDaily> Daily);

/// <summary>Wire request for <c>POST /reports/weekly</c> (camelCase via JsonSerializerDefaults.Web).</summary>
public sealed record MlWeeklyReportRequest(
    string Format,
    DateTimeOffset WeekStart,
    DateTimeOffset WeekEnd,
    DateTimeOffset GeneratedAt,
    IReadOnlyList<MlReportMonitor> Monitors);

/// <summary>Rendered report bytes and their media type.</summary>
public sealed record MlReportFile(byte[] Content, string ContentType);

/// <summary>Renders weekly reports through the internal Python ML service. Swapped for a fake in tests.</summary>
public interface IMlReportClient
{
    Task<MlReportFile?> RenderWeeklyReportAsync(
        MlWeeklyReportRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// HTTP client for the Python ML service's weekly report endpoint. Every failure (unconfigured,
/// timeout, non-2xx, transport error, empty body) returns null so the API can answer a clean 503.
/// The internal API key is sent as a header and never logged.
/// </summary>
public sealed class MlReportClient(
    IHttpClientFactory httpClientFactory,
    IOptions<MlOptions> options,
    ILogger<MlReportClient> logger) : IMlReportClient
{
    public const string HttpClientName = "MlReports";
    public const string ApiKeyHeader = "X-Internal-Api-Key";
    public const string ReportPath = "/reports/weekly";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly MlOptions _options = options.Value;

    public async Task<MlReportFile?> RenderWeeklyReportAsync(
        MlWeeklyReportRequest request,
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
                _options.EffectiveServiceUrl + ReportPath)
            {
                Content = JsonContent.Create(request, options: JsonOptions)
            };
            message.Headers.TryAddWithoutValidation(ApiKeyHeader, _options.EffectiveInternalApiKey);

            using var response = await http.SendAsync(message, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "ML report service returned {StatusCode} for format {Format}.",
                    (int)response.StatusCode,
                    request.Format);
                return null;
            }

            var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            if (content.Length == 0)
            {
                logger.LogWarning(
                    "ML report service returned an empty body for format {Format}.",
                    request.Format);
                return null;
            }

            var contentType = response.Content.Headers.ContentType?.MediaType;
            if (string.IsNullOrWhiteSpace(contentType))
            {
                contentType = request.Format == "png" ? "image/png" : "application/pdf";
            }

            return new MlReportFile(content, contentType);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("ML report service timed out for format {Format}.", request.Format);
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or NotSupportedException or JsonException)
        {
            logger.LogWarning(ex, "ML report service request failed for format {Format}.", request.Format);
            return null;
        }
    }
}
