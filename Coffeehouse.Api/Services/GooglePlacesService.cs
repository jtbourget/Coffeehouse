using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Service for interacting with the Google Places API for address autocomplete and place details lookup.
/// Returns null instead of throwing when Google can't answer, so callers can fall back to another lookup.
/// </summary>
public class GooglePlacesService
{
    /// <summary>
    /// After Google refuses the key (billing off, API disabled, bad key), it is left alone this long instead of being
    /// asked again on every keystroke.
    /// </summary>
    internal static readonly TimeSpan RefusalPause = TimeSpan.FromMinutes(5);
    private const string RefusedKey = "google_places_refused";

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly string _apiKey;
    private readonly ILogger<GooglePlacesService> _logger;

    public GooglePlacesService(HttpClient httpClient, IMemoryCache cache, IConfiguration configuration, ILogger<GooglePlacesService> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _apiKey = configuration["GooglePlacesApiKey"] ?? string.Empty;
        _logger = logger;
    }

    /// <summary>Returns Google's autocomplete answer, or null if Google can't be used right now.</summary>
    public async Task<string?> AutocompleteAsync(string query)
    {
        var body = new
        {
            input = query,
            includedRegionCodes = new[] { "us" }
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://places.googleapis.com/v1/places:autocomplete")
        {
            Content = new StringContent(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json")
        };
        return await SendAsync(request, "autocomplete");
    }

    /// <summary>Returns Google's details of a place, or null if Google can't be used right now.</summary>
    public async Task<string?> GetPlaceDetailsAsync(string placeId)
    {
        var formattedPlaceId = placeId.StartsWith("places/", StringComparison.OrdinalIgnoreCase) ? placeId : $"places/{placeId}";
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://places.googleapis.com/v1/{formattedPlaceId}");
        request.Headers.Add("X-Goog-FieldMask", "addressComponents");
        return await SendAsync(request, "details");
    }

    // Only the kind of request and Google's status are logged: the query and place ID can identify someone's address.
    private async Task<string?> SendAsync(HttpRequestMessage request, string kind)
    {
        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            _logger.LogWarning("Google Places API key is missing. Configure 'GooglePlacesApiKey' for address suggestions.");
            return null;
        }
        if (_cache.TryGetValue(RefusedKey, out _))
        {
            return null;
        }

        request.Headers.Add("X-Goog-Api-Key", _apiKey);
        _logger.LogDebug("Querying Google Places {Kind}.", kind);
        try
        {
            using var response = await _httpClient.SendAsync(request);
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadAsStringAsync();
            }

            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
            {
                // Google says 403 when billing is off on the key's Cloud project, the Places API (New) isn't enabled,
                // or the key's restrictions don't allow this server. None of these fix themselves between keystrokes.
                _logger.LogError(
                    "Google Places refused the API key ({Status}). Check that billing is on for the key's Google Cloud project, " +
                    "that the Places API (New) is enabled, and the key's restrictions. Trying again in {Minutes} minutes.",
                    (int)response.StatusCode, RefusalPause.TotalMinutes);
                _cache.Set(RefusedKey, true, RefusalPause);
            }
            else
            {
                _logger.LogWarning("Google Places {Kind} failed with status {Status}.", kind, (int)response.StatusCode);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning("Google Places {Kind} couldn't be reached: {Error}", kind, ex.GetType().Name);
        }
        return null;
    }
}
