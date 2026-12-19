using Microsoft.EntityFrameworkCore;
using System.Text;
using PulseGuard.Contracts;
using PulseGuard.Data;
using PulseGuard.Data.Entities;
using PulseGuard.DataStructures;
using PulseGuard.Monitoring;
using Monitor = PulseGuard.Data.Entities.Monitor;

namespace PulseGuard.Services;

public enum MonitorResultStatus
{
    Ok,
    BadRequest,
    NotFound
}

public record MonitorResult(MonitorResultStatus Status, MonitorResponse? Monitor = null, string? Error = null)
{
    public static MonitorResult Success(MonitorResponse monitor) => new(MonitorResultStatus.Ok, Monitor: monitor);

    public static MonitorResult BadRequest(string error) => new(MonitorResultStatus.BadRequest, Error: error);

    public static MonitorResult NotFound() => new(MonitorResultStatus.NotFound);
}

public class MonitorService(PulseGuardDbContext db, MonitoringEngine monitoringEngine, DomainTrie domainTrie)
{
    public const int MinIntervalSeconds = 30;
    public const int MaxIntervalSeconds = 86400;
    public const int MaxNameLength = 120;
    public const int MaxUrlLength = 2048;

    // Plan limits (Task 9): Free allows at most 5 monitors with a minimum interval of 300s;
    // Pro allows at most 50 monitors with a minimum interval of 30s.
    public const int FreeMaxMonitors = 5;
    public const int FreeMinIntervalSeconds = 300;
    public const int ProMaxMonitors = 50;
    public const int ProMinIntervalSeconds = 30;

    /// <summary>Returns the (maxMonitors, minIntervalSeconds) allowed for the plan.</summary>
    public static (int MaxMonitors, int MinIntervalSeconds) PlanLimits(UserPlan plan) =>
        plan switch
        {
            UserPlan.Pro => (ProMaxMonitors, ProMinIntervalSeconds),
            _ => (FreeMaxMonitors, FreeMinIntervalSeconds)
        };

    /// <summary>Returns every monitor owned by the user, newest first.</summary>
    public async Task<IReadOnlyList<MonitorResponse>> ListAsync(Guid userId, CancellationToken ct = default)
    {
        // Ordered client-side: a user has at most 50 monitors (Pro limit), and SQLite (test provider)
        // does not support ORDER BY on DateTimeOffset.
        var monitors = await db.Monitors
            .AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => new MonitorResponse(
                m.Id, m.Name, m.Url, m.IntervalSeconds, m.Status, m.IsPublic, m.CreatedAt, m.Slug))
            .ToListAsync(ct);

