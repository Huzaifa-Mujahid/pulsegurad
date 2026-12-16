using Microsoft.EntityFrameworkCore;
using PulseGuard.Contracts;
using PulseGuard.Data;
using PulseGuard.Data.Entities;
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

public class MonitorService(PulseGuardDbContext db, MonitoringEngine monitoringEngine)
{
    public const int MinIntervalSeconds = 30;
    public const int MaxIntervalSeconds = 86400;
    public const int MaxNameLength = 120;
    public const int MaxUrlLength = 2048;

    /// <summary>Returns every monitor owned by the user, newest first.</summary>
    public async Task<IReadOnlyList<MonitorResponse>> ListAsync(Guid userId, CancellationToken ct = default)
    {
        // Ordered client-side: a user has at most 50 monitors (Pro limit), and SQLite (test provider)
        // does not support ORDER BY on DateTimeOffset.
        var monitors = await db.Monitors
            .AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => new MonitorResponse(
                m.Id, m.Name, m.Url, m.IntervalSeconds, m.Status, m.IsPublic, m.CreatedAt))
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
                m.Id, m.Name, m.Url, m.IntervalSeconds, m.Status, m.IsPublic, m.CreatedAt))
            .SingleOrDefaultAsync(ct);
    }

    public async Task<MonitorResult> CreateAsync(Guid userId, MonitorRequest request, CancellationToken ct = default)
    {
        var error = Validate(request);
        if (error is not null)
        {
            return MonitorResult.BadRequest(error);
        }

        var userExists = await db.Users.AnyAsync(u => u.Id == userId, ct);
        if (!userExists)
        {
            return MonitorResult.BadRequest("User account no longer exists.");
        }

        var monitor = new Monitor
        {
            UserId = userId,
            Name = request.Name.Trim(),
            Url = request.Url.Trim(),
            IntervalSeconds = request.IntervalSeconds,
            Status = MonitorStatus.Pending,
            IsPublic = request.IsPublic,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.Monitors.Add(monitor);
        await db.SaveChangesAsync(ct);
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

        monitor.Name = request.Name.Trim();
        monitor.Url = request.Url.Trim();
        monitor.IntervalSeconds = request.IntervalSeconds;
        monitor.IsPublic = request.IsPublic;
        await db.SaveChangesAsync(ct);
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

        return null;
    }

    private static MonitorResponse ToResponse(Monitor monitor) =>
        new(monitor.Id, monitor.Name, monitor.Url, monitor.IntervalSeconds, monitor.Status, monitor.IsPublic, monitor.CreatedAt);
}
