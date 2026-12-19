using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PulseGuard.Contracts;
using PulseGuard.Services;

namespace PulseGuard.Controllers;

/// <summary>
/// Public status page data (Task 6). Unauthenticated on purpose; only monitors marked public are
/// exposed and every other slug returns 404 so private monitors cannot be probed.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/status")]
public class StatusController(MonitorInsightsService insightsService) : ControllerBase
{
    [HttpGet("{slug}")]
    [ProducesResponseType(typeof(PublicStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetBySlug(string slug, CancellationToken ct)
    {
        var status = await insightsService.GetPublicStatusAsync(slug, ct);
        return status is null
            ? NotFound(new { error = "Status page not found." })
            : Ok(status);
    }
}
