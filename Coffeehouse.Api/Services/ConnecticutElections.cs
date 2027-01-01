using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Coffeehouse.Api.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Reads the candidates and ballot questions of each upcoming election from the Connecticut Secretary of the State's election
/// site, where towns enter their own ballots. Everything is read for the whole state, so nothing about the voter is sent.
/// Kept: statewide offices, the General Assembly, statewide questions, and town races the whole town votes on, because there
/// is no map of wards and council districts. Federal offices come from the FEC; probate judges are left out.
/// </summary>
public class ConnecticutElections : ILocalElectionSource
{
    public const string Site = "https://ctemspublic.pcctg.net/";
    private const string Data = Site + "ng-app/data/";
    private const string CacheKey = "connecticut_elections";

    /// <summary>Offices the town elects, as opposed to statewide ("SW"), state senate ("S"), state house ("A"), federal ("C") and probate ("PD") offices.</summary>
    private const string TownOffice = "SM";

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<ConnecticutElections> _logger;

    public ConnecticutElections(HttpClient httpClient, IMemoryCache cache, ILogger<ConnecticutElections> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    public string State => "CT";

    public string Source => BallotSources.Connecticut;

    public async Task<List<LocalElection>> GetUpcomingAsync(DateTime today)
    {
        if (!_cache.TryGetValue(CacheKey, out List<LocalElection>? elections) || elections == null)
        {
            var succeeded = true;
            elections = new();
            try
            {
                // "11/02/2027 -- November 2027 Municipal Election". Each party's primary is listed separately.
                using var list = await ReadJsonAsync("Elections.json");
                var upcoming = list.RootElement.EnumerateArray()
                    .Select(e => (Id: e.GetProperty("ID").GetString()!, Date: DateOf(e.GetProperty("Name").GetString()!)))
                    .Where(e => e.Date >= today)
                    .GroupBy(e => e.Date);
                foreach (var day in upcoming)
                {
                    try
                    {
                        if (await ReadDayAsync(day.Key, day.Select(e => e.Id).ToList()) is { } election) elections.Add(election);
                    }
                    catch (Exception ex)
                    {
                        // Anything already stored for that day is kept.
                        _logger.LogWarning(ex, "Could not read Connecticut's election on {Date:yyyy-MM-dd}.", day.Key);
                        succeeded = false;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read Connecticut's list of elections.");
                succeeded = false;
            }
            // Towns correct their ballots until Election Day. After a failure, wait a little so every ballot isn't slowed down.
            _cache.Set(CacheKey, elections, succeeded ? TimeSpan.FromHours(6) : TimeSpan.FromMinutes(5));
        }
        return elections.Where(e => e.Date >= today).ToList();
    }

    private static DateTime DateOf(string name) =>
        DateTime.ParseExact(name.Split("--")[0].Trim(), "MM/dd/yyyy", CultureInfo.InvariantCulture);

    /// <param name="ids">The day's elections: a town's election, a special election, or each party's primary.</param>
    private async Task<LocalElection?> ReadDayAsync(DateTime date, List<string> ids)
    {
        var races = new List<LocalRace>();
        var questions = new List<LocalQuestion>();
        var kinds = new List<(string? Type, string? Kind)>();
        foreach (var id in ids)
        {
            using var version = await ReadJsonAsync($"election/{id}/Version.json");
            var folder = $"election/{id}/{version.RootElement.GetProperty("Version").GetRawText().Trim('"')}/";
            using var lookup = await ReadJsonAsync(folder + "Lookupdata.json");
            using var votes = await ReadJsonAsync(folder + "townVotes_Electiondata.json");
            using var ballotQuestions = await ReadJsonAsync(folder + "ballotQuestion_Electiondata.json");

            var election = lookup.RootElement.GetProperty("election");
            // "G" general, "S" special or "P" primary; "ME" or "MP" municipal, "SE" state.
            var (type, kind) = (Text(election, "ET"), Text(election, "EC"));
            kinds.Add((type, kind));

            races.AddRange(ReadRaces(lookup.RootElement, votes.RootElement, type == "P" ? Text(election, "P") : null));
            questions.AddRange(ReadQuestions(ballotQuestions.RootElement, lookup.RootElement.GetProperty("townIds").EnumerateObject().Count()));
        }
        if (races.Count == 0 && questions.Count == 0) return null;

        var month = date.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
        var name = kinds.All(k => k.Type == "P") ? $"{date.Year} Connecticut Primary Election"
            : date.Month == 11 && kinds.Any(k => k.Kind == "SE") ? $"{date.Year} Connecticut General Election"
            : date.Month == 11 ? $"{date.Year} Connecticut Municipal Election"
            : kinds.All(k => k.Type == "S") ? $"{month} Connecticut Special Election"
            : $"{month} Connecticut Town Election";
        return new LocalElection(name, date, races, questions);
    }

    // --- Candidates ---

    /// <param name="primary">The party whose primary it is, such as "Democratic Party", or null.</param>
    private static List<LocalRace> ReadRaces(JsonElement lookup, JsonElement votes, string? primary)
    {
        var towns = Names(lookup.GetProperty("townIds"));
        var offices = new Dictionary<string, JsonElement>();
        foreach (var entry in lookup.GetProperty("officeList").EnumerateArray())
        {
            foreach (var office in entry.EnumerateObject()) offices[office.Name] = office.Value;
        }
        var parties = lookup.GetProperty("partyIds").EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
        var candidates = lookup.GetProperty("candidateIds").EnumerateObject().ToDictionary(c => c.Name, c => c.Value);

        var races = new List<LocalRace>();
        if (votes.ValueKind != JsonValueKind.Object) return races;
        foreach (var town in votes.EnumerateObject())
        {
            if (!towns.TryGetValue(town.Name, out var townName)) continue;
            foreach (var race in town.Value.EnumerateObject())
            {
                if (!offices.TryGetValue(race.Name, out var office)) continue;
                var officeName = Clean(Text(office, "NM"));
                string title, area;
                if (Text(office, "OT") == TownOffice && ConnecticutAreas.ForRace(townName, officeName) is { } townArea) (title, area) = ($"{townName}, {officeName}", townArea);
                else if (StateRace(Text(office, "OT"), officeName) is { } state) (title, area) = state;
                else continue;

                // Someone nominated by several parties is listed once for each, and towns list write-in candidates.
                var people = race.Value.EnumerateArray()
                    .SelectMany(c => c.EnumerateObject().Select(o => o.Name))
                    .Where(candidates.ContainsKey)
                    .Select(id => (Name: Clean(Text(candidates[id], "NM")), Party: parties.TryGetValue(Text(candidates[id], "P"), out var party) ? party : default))
                    .Where(c => Regex.IsMatch(c.Name, @"\p{L}") && !(c.Party.ValueKind == JsonValueKind.Object && Text(c.Party, "CD") == "WI"))
                    .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(g => new LocalCandidate(g.First().Name, primary != null ? PrimaryCalendar.PartyName(primary)
                        : string.Join(" / ", g.Where(c => c.Party.ValueKind == JsonValueKind.Object).Select(c => PartyName(Text(c.Party, "NM"))).Distinct())))
                    .ToList();
                if (people.Count == 0) continue;

                races.Add(new LocalRace(primary != null ? PrimaryCalendar.OfficeName(title, primary) : title, area, people));
            }
        }
        // A state race is listed under each of its towns.
        return races.GroupBy(r => (r.Office, r.AreaId))
            .Select(g => new LocalRace(g.Key.Office, g.Key.AreaId, g.SelectMany(r => r.Candidates).DistinctBy(c => c.Name.ToUpperInvariant()).ToList()))
            .ToList();
    }

    /// <summary>
    /// A statewide or General Assembly office by its type and name, such as "SW" "Governor and Lieutenant Governor", "S" "State
    /// Senator 13" or "A" "139th State Representative To Fill Vacancy"; null for any other.
    /// </summary>
    public static (string Office, string Area)? StateRace(string type, string office)
    {
        var vacancy = Regex.IsMatch(office, @"\b(To Fill Vacancy|Vacancy)\b", RegexOptions.IgnoreCase) ? " (unexpired term)" : "";
        var number = Regex.Match(office, @"\d+") is { Success: true } n ? n.Value : "";
        var race = type switch
        {
            "SW" => StateRaces.Statewide("CT", Regex.Replace(office, @"\s*To Fill Vacancy\s*", "", RegexOptions.IgnoreCase).Trim()),
            "S" when number != "" => StateRaces.Senate("CT", number),
            "A" when number != "" => StateRaces.House("CT", number),
            _ => ((string, string)?)null
        };
        return race is { } r ? (r.Item1 + vacancy, r.Item2) : null;
    }

    /// <summary>"Republican Party" becomes "Republican", and "Petitioning Candidate" "Petitioning".</summary>
    private static string PartyName(string name)
    {
        var party = Regex.Replace(Clean(name), @"\s+(Party|Candidate)$", "", RegexOptions.IgnoreCase);
        return party.Equals("Non Partisan", StringComparison.OrdinalIgnoreCase) ? "Nonpartisan" : PrimaryCalendar.PartyName(party);
    }

    // --- Questions ---

    /// <param name="towns">How many towns the election has, to tell a state question from a town's.</param>
    private static List<LocalQuestion> ReadQuestions(JsonElement ballotQuestions, int towns)
    {
        var questions = new List<LocalQuestion>();
        if (ballotQuestions.ValueKind != JsonValueKind.Object) return questions;
        var byTown = ballotQuestions.EnumerateObject()
            .Select(t => (Area: ConnecticutAreas.ForTown(t.Name), Town: t.Name.Trim(),
                Questions: t.Value.ValueKind == JsonValueKind.Array ? t.Value.EnumerateArray().Select(q => Text(q, "QN")).ToList() : []))
            .ToList();
        // A question to amend the state's constitution is listed under every town, and is on every ballot in the state.
        var everywhere = byTown.SelectMany(t => t.Questions.Select(Question).Distinct()).GroupBy(q => q.Text)
            .Where(g => g.Count() > towns / 2).Select(g => g.Key).ToHashSet();
        foreach (var (number, text) in byTown.SelectMany(t => t.Questions.Select(Question)).Where(q => everywhere.Contains(q.Text)).DistinctBy(q => q.Text))
        {
            var title = number != null ? $"Connecticut, Question {number}" : $"Connecticut, {Shorten(text)}";
            questions.Add(new LocalQuestion(title, text, StateHelper.DivisionId("CT"), Site));
        }

        foreach (var (area, town, texts) in byTown)
        {
            if (area == null) continue;
            foreach (var (number, text) in texts.Select(Question).Where(q => q.Text != "" && !everywhere.Contains(q.Text)))
            {
                var title = number != null ? $"{ConnecticutAreas.TownName(area)}, Question {number}" : $"{ConnecticutAreas.TownName(area)}, {Shorten(text)}";
                questions.Add(new LocalQuestion(title, text, area, Site));
            }
        }
        return questions.DistinctBy(q => (q.Title, q.AreaId)).ToList();
    }

    /// <summary>"1.  "Shall the Town …?"" becomes question 1, "Shall the Town …?".</summary>
    private static (string? Number, string Text) Question(string text)
    {
        var match = Regex.Match(Clean(text), @"^(?:(?<number>\d+)\s*[.):]\s*)?(?<text>.*)$", RegexOptions.Singleline);
        var question = match.Groups["text"].Value.Trim();
        if (question.Length > 1 && question[0] == '"' && question[^1] == '"') question = question[1..^1].Trim();
        return (match.Groups["number"].Success ? match.Groups["number"].Value : null, question);
    }

    private static string Shorten(string text) => text.Length <= 80 ? text : text[..79].TrimEnd() + "…";

    // --- Files ---

    private async Task<JsonDocument> ReadJsonAsync(string path) =>
        JsonDocument.Parse((await _httpClient.GetStringAsync(Data + path)).TrimStart('﻿'));

    private static Dictionary<string, string> Names(JsonElement ids) =>
        ids.EnumerateObject().ToDictionary(t => t.Name, t => t.Value.GetString() ?? "");

    private static string Text(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value)
            ? value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.GetRawText()
            : "";

    /// <summary>Some names have runs of spaces: "Library Trustees                            Full Six Year Term".</summary>
    private static string Clean(string text) => Regex.Replace(text, @"\s+", " ").Trim();
}
