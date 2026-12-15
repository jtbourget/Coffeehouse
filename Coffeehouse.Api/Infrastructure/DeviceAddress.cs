using System.Text.Json;
using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Models;

namespace Coffeehouse.Api.Infrastructure;

/// <summary>
/// Reads the address a guest's device sends with a request. Guest addresses are kept on the device:
/// the server uses them for the current request only and must not store or log them.
/// </summary>
public static class DeviceAddress
{
    /// <summary>Header holding the address as URL-encoded JSON (street, city, state, zipCode).</summary>
    public const string HeaderName = "X-Device-Address";

    private const int MaxHeaderLength = 4000;

    /// <summary>Returns the address sent with the request, or null if it is missing, incomplete, or malformed.</summary>
    public static UserAddress? FromRequest(HttpRequest request)
    {
        var header = request.Headers[HeaderName].ToString();
        if (header.Length is 0 or > MaxHeaderLength) return null;

        try
        {
            var address = JsonSerializer.Deserialize<SaveAddressRequestDto>(Uri.UnescapeDataString(header), JsonSerializerOptions.Web);
            if (address == null ||
                string.IsNullOrWhiteSpace(address.Street) || string.IsNullOrWhiteSpace(address.City) ||
                string.IsNullOrWhiteSpace(address.State) || string.IsNullOrWhiteSpace(address.ZipCode))
            {
                return null;
            }

            return new UserAddress
            {
                Street = address.Street.Trim(),
                City = address.City.Trim(),
                State = address.State.Trim(),
                ZipCode = address.ZipCode.Trim()
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
