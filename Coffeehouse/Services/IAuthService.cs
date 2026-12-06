using Coffeehouse.Models;

namespace Coffeehouse.Services;

public interface IAuthService
{
    Task<AuthResult> LoginAsync(string username, string password);
    Task<AuthResult> RegisterAsync(string username, string password, string role);
    Task LogoutAsync();
    Task<bool> IsLoggedInAsync();
    Task<string?> GetUsernameAsync();
    Task<string?> GetRoleAsync();
    Task<bool> IsReviewerAsync();
    Task<bool> IsCandidateOrReviewerAsync();
}
