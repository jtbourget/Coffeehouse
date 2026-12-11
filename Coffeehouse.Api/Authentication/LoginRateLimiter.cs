using Microsoft.AspNetCore.Http.Features;

namespace Coffeehouse.Api.Authentication;

/// <summary>
/// Simple per-IP sliding-window rate limiter protecting authentication endpoints.
/// </summary>
public class LoginRateLimiter
{
    private readonly RateLimitOptions _options;
    private readonly Dictionary<string, List<DateTime>> _attempts = new();

    /// <summary>
    /// Initializes a new instance of <see cref="LoginRateLimiter"/>.
    /// </summary>
    /// <param name="options">Rate-limit threshold and window configuration.</param>
    public LoginRateLimiter(RateLimitOptions options)
    {
        _options = options;
    }

    /// <summary>
    /// Determines whether the caller's remote IP is permitted to attempt authentication in the current window.
    /// </summary>
    /// <param name="features">HTTP request features used to extract the remote IP address.</param>
    /// <returns><c>true</c> if the request is within the allowed quota; otherwise, <c>false</c>.</returns>
    public bool IsAllowed(IFeatureCollection features)
    {
        var connection = features.Get<IHttpConnectionFeature>();
        var key = connection?.RemoteIpAddress?.ToString() ?? "anonymous";
        var now = DateTime.UtcNow;
        var cutoff = now - _options.Window;

        lock (_attempts)
        {
            if (_attempts.TryGetValue(key, out var list))
            {
                list.RemoveAll(t => t < cutoff);
                if (list.Count >= _options.MaxAttempts) return false;
                list.Add(now);
            }
            else
            {
                _attempts[key] = [now];
            }
        }

        return true;
    }
}
