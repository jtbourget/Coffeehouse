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
            ocdIds.Add(StateHelper.DivisionId(stateCode));
        }

        if (string.IsNullOrEmpty(_apiKey))
        {
            _logger.LogInformation("No GeocodioApiKey configured. Returning country and state OCD IDs.");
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

        _logger.LogDebug("Querying Geocodio API.");
        var encodedAddress = Uri.EscapeDataString(address);
        // Request cd (Congressional) and stateleg (State Senate/Assembly)
        var url = $"https://api.geocod.io/v1.7/geocode?q={encodedAddress}&fields=cd,stateleg{LocalAreas.GeocodioFields(stateCode)}&api_key={_apiKey}";
        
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
                        ocdIds.Add(StateHelper.DivisionId(stateCode));
                    }

                    var fields = result.Fields;
                    if (fields != null)
                    {
                        ocdIds.AddRange(LocalAreas.ForAddress(stateCode, result));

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
                                    ocdIds.Add($"{StateHelper.DivisionId(stateCode)}/cd:{cd.DistrictNumber}");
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
                                        ocdIds.Add($"{StateHelper.DivisionId(stateCode)}/sldl:{house.DistrictNumber}");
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
                                        ocdIds.Add($"{StateHelper.DivisionId(stateCode)}/sldu:{senate.DistrictNumber}");
                                    }
                                }
                            }
                        }
                    }
                }

                succeeded = data?.Results != null;
                _logger.LogInformation("Geocodio resolved {Count} OCD IDs.", ocdIds.Count);
            }
            else
            {
                _logger.LogWarning("Geocodio API returned status code {StatusCode}.", response.StatusCode);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception while querying Geocodio API.");
        }

        var resolved = ocdIds.Distinct().ToList();
        if (succeeded)
        {
            // Failures are not remembered, so the next request tries again.
            _cache.Set(cacheKey, resolved.ToArray(), CacheDuration);
        }
        return resolved;
    }

    /// <summary>How exact a match must be to be offered as an address: a building or a spot along its street.</summary>
    private static readonly HashSet<string> StreetLevel = new(StringComparer.OrdinalIgnoreCase)
    {
        "rooftop", "point", "range_interpolation", "nearest_rooftop_match"
    };

    /// <summary>
    /// Looks up a typed street address and returns the matching addresses, best first, for when Google's suggestions
    /// aren't available. Returns nothing if the text isn't a full enough address, or Geocodio can't answer.
    /// </summary>
    public async Task<List<FoundAddress>> LookUpAddressAsync(string query)
    {
        query = query.Trim();
        if (string.IsNullOrEmpty(_apiKey) || !LooksLikeStreetAddress(query)) return new();

        var cacheKey = $"geocodio_lookup_{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(query.ToUpperInvariant())))}";
        if (_cache.TryGetValue(cacheKey, out List<FoundAddress>? cached) && cached != null) return cached;

        try
        {
            using var response = await _httpClient.GetAsync(
                $"https://api.geocod.io/v1.7/geocode?q={Uri.EscapeDataString(query)}&country=US&limit=5&api_key={_apiKey}");
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Geocodio address lookup returned status code {StatusCode}.", (int)response.StatusCode);
                return new();
            }

            var data = JsonSerializer.Deserialize<GeocodioResponse>(await response.Content.ReadAsStringAsync());
            var found = (data?.Results ?? new())
                .Where(r => r.Accuracy >= 0.8 && r.AccuracyType != null && StreetLevel.Contains(r.AccuracyType))
                .Select(r => r.AddressComponents)
                .Where(c => c != null && !string.IsNullOrWhiteSpace(c.Number) && !string.IsNullOrWhiteSpace(c.FormattedStreet)
                    && MatchesTyped(query, c.Number, c.FormattedStreet))
                .Select(c => new FoundAddress($"{c!.Number} {c.FormattedStreet}".Trim(), c.City?.Trim() ?? "", c.State?.Trim() ?? "", c.Zip?.Trim() ?? ""))
                .Where(AddressSuggestionIds.IsComplete)
                .DistinctBy(a => a.Description, StringComparer.OrdinalIgnoreCase)
                .ToList();
            _cache.Set(cacheKey, found, CacheDuration);
            return found;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.LogWarning("Geocodio address lookup failed: {Error}", ex.GetType().Name);
            return new();
        }
    }

    /// <summary>
    /// Geocodio returns its best guesses, which can be another street in another state. Only an address with the typed
    /// house number and a word of the typed street name is offered.
    /// </summary>
    public static bool MatchesTyped(string typed, string number, string street)
    {
        var words = typed.Split(new[] { ' ', ',', '.' }, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return words.Contains(number.Trim())
            && street.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => w.Count(char.IsLetter) >= 3 && words.Contains(w));
    }

    /// <summary>
    /// A house number and a street name, at the least. Anything shorter can't be found, and isn't worth one of the
    /// lookups Geocodio counts.
    /// </summary>
    public static bool LooksLikeStreetAddress(string text)
    {
        var words = text.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
        return text.Length >= 8 && words.Length >= 2
            && words.Any(w => w.Any(char.IsDigit))
            && words.Count(w => w.Count(char.IsLetter) >= 2) >= 1;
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
            "WI","WY","DC","PR","GU","VI","AS","MP"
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

    [JsonPropertyName("location")]
    public GeocodioLocation? Location { get; set; }

    /// <summary>How sure Geocodio is of the match, from 0 to 1.</summary>
    [JsonPropertyName("accuracy")]
    public double Accuracy { get; set; }

    /// <summary>How exact the location is, such as "rooftop" or "range_interpolation" (estimated along the street).</summary>
    [JsonPropertyName("accuracy_type")]
    public string? AccuracyType { get; set; }
}

