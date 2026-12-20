using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PulseGuard.Contracts;
using PulseGuard.Services;

namespace PulseGuard.Controllers;

/// <summary>
/// Read-only dashboard and monitor-detail endpoints. All data is scoped to the logged-in user.
/// </summary>
[ApiController]
[Authorize]
[Route("api/monitors")]
public class MonitorInsightsController(
    MonitorInsightsService insightsService) : ControllerBase
{
    /// <summary>Dashboard rollup: status counts, uptime, average latency and per-monitor 24h bars.</summary>
    [HttpGet("overview")]
    [ProducesResponseType(typeof(MonitorOverviewResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Overview(
        [FromQuery] int hours = MonitorInsightsService.DefaultHours,
        [FromQuery] int buckets = MonitorInsightsService.DefaultBuckets,
        CancellationToken ct = default)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized(new { error = "Unauthorized." });
        }

        var error = ValidateWindow(hours, buckets);
        if (error is not null)
        {
            return BadRequest(new { error });
        }

        var overview = await insightsService.GetOverviewAsync(userId.Value, hours, buckets, ct);
        return Ok(overview);
    }

    /// <summary>
    /// Monitor detail in one round trip: stats, chart series, recent check logs and incidents.
    /// Returns 404 for monitors owned by another user.
    /// </summary>
    [HttpGet("{id:guid}/detail")]
    [ProducesResponseType(typeof(MonitorDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Detail(
        Guid id,
        [FromQuery] int hours = MonitorInsightsService.DefaultHours,
        [FromQuery] int buckets = MonitorInsightsService.DefaultBuckets,
        [FromQuery] int logLimit = MonitorInsightsService.DefaultLogLimit,
        [FromQuery] int incidentLimit = MonitorInsightsService.DefaultIncidentLimit,
        CancellationToken ct = default)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized(new { error = "Unauthorized." });
        }

        var error = ValidateWindow(hours, buckets)
            ?? ValidateLimit(logLimit, MonitorInsightsService.MaxLogLimit, "logLimit")
            ?? ValidateLimit(incidentLimit, MonitorInsightsService.MaxIncidentLimit, "incidentLimit");
        if (error is not null)
        {
            return BadRequest(new { error });
        }

        var detail = await insightsService.GetDetailAsync(
            userId.Value, id, hours, buckets, logLimit, incidentLimit, ct);

        return detail is null ? NotFound(new { error = "Monitor not found." }) : Ok(detail);
    }

    private static string? ValidateWindow(int hours, int buckets)
    {
        if (hours < 1 || hours > MonitorInsightsService.MaxHours)
        {
            return $"hours must be between 1 and {MonitorInsightsService.MaxHours}.";
        }

        if (buckets < 1 || buckets > MonitorInsightsService.MaxBuckets)
        {
            return $"buckets must be between 1 and {MonitorInsightsService.MaxBuckets}.";
        }

        return null;
    }

    private static string? ValidateLimit(int limit, int max, string name) =>
        limit < 1 || limit > max ? $"{name} must be between 1 and {max}." : null;
}
