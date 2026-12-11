using System.Net.Http.Headers;

namespace Coffeehouse.Services;

/// <summary>
/// HTTP delegating handler that automatically attaches the stored JWT bearer token to outgoing API requests.
/// </summary>
public class AuthTokenHandler : DelegatingHandler
{
    private readonly ITokenStore _tokenStore;

    /// <summary>
    /// Initializes a new instance of <see cref="AuthTokenHandler"/>.
    /// </summary>
    /// <param name="tokenStore">Token store supplying the active bearer token.</param>
    public AuthTokenHandler(ITokenStore tokenStore)
    {
        _tokenStore = tokenStore;
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = await _tokenStore.GetTokenAsync();
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await base.SendAsync(request, cancellationToken);
    }
}