        return monitors.OrderByDescending(m => m.CreatedAt).ToList();
    }

    /// <summary>Returns one monitor only if it belongs to the user; otherwise null.</summary>
    public async Task<MonitorResponse?> GetAsync(Guid userId, Guid monitorId, CancellationToken ct = default)
    {
        return await db.Monitors
            .AsNoTracking()
            .Where(m => m.Id == monitorId && m.UserId == userId)
            .Select(m => new MonitorResponse(
                m.Id, m.Name, m.Url, m.IntervalSeconds, m.Status, m.IsPublic, m.CreatedAt, m.Slug))
            .SingleOrDefaultAsync(ct);
    }

    /// <summary>
    /// Searches the DomainTrie by prefix (Task 6) and returns only the monitors of the given
    /// user (search results are user-scoped).
    /// </summary>
    public async Task<IReadOnlyList<MonitorResponse>> SearchAsync(Guid userId, string prefix, CancellationToken ct = default)
    {
        var ids = domainTrie.Search(prefix.Trim(), 20).ToHashSet();
        var monitors = await db.Monitors
            .AsNoTracking()
            .Where(m => m.UserId == userId && ids.Contains(m.Id))
            .Select(m => new MonitorResponse(
                m.Id, m.Name, m.Url, m.IntervalSeconds, m.Status, m.IsPublic, m.CreatedAt, m.Slug))
            .ToListAsync(ct);

        return monitors.ToList();
    }

    /// <summary>Returns every public monitor with the given status page slug.</summary>
    public async Task<IReadOnlyList<MonitorResponse>> GetPublicBySlugAsync(string slug, CancellationToken ct = default)
    {
        var monitors = await db.Monitors
            .AsNoTracking()
            .Where(m => m.IsPublic && m.Slug == slug)
            .Select(m => new MonitorResponse(
                m.Id, m.Name, m.Url, m.IntervalSeconds, m.Status, m.IsPublic, m.CreatedAt, m.Slug))
            .ToListAsync(ct);

        return monitors.ToList();
    }

    public async Task<MonitorResult> CreateAsync(Guid userId, MonitorRequest request, CancellationToken ct = default)
    {
        var error = Validate(request);
        if (error is not null)
        {
            return MonitorResult.BadRequest(error);
        }

        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return MonitorResult.BadRequest("User account no longer exists.");
        }

        var (maxMonitors, minIntervalSeconds) = PlanLimits(user.Plan);
        if (request.IntervalSeconds < minIntervalSeconds)
        {
            return MonitorResult.BadRequest($"IntervalSeconds must be at least {minIntervalSeconds} for the {user.Plan} plan.");
        }

        var count = await db.Monitors.CountAsync(m => m.UserId == userId, ct);
        if (count >= maxMonitors)
        {
            return MonitorResult.BadRequest($"This plan allows at most {maxMonitors} monitors.");
        }

        var slug = ResolveSlug(request);

        var slugTaken = await db.Monitors.AnyAsync(m => m.Slug == slug, ct);
        if (slugTaken)
        {
            return MonitorResult.BadRequest($"A monitor with slug '{slug}' already exists.");
        }

        var monitor = new Monitor
        {
            UserId = userId,
            Name = request.Name.Trim(),
            Url = request.Url.Trim(),
            IntervalSeconds = request.IntervalSeconds,
            Status = MonitorStatus.Pending,
            IsPublic = request.IsPublic,
            Slug = slug,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.Monitors.Add(monitor);
        await db.SaveChangesAsync(ct);
        domainTrie.Insert(monitor.Id, monitor.Name, ExtractDomain(monitor.Url));
        monitoringEngine.NotifyMonitorCreated(monitor);

        return MonitorResult.Success(ToResponse(monitor));
    }

    public async Task<MonitorResult> UpdateAsync(Guid userId, Guid monitorId, MonitorRequest request, CancellationToken ct = default)
    {
        var monitor = await db.Monitors.SingleOrDefaultAsync(m => m.Id == monitorId && m.UserId == userId, ct);
        if (monitor is null)
        {
            return MonitorResult.NotFound();
        }

        var error = Validate(request);
        if (error is not null)
        {
            return MonitorResult.BadRequest(error);
        }

        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return MonitorResult.BadRequest("User account no longer exists.");
        }

        var (_, minIntervalSeconds) = PlanLimits(user.Plan);
        if (request.IntervalSeconds < minIntervalSeconds)
        {
            return MonitorResult.BadRequest($"IntervalSeconds must be at least {minIntervalSeconds} for the {user.Plan} plan.");
        }

        monitor.Name = request.Name.Trim();
        monitor.Url = request.Url.Trim();
        monitor.IntervalSeconds = request.IntervalSeconds;
        monitor.IsPublic = request.IsPublic;

        var newSlug = ResolveSlug(request);
        monitor.Slug = newSlug;

        var slugTaken = await db.Monitors
            .Where(m => m.Id != monitor.Id)
            .AnyAsync(m => m.Slug == newSlug, ct);
        if (slugTaken)
        {
            return MonitorResult.BadRequest($"A monitor with slug '{newSlug}' already exists.");
        }

        await db.SaveChangesAsync(ct);
        domainTrie.Remove(monitor.Id);
        domainTrie.Insert(monitor.Id, monitor.Name, ExtractDomain(monitor.Url));
        monitoringEngine.NotifyMonitorUpdated(monitor);

        return MonitorResult.Success(ToResponse(monitor));
    }

    /// <summary>Deletes a monitor (cascades its logs and incidents). Returns false if not found for this user.</summary>
    public async Task<bool> DeleteAsync(Guid userId, Guid monitorId, CancellationToken ct = default)
    {
        var monitor = await db.Monitors.SingleOrDefaultAsync(m => m.Id == monitorId && m.UserId == userId, ct);
        if (monitor is null)
        {
            return false;
        }

        db.Monitors.Remove(monitor);
        await db.SaveChangesAsync(ct);
        domainTrie.Remove(monitor.Id);
        monitoringEngine.NotifyMonitorDeleted(monitorId);
        return true;
    }

    public static string? Validate(MonitorRequest request)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length == 0 || name.Length > MaxNameLength)
        {
            return $"Name must be between 1 and {MaxNameLength} characters.";
        }

        var url = request.Url?.Trim() ?? string.Empty;
        if (url.Length == 0 || url.Length > MaxUrlLength)
        {
            return $"Url is required and must be at most {MaxUrlLength} characters.";
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host))
        {
            return "Url must be a valid http:// or https:// address.";
        }

        if (request.IntervalSeconds < MinIntervalSeconds || request.IntervalSeconds > MaxIntervalSeconds)
        {
            return $"IntervalSeconds must be between {MinIntervalSeconds} and {MaxIntervalSeconds}.";
        }

        if (!string.IsNullOrWhiteSpace(request.Slug)
            && !IsValidSlug(request.Slug.Trim().ToLowerInvariant()))
        {
            return "Slug must be 1-128 lowercase letters, numbers or single hyphens.";
        }

        return null;
    }

    private static MonitorResponse ToResponse(Monitor monitor) => new(
        monitor.Id, monitor.Name, monitor.Url, monitor.IntervalSeconds,
        monitor.Status, monitor.IsPublic, monitor.CreatedAt, monitor.Slug);

    private static string ResolveSlug(MonitorRequest request) =>
        string.IsNullOrWhiteSpace(request.Slug)
            ? GenerateSlug(request.Name.Trim())
            : request.Slug.Trim().ToLowerInvariant();

    /// <summary>URL-safe slug: lowercase a-z, 0-9 and single hyphens (no leading/trailing hyphen).</summary>
    private static string GenerateSlug(string name)
    {
        var builder = new StringBuilder(128);
        var lastWasHyphen = true;

        foreach (var raw in name.Trim().ToLowerInvariant())
        {
            if (builder.Length == 128)
            {
                break;
            }

            if (raw is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                builder.Append(raw);
                lastWasHyphen = false;
            }
            else if (!lastWasHyphen)
            {
                builder.Append('-');
                lastWasHyphen = true;
            }
        }

        while (builder.Length > 0 && builder[^1] == '-')
        {
            builder.Length--;
        }

        return builder.Length == 0
            ? $"monitor-{Guid.NewGuid():N}"[..16]
            : builder.ToString();
    }

    private static bool IsValidSlug(string slug)
    {
        if (slug.Length is 0 or > 128 || slug[0] == '-' || slug[^1] == '-')
        {
            return false;
        }

        var previousWasHyphen = false;
        foreach (var c in slug)
        {
            if (c == '-')
            {
                if (previousWasHyphen)
                {
                    return false;
                }

                previousWasHyphen = true;
            }
            else if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                previousWasHyphen = false;
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    private static string? ExtractDomain(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (Uri.TryCreate(url, UriKind.Absolute, out var u))
            return u.Host;
        return null;
    }
}
