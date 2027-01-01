using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Coffeehouse.Api.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Reads the West Virginia Secretary of State's candidate listing (candidates.wvsos.gov), which has every candidate who filed
/// with the state or a county clerk. Kept: statewide offices and the state's appeals courts, the State Senate and House of
/// Delegates, and county offices: county commission, board of education, magistrate, conservation district supervisor and the
/// rest of a county officer's term. Each county office is elected by the voters of the whole county; magisterial districts and
/// magistrate divisions only say where candidates live or which seat they seek. Federal offices come from the FEC; party
/// committees, circuit and family judges (by judicial circuit) and city offices are left out. Everything is read for the whole
/// state, so nothing about the voter is sent.
/// </summary>
public class WestVirginiaElections : ILocalElectionSource
{
    private const string Candidates = "https://candidates.wvsos.gov/candidate-web-api/candidates";
    private const string CacheKey = "west_virginia_elections";
    private const int PageSize = 1000;

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<WestVirginiaElections> _logger;

    public WestVirginiaElections(HttpClient httpClient, IMemoryCache cache, ILogger<WestVirginiaElections> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    public string State => "WV";

    public string Source => BallotSources.WestVirginia;

    /// <summary>Offices of the county, by the start of their name in the listing. Others are state, federal, party or city offices.</summary>
    private static readonly string[] CountyOffices =
    [
        "COUNTY COMMISSION", "BOARD OF EDUCATION", "MAGISTRATE", "CONSERVATION DISTRICT SUPERVISOR", "COUNTY CLERK", "CIRCUIT CLERK",
        "PROSECUTING ATTORNEY", "ASSESSOR", "SHERIFF", "SURVEYOR"
    ];

    /// <summary>Elected without a party, at the primary election: the voters' only choice, not a party's nomination.</summary>
    private static readonly string[] Nonpartisan = ["BOARD OF EDUCATION", "MAGISTRATE", "CONSERVATION DISTRICT SUPERVISOR"];

    /// <summary>Offices the listing calls "STATEWIDE", by the start of their name, and the name shown. Judges are nonpartisan.</summary>
    private static readonly (Regex Office, string Name, bool Nonpartisan)[] StatewideOffices =
    [
        (new(@"^GOVERNOR\b"), "Governor", false),
        (new(@"^SECRETARY OF STATE\b"), "Secretary of State", false),
        (new(@"^(STATE )?AUDITOR\b"), "State Auditor", false),
        (new(@"^(STATE )?TREASURER\b"), "State Treasurer", false),
        (new(@"^COMMISSIONER OF AGRICULTURE\b"), "Commissioner of Agriculture", false),
        (new(@"^ATTORNEY GENERAL\b"), "Attorney General", false),
        (new(@"^JUSTICE OF (THE )?SUPREME COURT OF APPEALS\b"), "Justice of the Supreme Court of Appeals", true),
        (new(@"^JUDGE OF THE INTERMEDIATE COURT OF APPEALS\b"), "Judge of the Intermediate Court of Appeals", true)
    ];

    public async Task<List<LocalElection>> GetUpcomingAsync(DateTime today)
    {
        if (!_cache.TryGetValue(CacheKey, out List<LocalElection>? elections) || elections == null)
        {
            try
            {
                elections = ToElections(await ReadAllAsync());
                // Candidates can file and withdraw until shortly before Election Day.
                _cache.Set(CacheKey, elections, TimeSpan.FromHours(6));
            }
            catch (Exception ex)
            {
                // The listing can be down or change shape. Returning no elections keeps what is stored, and waiting a little
                // before trying again keeps every ballot from being slowed down.
                _logger.LogWarning(ex, "Could not read West Virginia's candidate listing.");
                elections = new List<LocalElection>();
                _cache.Set(CacheKey, elections, TimeSpan.FromMinutes(5));
            }
        }
        return elections.Where(e => e.Date >= today).ToList();
    }

    private async Task<List<Candidate>> ReadAllAsync()
    {
        var all = new List<Candidate>();
        for (var page = 0; ; page++)
        {
            // "R" asks for the candidates on the ballot; write-in candidates are listed apart.
            using var response = await _httpClient.PostAsJsonAsync(Candidates, new { page, size = PageSize, candidateType = "R" });
            response.EnsureSuccessStatusCode();
            var listing = await response.Content.ReadFromJsonAsync<Listing>()
                ?? throw new InvalidDataException("The candidate listing was empty.");
            if (listing.Data?.Candidates is not { } candidates || listing.Meta is not { } meta)
                throw new InvalidDataException("The candidate listing has no candidates.");
            all.AddRange(candidates);
            if (meta.Last || candidates.Count == 0 || page + 1 >= meta.TotalPages) break;
        }
        return all;
    }

    private static List<LocalElection> ToElections(List<Candidate> candidates)
    {
        var elections = new List<LocalElection>();
        foreach (var election in candidates.GroupBy(c => (c.ElectionName, c.ElectionDate, c.ElectionType)))
        {
            if (!DateTime.TryParseExact(election.Key.ElectionDate, "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
            var primary = string.Equals(election.Key.ElectionType, "PRIMARY", StringComparison.OrdinalIgnoreCase);
            var races = new Dictionary<(string Office, string Area), List<LocalCandidate>>();
            foreach (var candidate in election)
            {
                if (Race(candidate, primary) is not { } race) continue;
                if (!races.TryGetValue(race, out var list)) races[race] = list = new List<LocalCandidate>();
                var person = new LocalCandidate(PersonName(candidate.BallotName), PartyName(candidate.Party));
                if (person.Name != "" && !list.Contains(person)) list.Add(person);
            }
            if (races.Count == 0) continue;

            var name = primary ? $"{date.Year} West Virginia Primary Election"
                : string.Equals(election.Key.ElectionType, "GENERAL", StringComparison.OrdinalIgnoreCase) ? $"{date.Year} West Virginia General Election"
                : $"{date.ToString("MMMM yyyy", CultureInfo.InvariantCulture)} West Virginia Special Election";
            elections.Add(new LocalElection(name, date, races.Select(r => new LocalRace(r.Key.Office, r.Key.Area, r.Value)).ToList(), []));
        }
        return elections.OrderBy(e => e.Date).ToList();
    }

    /// <summary>The race's office and area, or null for an office that isn't kept.</summary>
    private static (string Office, string Area)? Race(Candidate candidate, bool primary)
    {
        if (StateRace(candidate.OfficeName, candidate.OfficeDescription) is { } state)
        {
            return primary && !state.Nonpartisan ? (PrimaryCalendar.OfficeName(state.Office, PartyName(candidate.Party)), state.Area) : (state.Office, state.Area);
        }

        var office = Regex.Replace(candidate.OfficeName ?? "", @"\s+", " ").Trim();
        var unexpired = Regex.IsMatch(office, @"\s*-\s*UNEXPIRED$", RegexOptions.IgnoreCase);
        office = Regex.Replace(office, @"\s*-\s*UNEXPIRED$", "", RegexOptions.IgnoreCase);
        if (!CountyOffices.Any(o => office.Equals(o, StringComparison.OrdinalIgnoreCase))) return null;
        // For a county office, the listing gives the county where a town would be.
        if (WestVirginiaAreas.ForCounty(candidate.TownName) is not { } area) return null;

        // "Kanawha County Board of Education", but "Kanawha County Commission".
        var county = OfficeNames.WithoutCapitals(candidate.TownName!);
        var name = OfficeNames.WithoutCapitals(office);
        var title = name.StartsWith("County ", StringComparison.Ordinal) ? $"{county} {name}" : $"{county} County {name}";
        // Each magistrate is elected to a numbered division of the county.
        if (office.Equals("MAGISTRATE", StringComparison.OrdinalIgnoreCase) && candidate.DivisionNumber is { } division && division.Trim() != "")
            title += $", Division {division.Trim().TrimStart('0')}";
        if (unexpired) title += " (unexpired term)";
        if (primary && !Nonpartisan.Contains(office, StringComparer.OrdinalIgnoreCase)) title = PrimaryCalendar.OfficeName(title, PartyName(candidate.Party));
        return (title, area);
    }

    /// <summary>
    /// A statewide or legislative office, such as "STATE SENATE - UNEXPIRED - DISTRICT 17" or "JUSTICE OF SUPREME COURT OF APPEALS
    /// (UNEXPIRED TERM) - DIVISION 1"; null for any other.
    /// </summary>
    public static (string Office, string Area, bool Nonpartisan)? StateRace(string? listed, string? description)
    {
        var office = Regex.Replace(listed ?? "", @"\s+", " ").Trim().ToUpperInvariant();
        var unexpired = office.Contains("UNEXPIRED");
        office = Regex.Replace(office, @"\s*(-\s*UNEXPIRED\b|\(UNEXPIRED TERM\))", "").Trim();
        var suffix = unexpired ? " (unexpired term)" : "";

        var district = Regex.Match(office, @"^(HOUSE OF DELEGATES|STATE SENATE) - DISTRICT (\d+)$");
        if (district.Success)
        {
            var seat = district.Groups[1].Value == "STATE SENATE" ? StateRaces.Senate("WV", district.Groups[2].Value) : StateRaces.House("WV", district.Groups[2].Value);
            return seat is { } s ? (s.Office + suffix, s.Area, false) : null;
        }
        if (!string.Equals(description?.Trim(), "STATEWIDE", StringComparison.OrdinalIgnoreCase)) return null;
        foreach (var (pattern, name, nonpartisan) in StatewideOffices)
        {
            if (!pattern.IsMatch(office)) continue;
            var division = Regex.Match(office, @"- DIVISION (\d+)$");
            var title = name + (division.Success ? $", Division {division.Groups[1].Value}" : "") + suffix;
            var race = StateRaces.Statewide("WV", title);
            return (race.Office, race.Area, nonpartisan);
        }
        return null;
    }

    /// <summary>Names are listed in capitals: "SAM O'NEIL MD" becomes "Sam O'Neil MD".</summary>
    private static string PersonName(string? name)
    {
        var person = OfficeNames.WithoutCapitals(name ?? "");
        person = Regex.Replace(person, @"\bO'([a-z])", m => "O'" + m.Groups[1].Value.ToUpperInvariant());
        return Regex.Replace(person, @"\b(Md|Dds|Phd|Cpa)$", m => m.Value == "Phd" ? "PhD" : m.Value.ToUpperInvariant());
    }

    private static string PartyName(string? party) => (party ?? "").Trim().ToUpperInvariant() switch
    {
        "" or "NON-PARTISAN" or "NONPARTISAN" => "Nonpartisan",
        "NO PARTY AFFILIATION" => "No Party Affiliation",
        "MOUNTAIN" => "Mountain Party",
        var name => PrimaryCalendar.PartyName(OfficeNames.WithoutCapitals(name))
    };

    private record Listing(ListingData? Data, ListingMeta? Meta);

    private record ListingData(List<Candidate>? Candidates);

    private record ListingMeta(bool Last, int TotalPages);

    private record Candidate(
        string? ElectionName,
        string? ElectionDate,
        string? ElectionType,
        string? OfficeName,
        [property: JsonPropertyName("partyDescription")] string? Party,
        [property: JsonPropertyName("candidateBallotName")] string? BallotName,
        string? TownName,
        string? DivisionNumber,
        string? OfficeDescription);
}
