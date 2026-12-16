namespace Coffeehouse.Services;

/// <summary>
/// Centralizes API base-address resolution, timeouts, and relative media URL expansion across platforms.
/// </summary>
public static class ApiSettings
{
    /// <summary>
    /// Platform-aware API base address (<c>10.0.2.2</c> for Android emulators; <c>localhost</c> otherwise).
    /// </summary>
    public static string BaseAddress =>
        DeviceInfo.Platform == DevicePlatform.Android
            ? (DeviceInfo.DeviceType == DeviceType.Physical ? "http://localhost:5032/" : "http://10.0.2.2:5032/")
            : "http://localhost:5032/";

    /// <summary>
    /// Default HTTP timeout for standard API requests.
    /// </summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Extended HTTP timeout for multipart campaign video uploads.
    /// </summary>
    public static readonly TimeSpan UploadTimeout = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Resolves a relative API asset path (such as <c>/videos/clip.mp4</c>) against <see cref="BaseAddress"/>.
    /// </summary>
    /// <param name="url">Absolute or root-relative URL string.</param>
    /// <returns>An absolute URI string suitable for playback or navigation, or empty string if blank.</returns>
    public static string ResolveUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return string.Empty;
        var trimmed = url.Trim();
        // Android treats a path that starts with "/" as an absolute file address, so check for that first.
        if (!trimmed.StartsWith('/') && Uri.TryCreate(trimmed, UriKind.Absolute, out _))
        {
            return trimmed;
        }

        return new Uri(new Uri(BaseAddress), trimmed.TrimStart('/')).ToString();
    }
}
