using Coffeehouse.Models;

namespace Coffeehouse.Services;

/// <summary>
/// Defines authentication, self-registration, session state, and role-inspection operations for the MAUI client.
/// </summary>
public interface IAuthService
{
    /// <summary>Authenticates an existing account and stores the returned JWT.</summary>
    Task<AuthResult> LoginAsync(string username, string password);

    /// <summary>Registers a new Voter or Candidate account and persists the returned session token.</summary>
    Task<AuthResult> RegisterAsync(string username, string password, string role);

    /// <summary>Clears stored authentication tokens and resets session state.</summary>
    Task LogoutAsync();

    /// <summary>Returns <c>true</c> if a valid non-expired JWT is present.</summary>
    Task<bool> IsLoggedInAsync();

    /// <summary>Returns the signed-in username, or <c>null</c> if unauthenticated.</summary>
    Task<string?> GetUsernameAsync();

    /// <summary>Returns the signed-in role (<c>Voter</c>, <c>Candidate</c>, or <c>Reviewer</c>), or <c>null</c>.</summary>
    Task<string?> GetRoleAsync();

    /// <summary>Returns <c>true</c> when the current user has the <c>Reviewer</c> role.</summary>
    Task<bool> IsReviewerAsync();

    /// <summary>Returns <c>true</c> when the current user has the <c>Candidate</c> or <c>Reviewer</c> role.</summary>
    Task<bool> IsCandidateOrReviewerAsync();
}
