using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PulseGuard.Contracts;
using PulseGuard.Services;

namespace PulseGuard.Controllers;

[ApiController]
[Authorize]
[Route("api/monitors")]
public class MonitorsController(MonitorService monitorService) : ControllerBase
{
    /// <summary>Searches monitors by prefix (Task 6). Returns only the authenticated user's monitors.</summary>
    [HttpGet("search")]
    [ProducesResponseType(typeof(IReadOnlyList<MonitorResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Search(string? q, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null) return Unauthorized(new { error = "Unauthorized." });

        var monitors = await monitorService.SearchAsync(userId.Value, q ?? string.Empty, ct);
        return Ok(monitors);
    }
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<MonitorResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized(new { error = "Unauthorized." });
        }

        var monitors = await monitorService.ListAsync(userId.Value, ct);
        return Ok(monitors);
    }

    /// <summary>Returns a single monitor owned by the logged-in user.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(MonitorResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized(new { error = "Unauthorized." });
        }

        var monitor = await monitorService.GetAsync(userId.Value, id, ct);
        return monitor is null ? NotFound(new { error = "Monitor not found." }) : Ok(monitor);
    }

    /// <summary>Creates a monitor for the logged-in user.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(MonitorResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create([FromBody] MonitorRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized(new { error = "Unauthorized." });
        }

        var result = await monitorService.CreateAsync(userId.Value, request, ct);
        return result.Status switch
        {
            MonitorResultStatus.Ok => CreatedAtAction(nameof(GetById), new { id = result.Monitor!.Id }, result.Monitor),
            _ => BadRequest(new { error = result.Error })
        };
    }

    /// <summary>Replaces a monitor owned by the logged-in user.</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(MonitorResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update(Guid id, [FromBody] MonitorRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized(new { error = "Unauthorized." });
        }

        var result = await monitorService.UpdateAsync(userId.Value, id, request, ct);
        return result.Status switch
        {
            MonitorResultStatus.Ok => Ok(result.Monitor),
            MonitorResultStatus.NotFound => NotFound(new { error = "Monitor not found." }),
            _ => BadRequest(new { error = result.Error })
        };
    }

    /// <summary>Deletes a monitor owned by the logged-in user.</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized(new { error = "Unauthorized." });
        }

        var deleted = await monitorService.DeleteAsync(userId.Value, id, ct);
        return deleted ? NoContent() : NotFound(new { error = "Monitor not found." });
    }
}
