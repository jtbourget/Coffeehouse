using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Free, real-time service connecting to the Federal Election Commission (FEC) API 
/// to retrieve declared and upcoming federal candidates (President, U.S. Senate, U.S. House).
/// Enriches incumbent candidates with free official headshots from the @unitedstates open-source CDN.
/// </summary>
public class FecCandidateService
{
    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<FecCandidateService> _logger;
    private readonly string _apiKey;

    // Embedded mapping of known FEC IDs to Bioguide IDs for free high-res photos from GitHub CDN
    private static readonly Dictionary<string, string> FecToBioguideMap = new(StringComparer.OrdinalIgnoreCase)
    {
        // Wisconsin Delegation
        { "H8WI01156", "S001213" }, // Bryan Steil (WI-01)
        { "H2WI02128", "P000607" }, // Mark Pocan (WI-02)
        { "H2WI03142", "V000135" }, // Derrick Van Orden (WI-03)
        { "H4WI04076", "M001160" }, // Gwen Moore (WI-04)
        { "H0WI05115", "F000471" }, // Scott Fitzgerald (WI-05)
        { "H4WI06071", "G000576" }, // Glenn Grothman (WI-06)
        { "H0WI07095", "T000165" }, // Tom Tiffany (WI-07)
        { "S8WI00072", "B001230" }, // Tammy Baldwin (WI Senate)
        { "S0WI00197", "J000293" }, // Ron Johnson (WI Senate)

        // Leadership & Common Federal Figures
        { "H8CA08083", "P000197" }, // Nancy Pelosi
        { "H6LA01060", "S001176" }, // Steve Scalise
        { "H6LA04084", "J000299" }, // Mike Johnson
        { "H2NY08119", "J000294" }, // Hakeem Jeffries
        { "H8NY15148", "O000172" }, // Alexandria Ocasio-Cortez
        { "S8KY00011", "M000355" }, // Mitch McConnell
        { "S8NY00044", "S000148" }, // Chuck Schumer
        { "S6TX00244", "C001098" }, // Ted Cruz
        { "S4SC00085", "G000359" }, // Lindsey Graham
        { "S0VT00018", "S000033" }, // Bernie Sanders
    };

    public FecCandidateService(HttpClient httpClient, IMemoryCache cache, IConfiguration configuration, ILogger<FecCandidateService> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
        // Check for FecApiKey in user secrets / configuration, default to free DEMO_KEY
        var key = configuration["FecApiKey"];
        _apiKey = string.IsNullOrWhiteSpace(key) ? "DEMO_KEY" : key;
    }

    /// <summary>
    /// Gets all declared candidates filed with the FEC for a specific U.S. House district in an upcoming cycle.
    /// </summary>
    /// <param name="state">Two-letter state code (e.g. "WI").</param>
    /// <param name="district">District number (e.g. "1" or "01").</param>
    /// <param name="electionYear">Election cycle year (default "2026").</param>
    public async Task<List<CandidateInfo>> GetHouseCandidatesAsync(string state, string district, string electionYear = "2026")
    {
        if (string.IsNullOrWhiteSpace(state)) return new List<CandidateInfo>();

        var formattedDistrict = district.PadLeft(2, '0');
        var cacheKey = $"fec_house_{state.ToUpperInvariant()}_{formattedDistrict}_{electionYear}";
        if (_cache.TryGetValue(cacheKey, out List<CandidateInfo>? cached) && cached != null)
        {
            _logger.LogDebug("Returning cached FEC House candidates for {Key}", cacheKey);
            return cached;
        }

        var url = $"https://api.open.fec.gov/v1/candidates/?api_key={_apiKey}&election_year={electionYear}&office=H&state={state.ToUpperInvariant()}&district={formattedDistrict}&is_active_candidate=true&per_page=50";

        var result = await FetchCandidatesFromFecAsync(url, state, $"U.S. House District {district}", electionYear);

        return CacheUnlessFailed(cacheKey, result);
    }

