using System.Buffers.Text;
using System.Text.Json;

namespace Coffeehouse.Api.Services;

/// <summary>An address split into the parts the app saves.</summary>
public record FoundAddress(string Street, string City, string State, string ZipCode)
{
    public string Description => $"{Street}, {City}, {State} {ZipCode}";
}

/// <summary>
/// Suggestions that don't come from Google carry the whole address in their place ID, so picking one needs no second
/// lookup. Like Google's place IDs, these identify an address and are never logged.
/// </summary>
public static class AddressSuggestionIds
{
    private const string Prefix = "address:";

    public static string For(FoundAddress address) =>
        Prefix + Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(address));

    /// <summary>Returns the address in a place ID made by <see cref="For"/>, or null if it isn't one or is damaged.</summary>
    public static FoundAddress? Read(string placeId, out bool isAddressId)
    {
        isAddressId = placeId.StartsWith(Prefix, StringComparison.Ordinal);
        if (!isAddressId || placeId.Length > 1000) return null;
        try
        {
            var address = JsonSerializer.Deserialize<FoundAddress>(Base64Url.DecodeFromChars(placeId.AsSpan(Prefix.Length)));
            return address != null && IsComplete(address) ? address : null;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }

    public static bool IsComplete(FoundAddress a) =>
        !string.IsNullOrWhiteSpace(a.Street) && !string.IsNullOrWhiteSpace(a.City)
        && !string.IsNullOrWhiteSpace(a.State) && !string.IsNullOrWhiteSpace(a.ZipCode);
}
