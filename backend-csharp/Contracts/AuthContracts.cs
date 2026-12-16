using System.ComponentModel.DataAnnotations;
using PulseGuard.Data.Entities;

namespace PulseGuard.Contracts;

public class RegisterRequest
{
    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [MaxLength(320, ErrorMessage = "Email is too long.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required.")]
    [StringLength(128, MinimumLength = 8, ErrorMessage = "Password must be between 8 and 128 characters.")]
    public string Password { get; set; } = string.Empty;
}

public class LoginRequest
{
    [Required(ErrorMessage = "Email is required.")]
    [MaxLength(320, ErrorMessage = "Email is too long.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required.")]
    [MaxLength(128, ErrorMessage = "Password is too long.")]
    public string Password { get; set; } = string.Empty;
}

public record UserResponse(Guid Id, string Email, UserPlan Plan, DateTimeOffset CreatedAt);

public record AuthResponse(string Token, DateTimeOffset ExpiresAt, UserResponse User);
