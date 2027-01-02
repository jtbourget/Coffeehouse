using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Coffeehouse.Api.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Reads the Oklahoma State Election Board's list of elections: every contested race and proposition on the next election's
/// ballots, by county and by the school district, city, town or county that holds it. Candidates who ran unopposed aren't
/// listed, because they are elected without appearing on the ballot. The whole state is read at once, so nothing about the
/// voter is sent.
/// </summary>
public class OklahomaElections : ILocalElectionSource
{
    public const string NextElectionPage = "https://oklahoma.gov/elections/elections-results/next-election.html";
    public const string ListUrl = "https://hosting.okelections.gov/electionlist.html";
    public const string VoterPortal = "https://oklahoma.gov/elections/ovp.html";
    private const string CacheKey = "oklahoma_elections";

    /// <summary>A race or proposition as listed.</summary>
    /// <param name="County">The county it is listed under; a district in several counties is listed under each.</param>
    /// <param name="Entity">Who holds it, such as "HINTON PUBLIC SCHOOLS" or "CITY OF YUKON".</param>
    /// <param name="Contest">"BOARD MEMBER - OFFICE NO. 2", "MAYOR", "PROPOSITION NO. 1".</param>
    public record Listing(string County, string Entity, string Contest, List<string> Candidates);

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<OklahomaElections> _logger;

