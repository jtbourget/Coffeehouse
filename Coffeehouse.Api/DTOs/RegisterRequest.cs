using System.ComponentModel.DataAnnotations;

namespace Coffeehouse.Api.DTOs;

/// <summary>
/// Request payload for self-registering a Voter or Candidate account.
/// </summary>
public class RegisterRequest
{
    /// <summary>
    /// Desired unique username (3-50 characters).
    /// </summary>
    [Required(ErrorMessage = "Username is required.")]
    [MinLength(3, ErrorMessage = "Username must be at least 3 characters.")]
    [MaxLength(50, ErrorMessage = "Username cannot exceed 50 characters.")]
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// Account password (minimum 6 characters).
    /// </summary>
    [Required(ErrorMessage = "Password is required.")]
    [MinLength(6, ErrorMessage = "Password must be at least 6 characters.")]
    [MaxLength(100)]
    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// Self-selected role (<c>Voter</c> or <c>Candidate</c>; elevated roles are rejected).
    /// </summary>
    [Required]
    public string Role { get; set; } = "Voter";
}
