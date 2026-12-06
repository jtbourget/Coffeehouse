namespace Coffeehouse.Services;

public static class ApiSettings
{
    // The base address with trailing slash required by HttpClient.
    // For Android emulator: 10.0.2.2 points to host loopback.
    // For Android physical device (via adb reverse) or Windows machine: localhost.
    public static string BaseAddress =>
        DeviceInfo.Platform == DevicePlatform.Android
            ? (DeviceInfo.DeviceType == DeviceType.Physical ? "http://localhost:5032/" : "http://10.0.2.2:5032/")
            : "http://localhost:5032/";

    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan UploadTimeout = TimeSpan.FromMinutes(3);

    public static string ResolveUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return string.Empty;
        var trimmed = url.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out _))
        {
            return trimmed;
        }

        return new Uri(new Uri(BaseAddress), trimmed.TrimStart('/')).ToString();
    }
}
