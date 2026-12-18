using System.ComponentModel.DataAnnotations;
using PulseGuard.Data.Entities;

namespace PulseGuard.Contracts;

/// <summary>Body for creating (POST) and replacing (PUT) a monitor.</summary>
public class MonitorRequest
{
    [Required(ErrorMessage = "Name is required.")]
    [StringLength(120, MinimumLength = 1, ErrorMessage = "Name must be between 1 and 120 characters.")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Url is required.")]
    [StringLength(2048, ErrorMessage = "Url is too long.")]
    public string Url { get; set; } = string.Empty;

    [Range(30, 86400, ErrorMessage = "IntervalSeconds must be between 30 and 86400.")]
    public int IntervalSeconds { get; set; } = 300;

    public bool IsPublic { get; set; }

    /// <summary>
    /// Optional public status page slug. When omitted (or blank) it is generated from the
    /// monitor name. Must be at most 128 characters.
    /// </summary>
    [StringLength(128, MinimumLength = 1, ErrorMessage = "Slug must be between 1 and 128 characters.")]
    public string? Slug { get; set; }
}

public record MonitorResponse(
    Guid Id,
    string Name,
    string Url,
    int IntervalSeconds,
    MonitorStatus Status,
    bool IsPublic,
    DateTimeOffset CreatedAt,
    string? Slug);
