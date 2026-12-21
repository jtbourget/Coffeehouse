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
/// Adds photos matched by FEC candidate ID (see <see cref="CandidatePhotos"/>).
/// </summary>
public class FecCandidateService
{
    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<FecCandidateService> _logger;
    private readonly string _apiKey;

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
            _logger.LogDebug("Returning cached FEC House candidates.");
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
            _logger.LogDebug("Returning cached FEC Senate candidates.");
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
            _logger.LogDebug("Returning cached FEC Presidential candidates.");
            return cached;
        }

        var url = $"https://api.open.fec.gov/v1/candidates/totals/?api_key={_apiKey}&election_year={electionYear}&office=P&is_active_candidate=true&sort=-receipts&sort_nulls_last=true&per_page=50";

        var result = await FetchCandidatesFromFecAsync(url, "US", "President of the United States", electionYear);
        return CacheUnlessFailed(cacheKey, result);
    }

    /// <summary>
    /// Looks up one candidate by FEC candidate ID, such as H8WI01234. Returns null if the FEC has no such candidate.
    /// </summary>
    /// <exception cref="HttpRequestException">The FEC couldn't be reached.</exception>
    public async Task<FecCandidateResult?> GetCandidateByIdAsync(string candidateId)
    {
        var id = candidateId.Trim().ToUpperInvariant();
        var cacheKey = $"fec_candidate_{id}";
        if (_cache.TryGetValue(cacheKey, out FecCandidateResult? cached)) return cached;

        var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.open.fec.gov/v1/candidate/{Uri.EscapeDataString(id)}/?api_key={_apiKey}");
        request.Headers.Add("User-Agent", "CoffeehouseCivicApp/1.0");
        using var response = await _httpClient.SendAsync(request);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"The FEC answered {(int)response.StatusCode}.");

        var doc = JsonSerializer.Deserialize<FecCandidateResponse>(await response.Content.ReadAsStringAsync(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        var result = doc?.Results?.FirstOrDefault(r => string.Equals(r.CandidateId, id, StringComparison.OrdinalIgnoreCase));
        _cache.Set(cacheKey, result, TimeSpan.FromHours(6));
        return result;
    }

    /// <summary>
    /// Queries the FEC API and transforms results into normalized CandidateInfo objects. Returns null if the request failed.
    /// </summary>
    private async Task<List<CandidateInfo>?> FetchCandidatesFromFecAsync(string url, string state, string officeLabel, string electionYear)
    {
        var candidateList = new List<CandidateInfo>();

        try
        {
            _logger.LogInformation("Querying FEC API for {Year} candidates.", electionYear);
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

                    var photo = CandidatePhotos.Find(fec.CandidateId);

                    // Build biographical summary
                    var statusDesc = isIncumbent ? "Incumbent candidate" : "Candidate";
                    var bio = $"{statusDesc} for {officeLabel} in the {electionYear} election, filed with the Federal Election Commission (FEC ID: {fec.CandidateId}). Party: {cleanParty}.";

                    candidateList.Add(new CandidateInfo
                    {
                        FecCandidateId = fec.CandidateId ?? string.Empty,
                        Name = cleanName,
                        Party = cleanParty,
                        PhotoUrl = photo?.Url ?? string.Empty,
                        PhotoCredit = photo?.Credit ?? string.Empty,
                        PhotoSourceUrl = photo?.SourceUrl ?? string.Empty,
                        Bio = bio,
                        IsIncumbent = isIncumbent,
                        Office = fec.OfficeFull ?? officeLabel,
                        State = fec.State ?? state,
                        District = fec.District ?? string.Empty,
                        CampaignCommittee = fec.PrincipalCommittees?.FirstOrDefault()?.Name ?? string.Empty
                    });
                }
            }

            _logger.LogInformation("FEC API retrieved {Count} candidates.", candidateList.Count);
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
                    PhotoCredit = fec.PhotoCredit,
                    PhotoSourceUrl = fec.PhotoSourceUrl,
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
                    existing.PhotoCredit = fec.PhotoCredit;
                    existing.PhotoSourceUrl = fec.PhotoSourceUrl;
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
    public string PhotoCredit { get; set; } = string.Empty;
    public string PhotoSourceUrl { get; set; } = string.Empty;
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
