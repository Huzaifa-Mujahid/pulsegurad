using Microsoft.EntityFrameworkCore;
using PulseGuard.Contracts;
using PulseGuard.Data;
using PulseGuard.Data.Entities;

namespace PulseGuard.Services;

/// <summary>
/// Keeps the local <c>Users</c> row in sync with Supabase Auth. Users are provisioned on their
/// first authenticated request (Free plan); passwords live only in Supabase Auth.
/// </summary>
public class UserService(PulseGuardDbContext db, ILogger<UserService> logger)
{
    public async Task<UserResponse?> GetUserAsync(Guid userId, CancellationToken ct = default)
    {
        return await db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserResponse(u.Id, u.Email, u.Plan, u.CreatedAt))
            .SingleOrDefaultAsync(ct);
    }

    /// <summary>
    /// Ensures a local profile row exists for the Supabase Auth user id (<c>sub</c> claim).
    /// Returns false only when the row cannot be created (e.g. concurrent insert failure).
    /// </summary>
    public async Task<bool> EnsureUserAsync(Guid userId, string email, CancellationToken ct = default)
    {
        var normalizedEmail = NormalizeEmail(email);
        if (string.IsNullOrWhiteSpace(normalizedEmail) || normalizedEmail.Length > 320)
        {
            return false;
        }

        var existing = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (existing is not null)
        {
            if (!string.Equals(existing.Email, normalizedEmail, StringComparison.Ordinal))
            {
                existing.Email = normalizedEmail;
                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex)
                {
                    logger.LogWarning(ex, "Could not update email for user {UserId}.", userId);
                }
            }

            return true;
        }

        db.Users.Add(new User
        {
            Id = userId,
            Email = normalizedEmail,
            Plan = UserPlan.Free,
            CreatedAt = DateTimeOffset.UtcNow
        });

        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex)
        {
            // A concurrent first request may have inserted the same Supabase user id.
            db.ChangeTracker.Clear();
            if (await db.Users.AnyAsync(u => u.Id == userId, ct))
            {
                return true;
            }

            logger.LogError(ex, "Could not provision local profile for Supabase user {UserId}.", userId);
            return false;
        }
    }

    private static string NormalizeEmail(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();
}