public class GeocodioLocation
{
    [JsonPropertyName("lat")]
    public double Latitude { get; set; }

    [JsonPropertyName("lng")]
    public double Longitude { get; set; }
}

public class GeocodioAddressComponents
{
    /// <summary>The house number.</summary>
    [JsonPropertyName("number")]
    public string? Number { get; set; }

    /// <summary>The street with its direction and type, such as "N Main St".</summary>
    [JsonPropertyName("formatted_street")]
    public string? FormattedStreet { get; set; }

    [JsonPropertyName("zip")]
    public string? Zip { get; set; }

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

    /// <summary>Census areas by year.</summary>
    [JsonPropertyName("census")]
    public Dictionary<string, GeocodioCensus>? Census { get; set; }

    [JsonPropertyName("school_districts")]
    public GeocodioSchoolDistricts? SchoolDistricts { get; set; }
}

public class GeocodioCensus
{
    /// <summary>State and county code, such as 27053.</summary>
    [JsonPropertyName("county_fips")]
    public string? CountyFips { get; set; }

    /// <summary>The city or township.</summary>
    [JsonPropertyName("county_subdivision")]
    public GeocodioCensusArea? CountySubdivision { get; set; }

    /// <summary>The city or town, or a named community without its own government.</summary>
    [JsonPropertyName("place")]
    public GeocodioCensusArea? Place { get; set; }
}

public class GeocodioCensusArea
{
    [JsonPropertyName("fips")]
    public string? Fips { get; set; }
}

public class GeocodioSchoolDistricts
{
    [JsonPropertyName("unified")]
    public GeocodioSchoolDistrict? Unified { get; set; }

    [JsonPropertyName("elementary")]
    public GeocodioSchoolDistrict? Elementary { get; set; }

    [JsonPropertyName("secondary")]
    public GeocodioSchoolDistrict? Secondary { get; set; }
}

public class GeocodioSchoolDistrict
{
    [JsonPropertyName("lea_code")]
    public string? LeaCode { get; set; }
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
