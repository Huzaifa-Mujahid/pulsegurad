namespace PulseGuard.Data.Entities;

public enum UserPlan
{
    Free,
    Pro
}

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Email { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    public UserPlan Plan { get; set; } = UserPlan.Free;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<Monitor> Monitors { get; set; } = [];

    public AlertSettings? AlertSettings { get; set; }
}
