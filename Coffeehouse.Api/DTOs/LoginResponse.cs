namespace Coffeehouse.Api.DTOs;

/// <summary>
/// Authentication response containing the issued JWT bearer token and account identity metadata.
/// </summary>
public class LoginResponse
{
    /// <summary>
    /// Signed JWT access token string.
    /// </summary>
    public required string AccessToken { get; set; }

    /// <summary>
    /// Token scheme (always <c>Bearer</c>).
    /// </summary>
    public required string TokenType { get; set; }

    /// <summary>
    /// Token expiration lifetime in seconds.
    /// </summary>
    public required int ExpiresIn { get; set; }

    /// <summary>
    /// Authenticated account username.
    /// </summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// Effective authorization role (<c>Voter</c>, <c>Candidate</c>, or <c>Reviewer</c>).
    /// </summary>
    public string Role { get; set; } = "Candidate";
}
