using System.Net;
using System.Text.Json;
using Coffeehouse.Api.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Reads upcoming elections and voters' ballots from the Google Civic Information API. Google receives ballots from
/// election officials through the Voting Information Project, usually a few weeks before Election Day.
/// </summary>
public class GoogleCivicService
{
    private const string BaseUrl = "https://www.googleapis.com/civicinfo/v2";
    private const string ElectionsCacheKey = "google_civic_elections";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly string _apiKey;
    private readonly ILogger<GoogleCivicService> _logger;

    public GoogleCivicService(HttpClient httpClient, IMemoryCache cache, IConfiguration configuration, ILogger<GoogleCivicService> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _apiKey = configuration["GoogleCivicApiKey"] ?? string.Empty;
        _logger = logger;
    }

    /// <summary>Returns the real elections Google lists, or null if the list could not be read.</summary>
    public async Task<List<GoogleElection>?> GetElectionsAsync()
    {
        if (string.IsNullOrEmpty(_apiKey)) return null;
        if (_cache.TryGetValue(ElectionsCacheKey, out List<GoogleElection>? cached) && cached != null) return cached;

        var (status, data) = await GetAsync<GoogleElectionsResponse>($"{BaseUrl}/elections?key={Uri.EscapeDataString(_apiKey)}");
        if (status != HttpStatusCode.OK || data == null) return null;

        // Google also lists made-up elections for testing.
        var elections = (data.Elections ?? new())
            .Where(e => e.VoterInfoStatus != "v2Test" && e.Name?.Contains("Test Election", StringComparison.OrdinalIgnoreCase) != true)
            .ToList();
        _cache.Set(ElectionsCacheKey, elections, TimeSpan.FromHours(1));
        return elections;
    }

    /// <summary>Returns the contests on an address's ballot (empty if it has none), or null if the request should be retried.</summary>
    public async Task<List<GoogleContest>?> GetContestsAsync(string electionId, string address)
    {
        var (status, data) = await GetAsync<GoogleVoterInfoResponse>(
            $"{BaseUrl}/voterinfo?electionId={Uri.EscapeDataString(electionId)}&address={Uri.EscapeDataString(address)}&key={Uri.EscapeDataString(_apiKey)}");

        return status switch
        {
            HttpStatusCode.OK => data?.Contests ?? new(),
            // The address isn't part of this election, or no ballot has been published for it.
            HttpStatusCode.BadRequest or HttpStatusCode.NotFound => new(),
            _ => null
        };
    }

    private async Task<(HttpStatusCode? Status, T? Data)> GetAsync<T>(string url) where T : class
    {
        try
        {
            using var response = await _httpClient.GetAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Google Civic API returned status code {StatusCode}.", response.StatusCode);
                return (response.StatusCode, null);
            }
            return (response.StatusCode, JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), JsonOptions));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Could not read from the Google Civic API.");
            return (null, null);
        }
    }
}
