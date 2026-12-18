using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PulseGuard.Contracts;
using PulseGuard.Services;

namespace PulseGuard.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(UserService userService) : ControllerBase
{
    /// <summary>
    /// Returns the profile of the Supabase-authenticated user. Registration and login happen in
    /// Supabase Auth on the frontend; the backend validates the Supabase access token and creates
    /// the local profile row on first use.
    /// </summary>
    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(UserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized(new { error = "Unauthorized." });
        }

        var user = await userService.GetUserAsync(userId.Value, ct);
        return user is null ? Unauthorized(new { error = "Unauthorized." }) : Ok(user);
    }
}