    /// <summary>
    /// Gets all declared candidates filed with the FEC for U.S. Senate in an upcoming cycle.
    /// </summary>
    /// <param name="state">Two-letter state code (e.g. "WI").</param>
    /// <param name="electionYear">Election cycle year (default "2026").</param>
    public async Task<List<CandidateInfo>> GetSenateCandidatesAsync(string state, string electionYear = "2026")
    {
        if (string.IsNullOrWhiteSpace(state)) return new List<CandidateInfo>();

        var cacheKey = $"fec_senate_{state.ToUpperInvariant()}_{electionYear}";
        if (_cache.TryGetValue(cacheKey, out List<CandidateInfo>? cached) && cached != null)
        {
            _logger.LogDebug("Returning cached FEC Senate candidates for {Key}", cacheKey);
            return cached;
        }

        var url = $"https://api.open.fec.gov/v1/candidates/?api_key={_apiKey}&election_year={electionYear}&office=S&state={state.ToUpperInvariant()}&is_active_candidate=true&per_page=50";

        var result = await FetchCandidatesFromFecAsync(url, state, "U.S. Senate", electionYear);
        return CacheUnlessFailed(cacheKey, result);
    }

    /// <summary>
    /// Gets the declared presidential candidates filed with the FEC who have raised the most money, highest first.
    /// Hundreds of people file, so funds raised is used to surface the active campaigns.
    /// </summary>
    /// <param name="electionYear">Presidential election cycle year (default "2028").</param>
    public async Task<List<CandidateInfo>> GetPresidentialCandidatesAsync(string electionYear = "2028")
    {
        var cacheKey = $"fec_president_{electionYear}";
        if (_cache.TryGetValue(cacheKey, out List<CandidateInfo>? cached) && cached != null)
        {
            _logger.LogDebug("Returning cached FEC Presidential candidates for {Key}", cacheKey);
            return cached;
        }

        var url = $"https://api.open.fec.gov/v1/candidates/totals/?api_key={_apiKey}&election_year={electionYear}&office=P&is_active_candidate=true&sort=-receipts&sort_nulls_last=true&per_page=50";

        var result = await FetchCandidatesFromFecAsync(url, "US", "President of the United States", electionYear);
        return CacheUnlessFailed(cacheKey, result);
    }

    /// <summary>
    /// Queries the FEC API and transforms results into normalized CandidateInfo objects. Returns null if the request failed.
    /// </summary>
    private async Task<List<CandidateInfo>?> FetchCandidatesFromFecAsync(string url, string state, string officeLabel, string electionYear)
    {
        var candidateList = new List<CandidateInfo>();

        try
        {
            _logger.LogInformation("Querying FEC API: {Url}", url.Replace(_apiKey, "***"));
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("User-Agent", "CoffeehouseCivicApp/1.0");

            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("FEC API returned HTTP status {StatusCode}", response.StatusCode);
                return null;
            }

            var json = await response.Content.ReadAsStringAsync();
            var doc = JsonSerializer.Deserialize<FecCandidateResponse>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (doc?.Results != null)
            {
                foreach (var fec in doc.Results)
                {
                    if (string.IsNullOrWhiteSpace(fec.Name)) continue;

                    var cleanName = FormatCandidateName(fec.Name);
                    var cleanParty = FormatPartyName(fec.Party, fec.PartyFull);
                    var isIncumbent = string.Equals(fec.IncumbentChallenge, "I", StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(fec.IncumbentChallengeFull, "Incumbent", StringComparison.OrdinalIgnoreCase);

                    // Determine headshot URL
                    string photoUrl = string.Empty;
                    if (FecToBioguideMap.TryGetValue(fec.CandidateId ?? string.Empty, out var bioguideId))
                    {
                        // Free CDN headshot from @unitedstates project
                        photoUrl = $"https://raw.githubusercontent.com/unitedstates/images/gh-pages/congress/225x275/{bioguideId}.jpg";
                    }

                    // Build biographical summary
                    var statusDesc = isIncumbent ? "Incumbent" : "Challenger";
                    var bio = $"{statusDesc} candidate filed with the Federal Election Commission (FEC ID: {fec.CandidateId}) for the {electionYear} election for {officeLabel}. Affiliated with the {cleanParty}.";

                    candidateList.Add(new CandidateInfo
                    {
                        FecCandidateId = fec.CandidateId ?? string.Empty,
                        Name = cleanName,
                        Party = cleanParty,
                        PhotoUrl = photoUrl,
                        Bio = bio,
                        IsIncumbent = isIncumbent,
                        Office = fec.OfficeFull ?? officeLabel,
                        State = fec.State ?? state,
                        District = fec.District ?? string.Empty,
                        CampaignCommittee = fec.PrincipalCommittees?.FirstOrDefault()?.Name ?? string.Empty
                    });
                }
            }

            _logger.LogInformation("FEC API retrieved {Count} candidates for {Office} in {State}", candidateList.Count, officeLabel, state);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retrieve candidates from FEC API");
            return null;
        }

        return candidateList;
    }