    public OklahomaElections(HttpClient httpClient, IMemoryCache cache, ILogger<OklahomaElections> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    public string State => "OK";

    public string Source => BallotSources.Oklahoma;

    public async Task<List<LocalElection>> GetUpcomingAsync(DateTime today)
    {
        if (!_cache.TryGetValue(CacheKey, out List<LocalElection>? elections) || elections == null)
        {
            var read = await ReadAsync();
            elections = read ?? [];
            // After a failure, wait a little so every ballot isn't slowed down.
            _cache.Set(CacheKey, elections, read == null ? TimeSpan.FromMinutes(5) : TimeSpan.FromHours(6));
        }
        return elections.Where(e => e.Date >= today.Date).ToList();
    }

    /// <summary>Returns the next election, none if there is no list, or null if it could not be read.</summary>
    private async Task<List<LocalElection>?> ReadAsync()
    {
        try
        {
            var next = await _httpClient.GetStringAsync(NextElectionPage);
            var list = await _httpClient.GetStringAsync(ListUrl);
            if (ElectionDate(next, list) is not { } date)
            {
                _logger.LogInformation("Oklahoma's list of elections doesn't match the next election's date.");
                return [];
            }
            return [ToElection(date, ReadList(list))];
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Could not read Oklahoma's list of elections.");
            return null;
        }
    }

    /// <summary>
    /// The list's title gives the month and year ("FEBRUARY / 2027"), and the next election page links to it with the day
    /// ("February 9 Election"). Null if they don't agree, such as while the list is being replaced.
    /// </summary>
    public static DateTime? ElectionDate(string nextElectionPage, string list)
    {
        var title = Regex.Match(list, @"<title>\s*([A-Za-z]+)\s*/\s*(\d{4})", RegexOptions.IgnoreCase);
        var link = Regex.Match(nextElectionPage, @"electionlist\.html[^>]*>\s*(?:<[^>]+>\s*)*([A-Za-z]+)\s+(\d{1,2})\s+Election", RegexOptions.IgnoreCase);
        if (!title.Success || !link.Success || !title.Groups[1].Value.Equals(link.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) return null;
        return DateTime.TryParseExact($"{link.Groups[1].Value} {link.Groups[2].Value} {title.Groups[2].Value}", "MMMM d yyyy",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
    }

    /// <summary>
    /// Reads the list. Each row is a table whose number of empty cells gives its level: one for who holds the election, two for
    /// a race or proposition, three for a candidate. Counties are anchors such as &lt;A NAME=03&gt;ATOKA&lt;/A&gt;.
    /// </summary>
    public static List<Listing> ReadList(string html)
    {
        var listings = new List<Listing>();
        string county = "", entity = "";
        foreach (Match m in Regex.Matches(html,
                     @"<A NAME=\d+>([^<]*)</A>|<TABLE[^>]*>\s*<TR>\s*((?:<TD WIDTH=10>\s*</TD>\s*)+)<TD WIDTH=\d+>(.*?)</TD>\s*</TR>\s*</TABLE>",
                     RegexOptions.IgnoreCase | RegexOptions.Singleline))
        {
            if (m.Groups[1].Success)
            {
                county = Clean(m.Groups[1].Value);
                continue;
            }
            var level = Regex.Matches(m.Groups[2].Value, "<TD", RegexOptions.IgnoreCase).Count;
            var text = Clean(Regex.Replace(m.Groups[3].Value, "<[^>]+>", ""));
            if (text.Length == 0) continue;
            switch (level)
            {
                case 1:
                    entity = text;
                    break;
                case 2:
                    listings.Add(new Listing(county, entity, text, []));
                    break;
                case 3 when listings.Count > 0:
                    listings[^1].Candidates.Add(text);
                    break;
            }
        }
        return listings;
    }

    public static LocalElection ToElection(DateTime date, List<Listing> listings)
    {
        var races = new List<LocalRace>();
        var questions = new List<LocalQuestion>();
        foreach (var listing in listings)
        {
            if (IsProposition(listing.Contest))
            {
                if (EntityArea(listing.Entity) is not { } area) continue;
                var title = $"{OfficeNames.Display(listing.Entity)} {OfficeNames.Display(listing.Contest)}";
                // A district in several counties is listed under each.
                if (questions.Any(q => q.Title == title && q.AreaId == area)) continue;
                questions.Add(new LocalQuestion(title, "The question's wording is on your sample ballot in the OK Voter Portal.", area, VoterPortal));
                continue;
            }

            if (Race(listing.Entity, listing.Contest) is not { } race) continue;
            var candidates = listing.Candidates.Select(c => new LocalCandidate(CandidateName(c), "")).ToList();
            if (races.FirstOrDefault(r => r.Office == race.Office && r.AreaId == race.Area) is { } same)
            {
                same.Candidates.AddRange(candidates.Where(c => !same.Candidates.Contains(c)));
            }
            else
            {
                races.Add(new LocalRace(race.Office, race.Area, candidates.Distinct().ToList()));
            }
        }
        return new LocalElection($"{date.ToString("MMMM yyyy", CultureInfo.InvariantCulture)} Oklahoma Election", date, races, questions);
    }

    private static bool IsProposition(string contest) => Regex.IsMatch(contest, @"^(PROPOSITION|QUESTION|STATE QUESTION)\b", RegexOptions.IgnoreCase);

    /// <summary>The area that votes on everything an entity holds as a whole: a school district, city, town or county.</summary>
    public static string? EntityArea(string entity)
    {
        if (OklahomaAreas.PlaceCode(entity) is { } place) return OklahomaAreas.City(place);
        var county = Regex.Match(entity, @"^(.+?) COUNTY( QUESTIONS)?$", RegexOptions.IgnoreCase);
        if (county.Success) return OklahomaAreas.ForCounty(county.Groups[1].Value);
        if (Regex.IsMatch(entity, @"\bSCHOOL|\bPS$", RegexOptions.IgnoreCase) && OklahomaAreas.SchoolCode(entity) is { } school)
            return OklahomaAreas.School(school);
        // Technology centers, fire and EMS districts have no map.
        return null;
    }

    /// <summary>A race's name and the area that votes on it, or null if the area isn't known.</summary>
    public static (string Office, string Area)? Race(string entity, string contest)
    {
        var unexpired = Regex.IsMatch(contest, @"\(Unexpired[^)]*\)", RegexOptions.IgnoreCase);
        var text = Clean(Regex.Replace(contest, @"\(Unexpired[^)]*\)", "", RegexOptions.IgnoreCase));
        var suffix = unexpired ? " (unexpired term)" : "";

        // Legislative seats and statewide offices, in case a list has them.
        var senate = Regex.Match(text, @"^STATE SENAT(OR|E),? DISTRICT (\d+)$", RegexOptions.IgnoreCase);
        if (senate.Success && StateRaces.Senate("OK", senate.Groups[2].Value) is { } s) return (s.Office + suffix, s.Area);
        var house = Regex.Match(text, @"^STATE REPRESENTATIVE,? DISTRICT (\d+)$", RegexOptions.IgnoreCase);
        if (house.Success && StateRaces.House("OK", house.Groups[1].Value) is { } h) return (h.Office + suffix, h.Area);

        // "BOARD MEMBER - OFFICE NO. 2" or "COUNCILMEMBER - COUNCILMEMBER, WARD 5": the kind of seat, then which one.
        var parts = text.Split(" - ", 2);
        var kind = parts[0];
        var detail = parts.Length > 1 ? parts[1] : parts[0];
        var ward = Number(detail, @"\bWARD\s*(?:NO\.?\s*)?(\d+)|\b(\d+)(?:ST|ND|RD|TH)? WARD\b");
        var office = Number(detail, @"\bOFFICE\s*(?:NO\.?|NUMBER)?\s*(\d+)");
        var seatNumber = office == null ? Number(detail, @"\bNO\.?\s*(\d+)") : null;
        var atLarge = Regex.IsMatch(detail, @"\bAT[\s-]*LARGE\b", RegexOptions.IgnoreCase);
        if (Regex.IsMatch(detail, @"\bDISTRICT\b", RegexOptions.IgnoreCase) && ward == null && office == null) return null;

        var title = Clean(Regex.Replace(detail,
            @"\bWARD\s*(NO\.?\s*)?\d+|\b\d+(ST|ND|RD|TH)? WARD\b|\bOFFICE\s*(NO\.?|NUMBER)?\s*\d+|\bNO\.?\s*\d+|\bAT[\s-]*LARGE\b|,", " ",
            RegexOptions.IgnoreCase));
        if (title.Length == 0) title = kind;
        var name = $"{OfficeNames.Display(entity)} {OfficeNames.Display(title)}"
            + (ward is { } w ? $", Ward {w}" : "")
            + (office is { } o ? $", Office No. {o}" : "")
            + (seatNumber is { } n ? $", No. {n}" : "")
            + (atLarge ? ", At Large" : "")
            + suffix;

        if (OklahomaAreas.PlaceCode(entity) is { } place)
        {
            var numbered = ward ?? seatNumber;
            if (numbered == null) return (name, OklahomaAreas.City(place));
            return OklahomaAreas.ElectsByWard(place) switch
            {
                true when ward != null => (name, OklahomaAreas.CityWard(place, ward.Value)),
                false => (name, OklahomaAreas.City(place)),
                // Seats of a city whose wards aren't on the map.
                _ => null
            };
        }

        if (Regex.IsMatch(entity, @"\bSCHOOL|\bPS$", RegexOptions.IgnoreCase) && OklahomaAreas.SchoolCode(entity) is { } school)
        {
            // Zones of districts where the whole district votes only say where members live.
            return office != null && OklahomaAreas.IsZoned(school)
                ? (name, OklahomaAreas.SchoolZone(school, office.Value))
                : (name, OklahomaAreas.School(school));
        }

        // County offices elected by the whole county; commissioner districts have no map.
        var county = Regex.Match(entity, @"^(.+?) COUNTY$", RegexOptions.IgnoreCase);
        if (county.Success && ward == null && seatNumber == null && office == null) return OklahomaAreas.ForCounty(county.Groups[1].Value) is { } c ? (name, c) : null;
        return null;
    }

    /// <summary>
    /// The list gives names in capitals, except for a few such as "SAMANTHA McGEE" or "BRANDI StCLAIR": each word in capitals
    /// becomes title case, and the capitals after a prefix such as "Mc" or "St" do too.
    /// </summary>
    public static string CandidateName(string name) => string.Join(" ", Clean(name).Split(' ').Select(word =>
    {
        var prefix = Regex.Match(word, @"^([A-Z][a-z]+)([A-Z][A-Z'-]+)$");
        if (prefix.Success) return prefix.Groups[1].Value + OfficeNames.WithoutCapitals(prefix.Groups[2].Value);
        var cased = word.Any(char.IsLower) ? word : OfficeNames.WithoutCapitals(word);
        return Regex.Replace(cased, @"^O'([a-z])", m => "O'" + m.Groups[1].Value.ToUpperInvariant());
    }));

    private static int? Number(string text, string pattern)
    {
        var match = Regex.Match(text, pattern, RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        var value = match.Groups.Values.Skip(1).FirstOrDefault(g => g.Success)?.Value;
        return int.TryParse(value, out var number) ? number : null;
    }

    private static string Clean(string value) => Regex.Replace(WebUtility.HtmlDecode(value).Replace(' ', ' '), @"\s+", " ").Trim();
}
