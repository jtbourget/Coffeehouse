namespace Coffeehouse.Services;

public interface ITokenStore
{
    Task<string?> GetTokenAsync();
    Task SaveTokenAsync(string token, int expiresInSeconds, string? username = null, string? role = null);
    Task<string?> GetUsernameAsync();
    Task<string?> GetRoleAsync();
    Task ClearTokenAsync();
    Task<bool> HasValidTokenAsync();
}
