using Coffeehouse.Models;

namespace Coffeehouse.Services;

/// <summary>
/// Keeps the address of a user who is not signed in on this device, so the server never has to store it.
/// </summary>
public interface IDeviceAddressStore
{
    /// <summary>Gets the address saved on this device, or null if there is none.</summary>
    Task<UserAddress?> GetAsync();

    /// <summary>Saves the address on this device, replacing any previous one.</summary>
    Task SaveAsync(UserAddress address);
}
