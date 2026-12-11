namespace Coffeehouse.Api.Authentication;

/// <summary>
/// Configuration options governing sliding-window login and registration rate limits.
/// </summary>
public class RateLimitOptions
{
    /// <summary>
    /// Maximum authentication attempts allowed per client IP within <see cref="Window"/>.
    /// </summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>
    /// Duration of the sliding rate-limit window.
    /// </summary>
    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);
}
