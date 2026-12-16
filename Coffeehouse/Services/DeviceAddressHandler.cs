using System.Text.Json;

namespace Coffeehouse.Services;

/// <summary>
/// HTTP delegating handler that sends the address saved on this device with ballot and notification requests
/// when the user is not signed in. Signed-in users' addresses come from their voter profile instead.
/// </summary>
public class DeviceAddressHandler : DelegatingHandler
{
    private const string HeaderName = "X-Device-Address";

    private readonly ITokenStore _tokenStore;
    private readonly IDeviceAddressStore _addressStore;

    /// <summary>
    /// Initializes a new instance of <see cref="DeviceAddressHandler"/>.
    /// </summary>
    public DeviceAddressHandler(ITokenStore tokenStore, IDeviceAddressStore addressStore)
    {
        _tokenStore = tokenStore;
        _addressStore = addressStore;
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;
        var needsAddress = path.StartsWith("/api/civic", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/notifications", StringComparison.OrdinalIgnoreCase);

        if (needsAddress && !await _tokenStore.HasValidTokenAsync() && await _addressStore.GetAsync() is { } address)
        {
            var json = JsonSerializer.Serialize(new { address.Street, address.City, address.State, address.ZipCode });
            request.Headers.Add(HeaderName, Uri.EscapeDataString(json));
        }

        return await base.SendAsync(request, cancellationToken);
    }
}
