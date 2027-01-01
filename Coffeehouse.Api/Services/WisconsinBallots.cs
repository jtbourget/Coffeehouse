using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Coffeehouse.Api.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Reads the sample ballot the Wisconsin Elections Commission shows on MyVote Wisconsin for an address: every contest and
/// referendum, from statewide down to the town, as clerks enter them. The Commission's candidate lists can't be read instead,
/// because elections.wi.gov turns away programs with a browser check. The voter's street, city and ZIP code are sent.
/// </summary>
public class WisconsinBallots : IAddressBallotSource
{
    private const string LookupUrl = "https://myvote.wi.gov/DesktopModules/GabMyVoteModules/api/WhereDoIVote/SearchPollingPlace";
    public const string BallotPage = "https://myvote.wi.gov/en-us/Whats-On-My-Ballot";

    /// <summary>MyVote's code for a sample ballot lookup.</summary>
    private const int SampleBallotModule = 3;

    private static readonly Dictionary<string, string> StatewideOffices = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Governor"] = "Governor",
        ["Lieutenant Governor"] = "Lieutenant Governor",
        ["Attorney General"] = "Attorney General",
        ["Secretary of State"] = "Secretary of State",
        ["State Treasurer"] = "State Treasurer",
        ["State Superintendent of Public Instruction"] = "State Superintendent of Public Instruction",
        ["Justice of the Supreme Court"] = "Supreme Court Justice",
        ["Supreme Court Justice"] = "Supreme Court Justice"
    };

    private static readonly JsonSerializerOptions ExactNames = new();

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<WisconsinBallots> _logger;

    public WisconsinBallots(HttpClient httpClient, IMemoryCache cache, ILogger<WisconsinBallots> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    public string State => "WI";

    public string Source => BallotSources.WisconsinMyVote;

    public async Task<AddressBallot?> GetForAddressAsync(UserAddress address, DateTime today)
    {
        var (street, unit) = SplitUnit(address.Street);
        // The key is a hash so the cache doesn't hold addresses.
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{street}|{unit}|{address.City}|{address.ZipCode}".Trim().ToUpperInvariant()));
        var cacheKey = $"wisconsin_ballot_{Convert.ToHexString(hash)}";
        if (_cache.TryGetValue(cacheKey, out AddressBallot? cached) && cached != null) return Upcoming(cached, today);

        var ballot = await ReadAsync(street, unit, address);
        // Clerks add and correct ballots until Election Day, and one ballot needs the same lookup several times.
        if (ballot != null) _cache.Set(cacheKey, ballot, TimeSpan.FromHours(1));
        return ballot == null ? null : Upcoming(ballot, today);
    }

    private static AddressBallot Upcoming(AddressBallot ballot, DateTime today) =>
        ballot with { Elections = ballot.Elections.Where(e => e.Date >= today.Date).ToList() };

    private async Task<AddressBallot?> ReadAsync(string street, string? unit, UserAddress address)
    {
        try
        {
            // The same request the search button on MyVote's ballot page sends.
            // MyVote's own names, as its page sends them.
            using var response = await _httpClient.PostAsJsonAsync(LookupUrl, new
            {
                addressLine = street,
                unit,
                city = address.City.Trim(),
                zip = string.IsNullOrWhiteSpace(address.ZipCode) ? null : address.ZipCode.Trim(),
                AppModule = SampleBallotModule
            }, ExactNames);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("MyVote Wisconsin returned {Status}.", (int)response.StatusCode);
                return null;
            }
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return Read(document.RootElement);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Could not read the ballot from MyVote Wisconsin.");
            return null;
        }
    }

    /// <summary>Reads MyVote's answer, or returns null if it didn't find the address.</summary>
    internal static AddressBallot? Read(JsonElement root)
    {
        if (!root.TryGetProperty("Data", out var data) || data.ValueKind != JsonValueKind.Object) return null;
        if (Child(data, "address") is not { } address) return null;
        if (!string.Equals(Text(Child(address, "addressStatus"), "optionSetname"), "Valid", StringComparison.OrdinalIgnoreCase)) return null;

        // Addresses with the same set of districts have the same ballot.
        if (!Guid.TryParse(Text(Child(address, "districtCombo"), "districtComboId"), out var combo) || combo == Guid.Empty) return null;
        var area = LocalAreas.WisconsinBallot(combo);

        if (Child(data, "sampleBallot") is not { } ballot) return new AddressBallot(area, []);
        var date = ElectionDate(Text(ballot, "electionDate"));
        if (date == null) return new AddressBallot(area, []);

        var primary = ballot.TryGetProperty("isPartisanPrimary", out var p) && p.ValueKind == JsonValueKind.True;
        var candidates = Values(ballot, "contestCandidates")
            .Where(c => !(c.TryGetProperty("isWriteIn", out var w) && w.ValueKind == JsonValueKind.True))
            .Select(c => (Contest: Text(c, "contestID"), Name: Clean(Text(c, "candidateName")), Party: Clean(Text(c, "party"))))
            .Where(c => c.Name.Length > 0)
            .ToList();

        var races = new List<LocalRace>();
        foreach (var contest in Values(ballot, "contests"))
        {
            var description = Clean(Text(contest, "contestDescription"));
            if (Race(description, area) is not { } race) continue;
            var party = Clean(Text(contest, "party"));
            var office = primary && party.Length > 0 ? PrimaryCalendar.OfficeName(race.Office, party) : race.Office;
            var id = Text(contest, "contestID");
            var people = candidates.Where(c => c.Contest == id).Select(c => new LocalCandidate(c.Name, c.Party));

            // A contest listed twice is one race.
            if (races.FirstOrDefault(r => r.Office == office && r.AreaId == race.Area) is { } same)
            {
                same.Candidates.AddRange(people.Where(c => !same.Candidates.Contains(c)));
            }
            else
            {
                races.Add(new LocalRace(office, race.Area, people.Distinct().ToList()));
            }
        }

        var questions = new List<LocalQuestion>();
        foreach (var referendum in Values(ballot, "referendums"))
        {
            var description = Clean(Text(referendum, "contestDescription"));
            var text = Clean(Text(referendum, "issueText"));
            if (description.Length == 0 && text.Length == 0) continue;
            // School referendums come from the Department of Public Instruction, which lists every one.
            if (Regex.IsMatch(description, @"\bSchool District\b", RegexOptions.IgnoreCase)) continue;

            var statewide = IsStatewide(description);
            var title = statewide ? $"Wisconsin, {description}" : description.Length > 0 ? description : "Referendum";
            var questionArea = statewide ? StateHelper.DivisionId("WI") : area;
            var unique = title;
            for (var n = 2; questions.Any(q => q.Title == unique && q.AreaId == questionArea); n++) unique = $"{title} ({n})";
            questions.Add(new LocalQuestion(unique, text, questionArea, BallotPage));
        }

        var name = WisconsinSchoolReferendums.ElectionName(date.Value);
        return new AddressBallot(area, [new LocalElection(name, date.Value, races, questions)]);
    }

    /// <summary>
    /// Where a contest is stored: statewide and legislative races go in the state's areas, so every source updates the same
    /// race, and the rest in the ballot's own area. Federal races are left out, because they come from the FEC.
    /// </summary>
    public static (string Office, string Area)? Race(string description, string area)
    {
        if (description.Length == 0) return null;
        if (Regex.IsMatch(description, @"^(President|Vice President|United States|U\.\s?S\.|US\s|Representative in Congress|Congressional)",
                RegexOptions.IgnoreCase))
            return null;

        var office = Regex.Replace(description, @"\s+", " ");
        if (StatewideOffices.TryGetValue(office, out var statewide)) return StateRaces.Statewide("WI", statewide);
        if (Regex.IsMatch(office, @"^Governor\s*(/|and|&)\s*Lieutenant Governor$", RegexOptions.IgnoreCase))
            return StateRaces.Statewide("WI", "Governor and Lieutenant Governor");

        var senate = Regex.Match(office, @"^State Senat(or|e),? District (\d+)$", RegexOptions.IgnoreCase);
        if (senate.Success) return StateRaces.Senate("WI", senate.Groups[2].Value);
        var assembly = Regex.Match(office, @"^(Representative to the Assembly|State Assembly|Assembly),? District (\d+)$", RegexOptions.IgnoreCase);
        if (assembly.Success) return StateRaces.House("WI", assembly.Groups[2].Value);

        return (office, area);
    }

    private static bool IsStatewide(string description) =>
        Regex.IsMatch(description, @"^(State|Statewide|Constitutional)\b|\bConstitutional Amendment\b", RegexOptions.IgnoreCase);

    /// <summary>"2027-04-06T05:00:00Z" is midnight in Wisconsin on April 6.</summary>
    private static DateTime? ElectionDate(string value) =>
        value.Length >= 10 && DateTime.TryParseExact(value[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

    /// <summary>Separates an apartment or unit from the street, as MyVote asks for them apart.</summary>
    public static (string Street, string? Unit) SplitUnit(string street)
    {
        var match = Regex.Match(street.Trim(), @"^(\S+\s.*?)[,\s]+(?:apt|apartment|unit|ste|suite|#)\.?\s*#?\s*([A-Za-z0-9-]+)$", RegexOptions.IgnoreCase);
        return match.Success && match.Groups[1].Value.Length > 0 ? (match.Groups[1].Value.Trim(), match.Groups[2].Value) : (street.Trim(), null);
    }

    private static JsonElement? Child(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var child) && child.ValueKind == JsonValueKind.Object
            ? child
            : null;

    private static string Text(JsonElement? element, string name) =>
        element is { ValueKind: JsonValueKind.Object } e && e.TryGetProperty(name, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.String => value.GetString() ?? "",
                JsonValueKind.Number => value.GetRawText(),
                _ => ""
            }
            : "";

    /// <summary>The items of a list, which MyVote sends as { "$values": [...] }.</summary>
    private static IEnumerable<JsonElement> Values(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var list)) return [];
        if (list.ValueKind == JsonValueKind.Object && list.TryGetProperty("$values", out var values)) list = values;
        return list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.Object).ToList() : [];
    }

    private static string Clean(string value) => Regex.Replace(value, @"\s+", " ").Trim();
}
