namespace Coffeehouse.Services;

/// <summary>
/// Abstraction over secure token and user-claim storage in the MAUI client.
/// </summary>
public interface ITokenStore
{
    /// <summary>Retrieves the active JWT if present and unexpired.</summary>
    Task<string?> GetTokenAsync();

    /// <summary>Persists a newly issued JWT along with expiration and identity metadata.</summary>
    Task SaveTokenAsync(string token, int expiresInSeconds, string? username = null, string? role = null);

    /// <summary>Gets the stored username for the current session.</summary>
    Task<string?> GetUsernameAsync();

    /// <summary>Gets the stored authorization role for the current session.</summary>
    Task<string?> GetRoleAsync();

    /// <summary>Removes all persisted session tokens and identity claims.</summary>
    Task ClearTokenAsync();

    /// <summary>Indicates whether a non-expired token is currently stored.</summary>
    Task<bool> HasValidTokenAsync();
}
