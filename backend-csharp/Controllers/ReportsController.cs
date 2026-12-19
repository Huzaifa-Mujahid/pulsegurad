using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PulseGuard.Services;

namespace PulseGuard.Controllers;

/// <summary>
/// Authenticated weekly PDF/PNG reports (Task 8). Only the logged-in user's monitors are
/// included; rendering is delegated to the internal Python ML service.
/// </summary>
[ApiController]
[Authorize]
[Route("api/reports")]
public class ReportsController(WeeklyReportService reportService) : ControllerBase
{
    /// <summary>
    /// Downloads a weekly uptime and response-time report for the logged-in user's monitors.
    /// Trailing 7 UTC days including today. <paramref name="format"/> is <c>pdf</c> (default) or
    /// <c>png</c>.
    /// </summary>
    [HttpGet("weekly")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Weekly(
        [FromQuery] string? format = "pdf",
        CancellationToken ct = default)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized(new { error = "Unauthorized." });
        }

        var normalized = (format ?? "pdf").Trim().ToLowerInvariant();
        if (normalized is not ("pdf" or "png"))
        {
            return BadRequest(new { error = "format must be pdf or png." });
        }

        var report = await reportService.GetWeeklyReportAsync(userId.Value, normalized, ct);
        if (report is null)
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new { error = WeeklyReportService.UnavailableMessage });
        }

        var filename = $"pulseguard-weekly-report-{DateTimeOffset.UtcNow:yyyy-MM-dd}.{normalized}";
        return File(report.Content, report.ContentType, filename);
    }
}
