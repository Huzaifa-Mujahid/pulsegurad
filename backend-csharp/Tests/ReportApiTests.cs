using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PulseGuard.Data;
using PulseGuard.Data.Entities;
using PulseGuard.Services;

namespace PulseGuard.Tests;

public class ReportApiTests : IClassFixture<ReportApiTestFactory>
{
    private readonly ReportApiTestFactory _factory;

    public ReportApiTests(ReportApiTestFactory factory)
    {
        _factory = factory;
        _factory.EnsureDatabaseCreated();
    }

    private static MlReportFile PdfFile() =>
        new(Encoding.ASCII.GetBytes("%PDF-1.7 fake weekly report"), "application/pdf");

    private static MlReportFile PngFile() =>
        new([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3], "image/png");

    private void UseFake(MlReportFile? response)
    {
        _factory.MlClient.Response = response;
        _factory.MlClient.ThrowWith = null;
    }

    private static async Task<Guid> CreateMonitorAsync(
        HttpClient client,
        string name = "Report monitor",
        string url = "https://example.com/health")
    {
        var response = await client.PostAsJsonAsync("/api/monitors", new
        {
            name = $"{name} {Guid.NewGuid():N}",
            url,
            intervalSeconds = 300,
            isPublic = false
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        return body.GetProperty("id").GetGuid();
    }

    private async Task SeedLogAsync(
        Guid monitorId,
        DateTimeOffset timestamp,
        int latencyMs,
        bool success)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
        db.PingLogs.Add(new PingLog
        {
            MonitorId = monitorId,
            Timestamp = timestamp,
            LatencyMs = latencyMs,
            StatusCode = success ? 200 : 500,
            Success = success
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Weekly_DefaultsToPdf_AndBuildsUserScopedSevenDayRollup()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("report-owner"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        var monitorId = await CreateMonitorAsync(client, "Main API", "https://api.example.com/health");

        var (otherToken, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("report-other"));
        using var otherClient = ApiTestHelpers.CreateAuthedClient(_factory, otherToken);
        var foreignMonitorId = await CreateMonitorAsync(otherClient, "Foreign API");

        var before = DateTimeOffset.UtcNow;
        var todayUtc = new DateTimeOffset(before.Year, before.Month, before.Day, 0, 0, 0, TimeSpan.Zero);
        await SeedLogAsync(monitorId, before.AddDays(-1), 200, success: true);
        await SeedLogAsync(monitorId, before.AddMinutes(-5), 100, success: true);
        await SeedLogAsync(monitorId, before.AddMinutes(-3), 300, success: true);
        await SeedLogAsync(monitorId, before.AddMinutes(-1), 900, success: false);
        // Outside the trailing 7-day window — must not be included.
        await SeedLogAsync(monitorId, todayUtc.AddDays(-8).AddHours(1), 5000, success: true);
        // Another user's log — must never leak into this report.
        await SeedLogAsync(foreignMonitorId, before.AddMinutes(-5), 777, success: true);

        var fake = PdfFile();
        UseFake(fake);

        var response = await client.GetAsync("/api/reports/weekly");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        var filename = response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        Assert.StartsWith("pulseguard-weekly-report-", filename);
        Assert.EndsWith(".pdf", filename);
        Assert.Equal(fake.Content, await response.Content.ReadAsByteArrayAsync());

        var request = _factory.MlClient.Requests.Last();
        Assert.Equal("pdf", request.Format);
        Assert.Equal(todayUtc.AddDays(-6), request.WeekStart);
        Assert.Equal(request.WeekEnd, request.GeneratedAt);
        Assert.True(request.WeekEnd >= before);
        Assert.True(request.WeekStart.AddDays(6) == todayUtc);

        var monitor = Assert.Single(request.Monitors);
        Assert.Equal(monitorId.ToString("D"), monitor.Id);
        Assert.Equal("https://api.example.com/health", monitor.Url);
        Assert.Equal(4, monitor.CheckCount);
        Assert.Equal(3, monitor.SuccessCount);
        Assert.Equal(1, monitor.FailureCount);
        Assert.Equal(75, monitor.UptimePercent);
        // Failed checks are excluded from the response-time average: (200 + 100 + 300) / 3.
        Assert.Equal(200, monitor.AvgLatencyMs);

        Assert.Equal(7, monitor.Daily.Count);
        Assert.Equal(
            Enumerable.Range(0, 7).Select(offset => todayUtc.AddDays(-6 + offset).ToString("yyyy-MM-dd")),
            monitor.Daily.Select(day => day.Date));

        var today = monitor.Daily[6];
        Assert.Equal(3, today.CheckCount);
        Assert.Equal(2, today.SuccessCount);
        Assert.Equal(66.67, today.UptimePercent);
        Assert.Equal(200, today.AvgLatencyMs);

        var yesterday = monitor.Daily[5];
        Assert.Equal(1, yesterday.CheckCount);
        Assert.Equal(1, yesterday.SuccessCount);
        Assert.Equal(100, yesterday.UptimePercent);
        Assert.Equal(200, yesterday.AvgLatencyMs);

        var emptyDay = monitor.Daily[0];
        Assert.Equal(0, emptyDay.CheckCount);
        Assert.Equal(0, emptyDay.SuccessCount);
        Assert.Null(emptyDay.UptimePercent);
        Assert.Null(emptyDay.AvgLatencyMs);

        Assert.DoesNotContain(request.Monitors, m => m.Id == foreignMonitorId.ToString("D"));
    }

    [Fact]
    public async Task Weekly_SupportsPngFormatCaseInsensitively()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("report-png"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        await CreateMonitorAsync(client);

        var fake = PngFile();
        UseFake(fake);

        var response = await client.GetAsync("/api/reports/weekly?format=PNG");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        Assert.EndsWith(
            ".png",
            response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.Equal(fake.Content, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal("png", _factory.MlClient.Requests.Last().Format);
    }

    [Fact]
    public async Task Weekly_WithNoMonitors_SendsAnEmptyRollup()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("report-empty"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);

        var fake = PdfFile();
        UseFake(fake);

        var response = await client.GetAsync("/api/reports/weekly");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(fake.Content, await response.Content.ReadAsByteArrayAsync());
        Assert.Empty(_factory.MlClient.Requests.Last().Monitors);
    }

    [Theory]
    [InlineData("csv")]
    [InlineData("jpg")]
    public async Task Weekly_WithInvalidFormat_Returns400WithoutCallingMl(string format)
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("report-bad-format"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        UseFake(PdfFile());
        var callsBefore = _factory.MlClient.Requests.Count;

        var response = await client.GetAsync($"/api/reports/weekly?format={format}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.Equal("format must be pdf or png.", body.GetProperty("error").GetString());
        Assert.Equal(callsBefore, _factory.MlClient.Requests.Count);
    }

    [Fact]
    public async Task Weekly_WhenMlIsUnavailable_Returns503WithError()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("report-unavailable"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        await CreateMonitorAsync(client);

        UseFake(null);

        var response = await client.GetAsync("/api/reports/weekly?format=png");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.Equal(WeeklyReportService.UnavailableMessage, body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Weekly_WhenClientThrows_Returns503WithError()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("report-client-error"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        await CreateMonitorAsync(client);

        UseFake(null);
        _factory.MlClient.ThrowWith = new InvalidOperationException("ml exploded");

        var response = await client.GetAsync("/api/reports/weekly");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.Equal(WeeklyReportService.UnavailableMessage, body.GetProperty("error").GetString());

        _factory.MlClient.ThrowWith = null;
    }

    [Fact]
    public async Task Weekly_WhenClientReturnsEmptyBody_Returns503WithError()
    {
        var (token, _) = await ApiTestHelpers.CreateUserAsync(
            _factory.CreateClient(), ApiTestHelpers.UniqueEmail("report-empty-body"));
        using var client = ApiTestHelpers.CreateAuthedClient(_factory, token);
        UseFake(new MlReportFile([], "application/pdf"));

        var response = await client.GetAsync("/api/reports/weekly");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.Equal(WeeklyReportService.UnavailableMessage, body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Weekly_RequiresAuthentication()
    {
        using var anonymous = _factory.CreateClient();

        var response = await anonymous.GetAsync("/api/reports/weekly");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