    // "Nobody has filed" is a valid answer worth caching; a failed request should be retried next time.
    private List<CandidateInfo> CacheUnlessFailed(string cacheKey, List<CandidateInfo>? result)
    {
        if (result == null) return new List<CandidateInfo>();

        _cache.Set(cacheKey, result, TimeSpan.FromMinutes(30));
        return result;
    }

    /// <summary>
    /// Synchronizes upcoming candidates from the FEC directly into a contest in the database.
    /// </summary>
    public async Task<int> SyncCandidatesToContestAsync(AppDbContext context, int contestId, string state, string district, string office = "H", string electionYear = "2026")
    {
        var contest = await context.Contests.Include(c => c.Candidates).FirstOrDefaultAsync(c => c.Id == contestId);
        if (contest == null) return 0;

        List<CandidateInfo> fecCandidates = office.ToUpperInvariant() switch
        {
            "H" => await GetHouseCandidatesAsync(state, district, electionYear),
            "S" => await GetSenateCandidatesAsync(state, electionYear),
            "P" => await GetPresidentialCandidatesAsync(electionYear),
            _ => await GetHouseCandidatesAsync(state, district, electionYear)
        };

        if (fecCandidates.Count == 0) return 0;

        int addedCount = 0;
        foreach (var fec in fecCandidates)
        {
            var existing = contest.Candidates.FirstOrDefault(c => 
                string.Equals(c.Name, fec.Name, StringComparison.OrdinalIgnoreCase));

            if (existing == null)
            {
                contest.Candidates.Add(new Candidate
                {
                    ContestId = contest.Id,
                    FecCandidateId = string.IsNullOrWhiteSpace(fec.FecCandidateId) ? null : fec.FecCandidateId,
                    Name = fec.Name,
                    Party = fec.Party,
                    PhotoUrl = fec.PhotoUrl,
                    CampaignWebsite = string.Empty,
                    Bio = fec.Bio
                });
                addedCount++;
            }
            else
            {
                // Update photo if we have an official CDN headshot and current is missing
                if (string.IsNullOrEmpty(existing.PhotoUrl) && !string.IsNullOrEmpty(fec.PhotoUrl))
                {
                    existing.PhotoUrl = fec.PhotoUrl;
                }
                if (string.IsNullOrEmpty(existing.Bio))
                {
                    existing.Bio = fec.Bio;
                }
            }
        }

        if (addedCount > 0)
        {
            await context.SaveChangesAsync();
        }

        return addedCount;
    }

