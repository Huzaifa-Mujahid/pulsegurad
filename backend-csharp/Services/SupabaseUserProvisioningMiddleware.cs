using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;

namespace PulseGuard.Services;

/// <summary>
/// After a Supabase access token has been validated, requires a usable user identity
/// (<c>sub</c> GUID, email, <c>role = authenticated</c>) and ensures the local <c>Users</c> row
/// exists before controllers run.
/// </summary>
public sealed class SupabaseUserProvisioningMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, UserService users)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var sub = context.User.FindFirstValue(JwtRegisteredClaimNames.Sub);
            var email = context.User.FindFirstValue(JwtRegisteredClaimNames.Email);
            var role = context.User.FindFirstValue("role");

            if (!Guid.TryParse(sub, out var userId)
                || string.IsNullOrWhiteSpace(email)
                || !string.Equals(role, "authenticated", StringComparison.Ordinal))
            {
                await WriteUnauthorizedAsync(context, "Invalid authentication token.");
                return;
            }

            if (!await users.EnsureUserAsync(userId, email, context.RequestAborted))
            {
                await WriteUnauthorizedAsync(context, "Unable to provision user account.");
                return;
            }
        }

        await next(context);
    }

    private static async Task WriteUnauthorizedAsync(HttpContext context, string message)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(JsonSerializer.Serialize(new { error = message }));
    }
}
