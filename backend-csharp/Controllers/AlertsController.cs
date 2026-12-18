using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PulseGuard.Contracts;
using PulseGuard.Services;

namespace PulseGuard.Controllers;

/// <summary>Alert settings and test delivery for the logged-in user.</summary>
[ApiController]
[Authorize]
[Route("api/alerts")]
public class AlertsController(
    AlertSettingsService settingsService,
    AlertDeliveryService deliveryService) : ControllerBase
{
    /// <summary>Returns the user's saved alert preferences and whether server SMTP is configured.</summary>
    [HttpGet("settings")]
    [ProducesResponseType(typeof(AlertSettingsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized(new { error = "Unauthorized." });
        }

        var settings = await settingsService.GetAsync(userId.Value, ct);
        return settings is null
            ? NotFound(new { error = "User not found." })
            : Ok(settings);
    }

    /// <summary>Replaces the user's alert preferences. Only official Discord/Slack webhook hosts are accepted.</summary>
    [HttpPut("settings")]
    [ProducesResponseType(typeof(AlertSettingsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateSettings(
        [FromBody] UpdateAlertSettingsRequest request,
        CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized(new { error = "Unauthorized." });
        }

        var result = await settingsService.UpdateAsync(userId.Value, request, ct);
        return result.Status switch
        {
            AlertSettingsStatus.Ok => Ok(result.Settings),
            AlertSettingsStatus.BadRequest => BadRequest(new { error = result.Error }),
            _ => NotFound(new { error = result.Error ?? "User not found." })
        };
    }

    /// <summary>
    /// Sends a test message to every enabled/configured channel and returns per-channel results.
    /// Returns 400 when no channel is configured.
    /// </summary>
    [HttpPost("test")]
    [ProducesResponseType(typeof(AlertTestResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SendTest(CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized(new { error = "Unauthorized." });
        }

        var outcome = await deliveryService.SendTestAsync(userId.Value, ct);
        return outcome.Status switch
        {
            AlertTestStatus.Ok => Ok(new AlertTestResponse(outcome.Results)),
            AlertTestStatus.NoChannels => BadRequest(new { error = outcome.Error }),
            _ => NotFound(new { error = outcome.Error ?? "User not found." })
        };
    }
}
