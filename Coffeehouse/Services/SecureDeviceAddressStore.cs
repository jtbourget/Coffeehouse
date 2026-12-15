using System.Text.Json;
using Coffeehouse.Models;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.Services;

/// <summary>
/// Stores the guest address using MAUI <see cref="SecureStorage"/> with in-memory fallback.
/// </summary>
public class SecureDeviceAddressStore : IDeviceAddressStore
{
    private const string AddressKey = "guest_address";

    private readonly ILogger<SecureDeviceAddressStore> _logger;
    private UserAddress? _inMemoryAddress;

    /// <summary>
    /// Initializes a new instance of <see cref="SecureDeviceAddressStore"/>.
    /// </summary>
    public SecureDeviceAddressStore(ILogger<SecureDeviceAddressStore> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<UserAddress?> GetAsync()
    {
        if (_inMemoryAddress != null) return _inMemoryAddress;

        try
        {
            var json = await SecureStorage.Default.GetAsync(AddressKey);
            if (!string.IsNullOrEmpty(json))
            {
                _inMemoryAddress = JsonSerializer.Deserialize<UserAddress>(json);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the address saved on this device.");
        }

        return _inMemoryAddress;
    }

    /// <inheritdoc />
    public async Task SaveAsync(UserAddress address)
    {
        _inMemoryAddress = address;
        try
        {
            await SecureStorage.Default.SetAsync(AddressKey, JsonSerializer.Serialize(address));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SecureStorage failed; the address is kept in memory only.");
        }
    }
}
