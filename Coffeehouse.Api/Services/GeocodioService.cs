using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Service for interacting with the Geocodio API to retrieve geographic and legislative district data.
/// Resolves address down to country, state, congressional district, and state legislative districts.
/// </summary>
public class GeocodioService
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(30);

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly string _apiKey;
    private readonly ILogger<GeocodioService> _logger;

    public GeocodioService(HttpClient httpClient, IMemoryCache cache, IConfiguration configuration, ILogger<GeocodioService> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
        // Check for GeocodioApiKey in user secrets / appsettings
        _apiKey = configuration["GeocodioApiKey"] ?? string.Empty;
    }

    public async Task<List<string>> GetOcdIdsForAddressAsync(string address)
    {
        var ocdIds = new List<string> { "ocd-division/country:us" }; // Always include country-wide (President)

        var stateCode = ExtractStateFromAddress(address);
        if (!string.IsNullOrEmpty(stateCode))
        {
            ocdIds.Add($"ocd-division/country:us/state:{stateCode.ToLowerInvariant()}");
        }

        if (string.IsNullOrEmpty(_apiKey))
        {
            _logger.LogInformation("No GeocodioApiKey configured. Returning country and state OCD IDs for state: {State}", stateCode);
            return ocdIds.Distinct().ToList();
        }

        // One ballot needs the same lookup several times. The key is a hash so the cache doesn't hold addresses.
        var addressHash = SHA256.HashData(Encoding.UTF8.GetBytes(address.Trim().ToUpperInvariant()));
        var cacheKey = $"geocodio_{Convert.ToHexString(addressHash)}";
        if (_cache.TryGetValue(cacheKey, out string[]? cached) && cached != null)
        {
            return cached.ToList();
        }
        var succeeded = false;

        _logger.LogDebug("Querying Geocodio API for an address in {State}", stateCode);
        var encodedAddress = Uri.EscapeDataString(address);
        // Request cd (Congressional) and stateleg (State Senate/Assembly)
        var url = $"https://api.geocod.io/v1.7/geocode?q={encodedAddress}&fields=cd,stateleg&api_key={_apiKey}";
        
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            var response = await _httpClient.SendAsync(request);
            
            if (response.IsSuccessStatusCode)
            {
                var content = await response.Content.ReadAsStringAsync();
                var data = JsonSerializer.Deserialize<GeocodioResponse>(content, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                
                if (data?.Results != null && data.Results.Count > 0)
                {
                    var result = data.Results[0];

                    // Extract actual state from Geocodio's resolved address components
                    var geoState = result.AddressComponents?.State;
                    if (!string.IsNullOrWhiteSpace(geoState))
                    {
                        stateCode = geoState.Trim().ToLowerInvariant();
                        ocdIds.Add($"ocd-division/country:us/state:{stateCode}");
                    }

                    var fields = result.Fields;
                    if (fields != null)
                    {
                        // Parse Congressional Districts
                        if (fields.CongressionalDistricts != null)
                        {
                            foreach (var cd in fields.CongressionalDistricts)
                            {
                                if (!string.IsNullOrEmpty(cd.OcdId))
                                {
                                    ocdIds.Add(cd.OcdId);
                                }
                                else if (!string.IsNullOrEmpty(stateCode))
                                {
                                    ocdIds.Add($"ocd-division/country:us/state:{stateCode}/cd:{cd.DistrictNumber}");
                                }
                            }
                        }

                        // Parse State Legislative Districts
                        if (fields.StateLegislativeDistricts != null)
                        {
                            if (fields.StateLegislativeDistricts.House != null)
                            {
                                foreach (var house in fields.StateLegislativeDistricts.House)
                                {
                                    if (!string.IsNullOrEmpty(house.OcdId))
                                    {
                                        ocdIds.Add(house.OcdId);
                                    }
                                    else if (!string.IsNullOrEmpty(stateCode))
                                    {
                                        ocdIds.Add($"ocd-division/country:us/state:{stateCode}/sldl:{house.DistrictNumber}");
                                    }
                                }
                            }
                            if (fields.StateLegislativeDistricts.Senate != null)
                            {
                                foreach (var senate in fields.StateLegislativeDistricts.Senate)
                                {
                                    if (!string.IsNullOrEmpty(senate.OcdId))
                                    {
                                        ocdIds.Add(senate.OcdId);
                                    }
                                    else if (!string.IsNullOrEmpty(stateCode))
                                    {
                                        ocdIds.Add($"ocd-division/country:us/state:{stateCode}/sldu:{senate.DistrictNumber}");
                                    }
                                }
                            }
                        }
                    }
                }

                succeeded = data?.Results != null;
                _logger.LogInformation("Geocodio resolved {Count} OCD IDs for an address in {State}", ocdIds.Count, stateCode);
            }
            else
            {
                _logger.LogWarning("Geocodio API returned status code {StatusCode} for an address in {State}", response.StatusCode, stateCode);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception while querying Geocodio API for an address in {State}", stateCode);
        }

        var resolved = ocdIds.Distinct().ToList();
        if (succeeded)
        {
            // Failures are not remembered, so the next request tries again.
            _cache.Set(cacheKey, resolved.ToArray(), CacheDuration);
        }
        return resolved;
    }

    /// <summary>
    /// Helper to extract 2-letter state abbreviation from raw address string.
    /// </summary>
    public static string ExtractStateFromAddress(string address)
    {
        if (string.IsNullOrWhiteSpace(address)) return string.Empty;

        // Prefer a whole comma-separated segment that is a state ("WI 54601"), starting from the end,
        // so city names such as "La Crosse" or "De Pere" are not mistaken for state codes.
        foreach (var segment in address.Split(',').Reverse())
        {
            var words = segment.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(w => !w.Any(char.IsDigit));
            var code = StateHelper.NormalizeStateCode(string.Join(' ', words));
            if (code != null && StateHelper.StateNameToCode.Values.Contains(code))
            {
                return code;
            }
        }

        var tokens = address.Split(new[] { ' ', ',', ';', '.' }, StringSplitOptions.RemoveEmptyEntries);
        var stateMap = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "AL","AK","AZ","AR","CA","CO","CT","DE","FL","GA","HI","ID","IL","IN","IA","KS",
            "KY","LA","ME","MD","MA","MI","MN","MS","MO","MT","NE","NV","NH","NJ","NM","NY",
            "NC","ND","OH","OK","OR","PA","RI","SC","SD","TN","TX","UT","VT","VA","WA","WV",
            "WI","WY","DC","PR"
        };

        // The state follows the street and city, so scan from the end.
        foreach (var token in tokens.Reverse())
        {
            if (token.Length == 2 && stateMap.Contains(token))
            {
                return token.ToUpperInvariant();
            }
        }

        if (address.Contains("Ohio", StringComparison.OrdinalIgnoreCase)) return "OH";
        if (address.Contains("Wisconsin", StringComparison.OrdinalIgnoreCase)) return "WI";
        if (address.Contains("Illinois", StringComparison.OrdinalIgnoreCase)) return "IL";
        if (address.Contains("Texas", StringComparison.OrdinalIgnoreCase)) return "TX";
        if (address.Contains("California", StringComparison.OrdinalIgnoreCase)) return "CA";
        if (address.Contains("Florida", StringComparison.OrdinalIgnoreCase)) return "FL";
        if (address.Contains("New York", StringComparison.OrdinalIgnoreCase)) return "NY";
        if (address.Contains("Pennsylvania", StringComparison.OrdinalIgnoreCase)) return "PA";

        return string.Empty;
    }
}

