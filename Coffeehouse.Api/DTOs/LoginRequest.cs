namespace Coffeehouse.Api.DTOs;

/// <summary>
/// Request payload for authenticating an existing user account.
/// </summary>
public class LoginRequest
{
    /// <summary>
    /// Account username.
    /// </summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// Plaintext password verified against the stored Identity password hash.
    /// </summary>
    public string Password { get; set; } = string.Empty;
}