    private static readonly HashSet<string> NameTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "MR", "MR.", "MRS", "MRS.", "MS", "MS.", "DR", "DR.", "PROF", "PROF.", "HON", "HON.", "REV", "REV.",
        // Only with a period, because these can also be real names.
        "SEN.", "REP.", "GOV.", "SGT."
    };

    private static readonly HashSet<string> NameSuffixes = new(StringComparer.OrdinalIgnoreCase) { "JR", "SR", "II", "III", "IV" };

    /// <summary>
    /// Converts an FEC "LAST, FIRST MIDDLE TITLE SUFFIX" name into natural "First Middle Last Suffix", dropping titles.
    /// </summary>
    public static string FormatCandidateName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return string.Empty;

        var parts = rawName.Split(',', 2);
        var lastWords = SplitWords(parts[0]);
        var givenWords = parts.Length > 1 ? SplitWords(parts[1]) : new List<string>();

        var suffixes = new List<string>();
        foreach (var words in new[] { lastWords, givenWords })
        {
            // Keep the first word of each part, so nobody loses their whole first or last name.
            foreach (var word in words.Skip(1).Where(w => NameSuffixes.Contains(w.TrimEnd('.'))).ToList())
            {
                words.Remove(word);
                suffixes.Add(word.TrimEnd('.'));
            }
        }

        var withoutTitles = givenWords.Where(w => !NameTitles.Contains(w)).ToList();
        var ordered = (withoutTitles.Count > 0 ? withoutTitles : givenWords)
            .Concat(lastWords)
            .Select(FormatNameWord)
            .Concat(suffixes.Select(s => s.ToUpperInvariant() switch { "JR" => "Jr", "SR" => "Sr", var numeral => numeral }));

        return string.Join(' ', ordered);
    }

    private static List<string> SplitWords(string text) =>
        text.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();

    private static string FormatNameWord(string word) =>
        Regex.Replace(
            CultureInfo.InvariantCulture.TextInfo.ToTitleCase(word.ToLowerInvariant()),
            @"\b(O'|Mc)([a-z])",
            m => m.Groups[1].Value + m.Groups[2].Value.ToUpperInvariant());

    /// <summary>
    /// Normalizes party abbreviations into clean display names.
    /// </summary>
    public static string FormatPartyName(string? partyCode, string? partyFull)
    {
        if (!string.IsNullOrWhiteSpace(partyFull))
        {
            return CultureInfo.CurrentCulture.TextInfo.ToTitleCase(partyFull.ToLowerInvariant())
                .Replace(" Party", "");
        }

        return (partyCode?.ToUpperInvariant()) switch
        {
            "REP" => "Republican",
            "DEM" => "Democratic",
            "LIB" => "Libertarian",
            "GRE" => "Green",
            "IND" => "Independent",
            "CON" => "Constitution",
            _ => partyCode ?? "Independent"
        };
    }
}

// ── Models for FEC API Deserialization ────────────────────────────────────────

public class CandidateInfo
{
    public string FecCandidateId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Party { get; set; } = string.Empty;
    public string PhotoUrl { get; set; } = string.Empty;
    public string Bio { get; set; } = string.Empty;
    public bool IsIncumbent { get; set; }
    public string Office { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string District { get; set; } = string.Empty;
    public string CampaignCommittee { get; set; } = string.Empty;
}

public class FecCandidateResponse
{
    [JsonPropertyName("results")]
    public List<FecCandidateResult>? Results { get; set; }
}

public class FecCandidateResult
{
    [JsonPropertyName("candidate_id")]
    public string? CandidateId { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("party")]
    public string? Party { get; set; }

    [JsonPropertyName("party_full")]
    public string? PartyFull { get; set; }

    [JsonPropertyName("office")]
    public string? Office { get; set; }

    [JsonPropertyName("office_full")]
    public string? OfficeFull { get; set; }

    [JsonPropertyName("state")]
    public string? State { get; set; }

    [JsonPropertyName("district")]
    public string? District { get; set; }

    [JsonPropertyName("incumbent_challenge")]
    public string? IncumbentChallenge { get; set; }

    [JsonPropertyName("incumbent_challenge_full")]
    public string? IncumbentChallengeFull { get; set; }

    [JsonPropertyName("principal_committees")]
    public List<FecCommittee>? PrincipalCommittees { get; set; }
}

public class FecCommittee
{
    [JsonPropertyName("committee_id")]
    public string? CommitteeId { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }
}
