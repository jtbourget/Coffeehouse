namespace Coffeehouse.Api.Authentication;

/// <summary>
/// Represents an authenticated account stored by <see cref="DemoUserStore"/>.
/// </summary>
public class DemoUser
{
    /// <summary>
    /// Unique identifier for the user.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Unique login username.
    /// </summary>
    public required string Username { get; init; }

    /// <summary>
    /// ASP.NET Core Identity password hash.
    /// </summary>
    public required string PasswordHash { get; init; }

    /// <summary>
    /// Assigned authorization role (<c>Voter</c>, <c>Candidate</c>, or <c>Reviewer</c>).
    /// </summary>
    public string Role { get; init; } = "Candidate";
}
