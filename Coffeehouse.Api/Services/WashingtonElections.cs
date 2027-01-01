using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Coffeehouse.Api.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.VisualBasic.FileIO;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Reads the candidate list and the voters' guide that the Washington Secretary of State publishes for each election:
/// statewide offices, the Supreme Court, the Legislature, local offices, and state and local measures. Federal offices come
/// from the FEC. Everything is read for the whole state, so nothing about the voter is sent.
/// </summary>
public class WashingtonElections : ILocalElectionSource
{
    private const string BaseUrl = "https://voter.votewa.gov";
    private const string CacheKey = "washington_elections";
    private const int ParallelRequests = 8;

    private static readonly Lock Gate = new();

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<WashingtonElections> _logger;

    public WashingtonElections(HttpClient httpClient, IMemoryCache cache, ILogger<WashingtonElections> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    private record ListedElection(string Id, string Name, DateTime Date, string Kind);

    private record Guide(List<GuideCategory>? Categories);
    private record GuideCategory(string? CategoryCode, List<GuideRace>? Races);
    private record GuideRace(string RaceId);

    private record Measure(string? JurisdictionId, string? Jurisdiction, string? CountyCode, string? MeasureName, string? ShortDescription,
        string? BallotTitle, string? TextFor, string? TextAgainst);

    public string State => "WA";

    public string Source => BallotSources.Washington;

    /// <summary>
    /// How long a voter waits for the lists. Reading them can take half a minute, which is longer than the app waits for a ballot.
    /// </summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>
    /// Returns the elections, or none if they aren't read in time. Then the ballot has what is already stored, and the
    /// lists are ready soon after.
    /// </summary>
    public async Task<List<LocalElection>> GetUpcomingAsync(DateTime today)
    {
        Task<List<LocalElection>>? loading;
        lock (Gate)
        {
            if (!_cache.TryGetValue(CacheKey, out loading) || loading == null)
            {
                loading = Task.Run(() => LoadAsync(today));
                _cache.Set(CacheKey, loading);
            }
        }
        if (await Task.WhenAny(loading, Task.Delay(Patience)) != loading) return new();
        return (await loading).Where(e => e.Date >= today).ToList();
    }

    private async Task<List<LocalElection>> LoadAsync(DateTime today)
    {
        var (elections, succeeded) = await ReadAsync(today);
        lock (Gate)
        {
            // Candidates can change until Election Day. After a failure, wait a little so every ballot isn't slowed down.
            _cache.Set(CacheKey, Task.FromResult(elections), succeeded ? TimeSpan.FromHours(6) : TimeSpan.FromMinutes(5));
        }
        return elections;
    }

    private async Task<(List<LocalElection> Elections, bool Succeeded)> ReadAsync(DateTime today)
    {
        var elections = new List<LocalElection>();
        List<ListedElection> listed;
        try
        {
            listed = ReadElectionList(await _httpClient.GetStringAsync($"{BaseUrl}/CandidateList.aspx"));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read Washington's list of elections.");
            return (elections, false);
        }

        var succeeded = true;
        // Two elections can be on the same day, and stored races are replaced by day.
        foreach (var day in listed.Where(e => e.Date >= today).GroupBy(e => e.Date).OrderBy(g => g.Key))
        {
            try
            {
                var races = new List<LocalRace>();
                var questions = new List<LocalQuestion>();
                foreach (var election in day)
                {
                    races.AddRange(await ReadRacesAsync(election));
                    questions.AddRange(await ReadQuestionsAsync(election));
                }
                if (races.Count == 0 && questions.Count == 0) continue;
                elections.Add(new LocalElection(ElectionName(day.First()), day.Key, races, questions.DistinctBy(q => (q.Title, q.AreaId)).ToList()));
            }
            catch (Exception ex)
            {
                // The pages can be unreadable in many ways. Anything already stored for that day is kept.
                _logger.LogWarning(ex, "Could not read Washington's election on {Date:yyyy-MM-dd}.", day.Key);
                succeeded = false;
            }
        }
        return (elections, succeeded);
    }

    /// <summary>Reads the choices in the page's list of elections, such as "GENERAL 2027 (11/02/2027) (General)".</summary>
    private static List<ListedElection> ReadElectionList(string page)
    {
        var elections = Regex.Matches(page, @"<option[^>]*value=""(\d+)""[^>]*>([^<(]+)\((\d{1,2}/\d{1,2}/\d{4})\)\s*\((\w+)\)")
            .Select(m => new ListedElection(m.Groups[1].Value, m.Groups[2].Value.Trim(),
                DateTime.ParseExact(m.Groups[3].Value, "M/d/yyyy", CultureInfo.InvariantCulture), m.Groups[4].Value))
            .ToList();
        return elections.Count > 0 ? elections : throw new InvalidDataException("The page has no list of elections.");
    }

    private static string ElectionName(ListedElection election) => election.Kind switch
    {
        "General" or "Primary" => $"{election.Date.Year} Washington {election.Kind} Election",
        _ => $"{election.Date.ToString("MMMM yyyy", CultureInfo.InvariantCulture)} Washington Special Election"
    };

    // --- Candidates ---

    private async Task<List<LocalRace>> ReadRacesAsync(ListedElection election)
    {
        var url = $"{BaseUrl}/CandidateList.aspx?e={election.Id}";
        var page = await _httpClient.GetStringAsync(url);
        if (page.Contains("No records to display")) return new();

        var form = ExportForm(page);
        // The list doesn't say which county a race is in unless it is asked for one county at a time.
        var lists = await InParallelAsync(WashingtonAreas.Counties.Keys, async county =>
            ReadCandidates(await ExportAsync($"{url}&c={county}", form), county, election.Kind == "Primary"));

        // A race that reaches into several counties is listed once for each.
        return lists.SelectMany(l => l).GroupBy(r => (r.Office, r.AreaId))
            .Select(g => new LocalRace(g.Key.Office, g.Key.AreaId, g.Select(r => r.Candidate).Distinct().ToList()))
            .ToList();
    }

    /// <summary>Returns what the page sends when its "Export to CSV" button is clicked.</summary>
    private static Dictionary<string, string> ExportForm(string page)
    {
        static string Attribute(string tag, string name) =>
            WebUtility.HtmlDecode(Regex.Match(tag, $@"\b{name}=""([^""]*)""").Groups[1].Value);

        var form = new Dictionary<string, string>();
        var inputs = Regex.Matches(page, "<input[^>]+>").Select(m => m.Value).ToList();
        foreach (var input in inputs.Where(i => Attribute(i, "type") is "hidden" or "text" or "" && Attribute(i, "name") != ""))
        {
            form.TryAdd(Attribute(input, "name"), Attribute(input, "value"));
        }
        var button = inputs.Select(i => Attribute(i, "name")).FirstOrDefault(n => n.EndsWith("ExportToCsvButton", StringComparison.Ordinal))
            ?? throw new InvalidDataException("The candidate list has no export button.");
        form[button] = " ";
        return form;
    }

    private async Task<string> ExportAsync(string url, Dictionary<string, string> form)
    {
        using var content = new FormUrlEncodedContent(form);
        using var response = await _httpClient.PostAsync(url, content);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }

    private static List<(string Office, string AreaId, LocalCandidate Candidate)> ReadCandidates(string csv, string county, bool primary)
    {
        using var parser = new TextFieldParser(new StringReader(csv.TrimStart('\uFEFF'))) { Delimiters = [","], HasFieldsEnclosedInQuotes = true };
        var header = parser.ReadFields() ?? [];
        // The file also has candidates' addresses, phone numbers and emails, which aren't read.
        int Column(string name) => Array.IndexOf(header, name) is var i and >= 0 ? i : throw new InvalidDataException($"The candidate list has no {name} column.");
        var (type, district, race, name) = (Column("District Type"), Column("District"), Column("Race"), Column("Name"));
        var (party, status, stage) = (Column("Party Preference"), Column("Status"), Column("Election Status"));

        var found = new List<(string, string, LocalCandidate)>();
        while (parser.ReadFields() is { } row)
        {
            // A race with one or two candidates skips the primary, and its candidates are only marked as on the general ballot.
            if (row[status] != "Active" || row[stage] != (primary ? "In Primary" : "In General")) continue;
            string office, area;
            if (WashingtonAreas.ForRace(row[type], row[district], county) is { } local)
            {
                (office, area) = (Office(row[type], row[district], row[race], WashingtonAreas.Counties[county].Name), local);
            }
            else if (StateRace(row[type], row[district], row[race]) is { } state) (office, area) = state;
            else continue;

            if (primary) office = PrimaryCalendar.OfficeName(office, null);
            found.Add((office, area, new LocalCandidate(Regex.Replace(row[name].Trim(), @"\s+", " "), PartyName(row[party]))));
        }
        return found;
    }

    /// <summary>
    /// A statewide, Supreme Court or Legislature race from its district type, district and race, such as "Statewide" "Statewide"
    /// "Lt. Governor" or "Legislative" "Legislative District 1" "State Representative Pos. 2"; null for any other.
    /// </summary>
    public static (string Office, string Area)? StateRace(string type, string district, string race)
    {
        type = type.Trim().ToUpperInvariant();
        race = Regex.Replace(race.Trim(), @"\s+", " ");
        if (type == "STATEWIDE")
        {
            return StateRaces.Statewide("WA", Regex.Replace(OfficeNames.Display(race), @"^Lt\.? ", "Lieutenant ", RegexOptions.IgnoreCase));
        }
        if (type == "JUDICIAL" && district.Trim().Equals("Supreme Court", StringComparison.OrdinalIgnoreCase)
            && Regex.Match(race, @"Position\s*#?\s*0*(\d+)", RegexOptions.IgnoreCase) is { Success: true } justice)
        {
            return StateRaces.Statewide("WA", $"Supreme Court Justice, Position {justice.Groups[1].Value}");
        }
        if (type != "LEGISLATIVE" || Regex.Match(district, @"(\d+)") is not { Success: true } number) return null;
        if (Regex.IsMatch(race, @"^State Senator\b", RegexOptions.IgnoreCase)) return StateRaces.Senate("WA", number.Value);
        if (Regex.Match(race, @"^State Representative,? Pos(?:ition|\.)?\s*(\d+)", RegexOptions.IgnoreCase) is { Success: true } position
            && StateRaces.House("WA", number.Value) is { } house)
        {
            // Each district elects two representatives, each to a numbered position.
            return ($"{house.Office}, Position {position.Groups[1].Value}", house.Area);
        }
        return null;
    }

    /// <summary>"CITY OF LACEY" and "COUNCIL POSITION 1" become "City of Lacey, Council Position 1".</summary>
    private static string Office(string type, string district, string race, string county)
    {
        district = OfficeNames.Display(district);
        race = OfficeNames.Display(race);
        if (type.Equals("Countywide", StringComparison.OrdinalIgnoreCase))
        {
            return $"{county} County {Regex.Replace(race, $"^({county} )?County ", "", RegexOptions.IgnoreCase)}";
        }
        district = Regex.Replace(district, "^County ", $"{county} County ", RegexOptions.IgnoreCase);
        if (Regex.IsMatch(district, "^Commissioner District|Electoral District$", RegexOptions.IgnoreCase)) district = $"{county} County {district}";
        return race.Contains(district, StringComparison.OrdinalIgnoreCase) ? race : $"{district}, {race}";
    }

    /// <summary>Candidates choose the words for the party they prefer.</summary>
    private static string PartyName(string preference) => preference.Trim().ToUpperInvariant() switch
    {
        "" or "NONPARTISAN" or "NON PARTISAN" => "Nonpartisan",
        "STATES NO PARTY PREFERENCE" => "No party preference",
        _ => PrimaryCalendar.PartyName(OfficeNames.WithoutCapitals(preference))
    };

    // --- Measures ---

    private async Task<List<LocalQuestion>> ReadQuestionsAsync(ListedElection election)
    {
        var guide = Read<Guide>(await _httpClient.GetStringAsync($"{BaseUrl}/elections/voterguide.ashx?e={election.Id}&la=en"));
        var ids = (guide.Categories ?? throw new InvalidDataException("The voters' guide has a different layout."))
            .Where(c => c.CategoryCode == "MEA").SelectMany(c => c.Races ?? []).Select(r => r.RaceId).Distinct();
        var measures = await InParallelAsync(ids, id => ReadMeasureAsync(election.Id, id));

        var url = $"{BaseUrl}/genericvoterguide.aspx?e={election.Id}";
        return measures
            .Select(m => (Measure: m, Area: m.JurisdictionId == StateMeasures ? StateHelper.DivisionId("WA") : WashingtonAreas.ForMeasure(m.JurisdictionId, m.CountyCode)))
            .Where(m => m.Area != null)
            .Select(m => new LocalQuestion(Title(m.Measure), Text(m.Measure), m.Area!, url))
            .ToList();
    }

    /// <summary>Each measure is a separate download, and there can be 200. Their texts rarely change, so they are kept for a day.</summary>
    private async Task<Measure> ReadMeasureAsync(string election, string id)
    {
        var key = $"washington_measure_{election}_{id}";
        if (_cache.TryGetValue(key, out Measure? measure) && measure != null) return measure;

        measure = Read<Measure>(await _httpClient.GetStringAsync($"{BaseUrl}/elections/measure.ashx?e={election}&m={Uri.EscapeDataString(id)}&la=en&c=XX"));
        return _cache.Set(key, measure, TimeSpan.FromDays(1));
    }

    /// <summary>The voters' guide's jurisdiction for measures the whole state votes on, such as initiatives and amendments.</summary>
    private const string StateMeasures = "2";

    private static string Title(Measure measure)
    {
        var place = measure.JurisdictionId switch
        {
            StateMeasures => "Washington",
            "3" => $"{WashingtonAreas.Counties[measure.CountyCode!].Name} County",
            _ => OfficeNames.Display(measure.Jurisdiction ?? "")
        };
        var title = OfficeNames.WithoutCapitals(measure.MeasureName ?? "");
        if (!title.Contains(place, StringComparison.OrdinalIgnoreCase)) title = $"{place}, {title}";
        // The name is often only "Proposition No. 1".
        var summary = OfficeNames.WithoutCapitals(measure.ShortDescription ?? "");
        return summary == "" || title.Contains(summary, StringComparison.OrdinalIgnoreCase) ? title : $"{title}: {summary}";
    }

    private static string Text(Measure measure)
    {
        var text = Regex.Replace(measure.BallotTitle ?? "", @"\s+", " ");
        text = Regex.Replace(text, @"</(p|div|li)>|<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        text = WebUtility.HtmlDecode(Regex.Replace(text, "<[^>]+>", ""));
        var lines = text.Split('\n').Select(l => Regex.Replace(l, @"\s+", " ").Trim()).Where(l => l.Length > 0);
        if (!string.IsNullOrWhiteSpace(measure.TextFor) && !string.IsNullOrWhiteSpace(measure.TextAgainst))
        {
            lines = lines.Append($"{measure.TextFor.Trim()} / {measure.TextAgainst.Trim()}");
        }
        return string.Join('\n', lines);
    }

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json.TrimStart('\uFEFF'), JsonSerializerOptions.Web)
        ?? throw new InvalidDataException("The voters' guide is empty.");

    private static async Task<T[]> InParallelAsync<TItem, T>(IEnumerable<TItem> items, Func<TItem, Task<T>> read)
    {
        using var slots = new SemaphoreSlim(ParallelRequests);
        return await Task.WhenAll(items.Select(async item =>
        {
            await slots.WaitAsync();
            try { return await read(item); }
            finally { slots.Release(); }
        }));
    }
}
