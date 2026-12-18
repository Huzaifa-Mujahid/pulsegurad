using PulseGuard.Data.Entities;

namespace PulseGuard.Contracts;

public record UserResponse(Guid Id, string Email, UserPlan Plan, DateTimeOffset CreatedAt);
