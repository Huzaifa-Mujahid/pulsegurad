using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PulseGuard.Contracts;
using PulseGuard.Data;
using PulseGuard.Data.Entities;

namespace PulseGuard.Services;

public enum AuthResultStatus
{
    Ok,
    BadRequest,
    Conflict,
    Unauthorized
}

public record AuthResult(AuthResultStatus Status, AuthResponse? Response = null, string? Error = null)
{
    public static AuthResult Success(AuthResponse response) => new(AuthResultStatus.Ok, Response: response);

    public static AuthResult BadRequest(string error) => new(AuthResultStatus.BadRequest, Error: error);

    public static AuthResult Conflict(string error) => new(AuthResultStatus.Conflict, Error: error);

    public static AuthResult Unauthorized(string error) => new(AuthResultStatus.Unauthorized, Error: error);
}

public class AuthService(
    PulseGuardDbContext db,
    IPasswordHasher<User> passwordHasher,
    JwtTokenService tokenService)
{
    public async Task<AuthResult> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        var email = NormalizeEmail(request.Email);
        if (!IsValidEmail(email))
        {
            return AuthResult.BadRequest("Enter a valid email address.");
        }

        if (string.IsNullOrEmpty(request.Password) || request.Password.Length < 8 || request.Password.Length > 128)
        {
            return AuthResult.BadRequest("Password must be between 8 and 128 characters.");
        }

        if (await db.Users.AnyAsync(u => u.Email == email, ct))
        {
            return AuthResult.Conflict("An account with this email already exists.");
        }

        var user = new User
        {
            Email = email,
            Plan = UserPlan.Free,
            CreatedAt = DateTimeOffset.UtcNow
        };
        user.PasswordHash = passwordHasher.HashPassword(user, request.Password);

        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Unique index on Email catches a concurrent registration race.
            return AuthResult.Conflict("An account with this email already exists.");
        }

        return AuthResult.Success(BuildAuthResponse(user));
    }

    public async Task<AuthResult> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var email = NormalizeEmail(request.Email);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email, ct);
        if (user is null)
        {
            return AuthResult.Unauthorized("Invalid email or password.");
        }

        var verification = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password ?? string.Empty);
        if (verification == PasswordVerificationResult.Failed)
        {
            return AuthResult.Unauthorized("Invalid email or password.");
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, request.Password!);
            await db.SaveChangesAsync(ct);
        }

        return AuthResult.Success(BuildAuthResponse(user));
    }

    public async Task<UserResponse?> GetUserAsync(Guid userId, CancellationToken ct = default)
    {
        return await db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserResponse(u.Id, u.Email, u.Plan, u.CreatedAt))
            .SingleOrDefaultAsync(ct);
    }

    private AuthResponse BuildAuthResponse(User user)
    {
        var token = tokenService.Issue(user);
        var userResponse = new UserResponse(user.Id, user.Email, user.Plan, user.CreatedAt);
        return new AuthResponse(token.Token, token.ExpiresAt, userResponse);
    }

    private static string NormalizeEmail(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    private static bool IsValidEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > 320)
        {
            return false;
        }

        return System.Net.Mail.MailAddress.TryCreate(email, out var address)
            && string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase);
    }
}
