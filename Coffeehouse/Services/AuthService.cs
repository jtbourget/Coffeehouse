using System.Net;
using System.Text;
using System.Text.Json;
using Coffeehouse.Models;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.Services;

/// <summary>
/// HTTP client wrapper for authentication (<c>/api/auth/login</c>, <c>/api/auth/register</c>) and session role queries.
/// </summary>
public class AuthService : IAuthService
{
    private readonly HttpClient _httpClient;
    private readonly ITokenStore _tokenStore;
    private readonly ILogger<AuthService> _logger;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Initializes a new instance of <see cref="AuthService"/>.
    /// </summary>
    public AuthService(HttpClient httpClient, ITokenStore tokenStore, ILogger<AuthService> logger)
    {
        _httpClient = httpClient;
        _tokenStore = tokenStore;
        _logger = logger;
    }

    public async Task<AuthResult> LoginAsync(string username, string password)
    {
        return await AuthenticateAsync("api/auth/login", new { username, password }, username, "login");
    }

    public async Task<AuthResult> RegisterAsync(string username, string password, string role)
    {
        return await AuthenticateAsync("api/auth/register", new { username, password, role }, username, "registration");
    }

    private async Task<AuthResult> AuthenticateAsync(string endpoint, object payload, string username, string operation)
    {
        _logger.LogInformation("Attempting {Operation} for user: {Username}", operation, username);

        try
        {
            var json = JsonSerializer.Serialize(payload, _jsonOptions);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await _httpClient.PostAsync(endpoint, content);

            if (response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync();
                var loginResponse = JsonSerializer.Deserialize<LoginResponseDto>(body, _jsonOptions);

                if (loginResponse != null && !string.IsNullOrEmpty(loginResponse.AccessToken))
                {
                    var resolvedUsername = string.IsNullOrWhiteSpace(loginResponse.Username) ? username : loginResponse.Username;
                    var resolvedRole = string.IsNullOrWhiteSpace(loginResponse.Role) ? "Candidate" : loginResponse.Role;
                    await _tokenStore.SaveTokenAsync(loginResponse.AccessToken, loginResponse.ExpiresIn, resolvedUsername, resolvedRole);
                    _logger.LogInformation("{Operation} successful for user: {Username} (role: {Role})", operation, resolvedUsername, resolvedRole);
                    return AuthResult.Success();
                }

                return AuthResult.Failed("Invalid response from server.");
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                _logger.LogWarning("Login failed: wrong credentials for user: {Username}", username);
                return AuthResult.Failed("Wrong user name or password.");
            }

            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                var body = await response.Content.ReadAsStringAsync();
                try
                {
                    var problem = JsonSerializer.Deserialize<ProblemDetailsDto>(body, _jsonOptions);
                    if (!string.IsNullOrWhiteSpace(problem?.Detail))
                    {
                        return AuthResult.Failed(problem.Detail);
                    }
                    if (problem?.Errors != null && problem.Errors.Count > 0)
                    {
                        return AuthResult.Failed(string.Join(" ", problem.Errors.SelectMany(e => e.Value)));
                    }
                }
                catch
                {
                    // Fall through to generic status message
                }
            }

            if (response.StatusCode == (HttpStatusCode)429)
            {
                _logger.LogWarning("Auth rate limited for user: {Username}", username);
                return AuthResult.Failed("Too many attempts. Wait a minute and try again.");
            }

            return AuthResult.Failed($"Request failed (status {(int)response.StatusCode}).");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Network failure reaching auth API.");
            return AuthResult.Failed("Can't reach the API. Is it running?");
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogError(ex, "Timeout reaching auth API.");
            return AuthResult.Failed("Can't reach the API. Is it running?");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error during {Operation}.", operation);
            return AuthResult.Failed("An unexpected error occurred. Please try again.");
        }
    }

    public async Task LogoutAsync()
    {
        _logger.LogInformation("Logging out user.");
        await _tokenStore.ClearTokenAsync();
    }

    public async Task<bool> IsLoggedInAsync()
    {
        return await _tokenStore.HasValidTokenAsync();
    }

    public async Task<string?> GetUsernameAsync()
    {
        return await _tokenStore.GetUsernameAsync();
    }

    public async Task<string?> GetRoleAsync()
    {
        return await _tokenStore.GetRoleAsync();
    }

    public async Task<bool> IsReviewerAsync()
    {
        var role = await GetRoleAsync();
        return string.Equals(role, "Reviewer", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<bool> IsCandidateOrReviewerAsync()
    {
        var role = await GetRoleAsync();
        return string.Equals(role, "Candidate", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Reviewer", StringComparison.OrdinalIgnoreCase);
    }
}