// ── Geocodio Response Models ──────────────────────────────────────────────────

public class GeocodioResponse
{
    [JsonPropertyName("results")]
    public List<GeocodioResult>? Results { get; set; }
}

public class GeocodioResult
{
    [JsonPropertyName("address_components")]
    public GeocodioAddressComponents? AddressComponents { get; set; }

    [JsonPropertyName("fields")]
    public GeocodioFields? Fields { get; set; }
}

public class GeocodioAddressComponents
{
    [JsonPropertyName("state")]
    public string? State { get; set; }

    [JsonPropertyName("county")]
    public string? County { get; set; }

    [JsonPropertyName("city")]
    public string? City { get; set; }
}

public class GeocodioFields
{
    [JsonPropertyName("congressional_districts")]
    public List<GeocodioDistrict>? CongressionalDistricts { get; set; }

    [JsonPropertyName("state_legislative_districts")]
    public GeocodioStateLeg? StateLegislativeDistricts { get; set; }
}

public class GeocodioStateLeg
{
    [JsonPropertyName("house")]
    public List<GeocodioDistrict>? House { get; set; }

    [JsonPropertyName("senate")]
    public List<GeocodioDistrict>? Senate { get; set; }
}

public class GeocodioDistrict
{
    [JsonPropertyName("district_number")]
    public object? DistrictNumberObj { get; set; }

    [JsonPropertyName("ocd_id")]
    public string? OcdId { get; set; }

    public string DistrictNumber => DistrictNumberObj?.ToString() ?? "1";
}
