using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Coffeehouse.Api.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Reads the Hawaii Office of Elections' candidate report, which lists every candidate for state and county office and where
/// each one stands: filed, on the primary ballot, on the general ballot, or elected. Kept: Governor, Lieutenant Governor, the
/// Legislature, Office of Hawaiian Affairs trustees (elected statewide), and county mayor, prosecuting attorney and council.
/// Federal offices come from the FEC. County and OHA races are nonpartisan, and a candidate who wins a majority at the August
/// primary is elected there; otherwise the top two go on to November. State races have a primary for each party, and one for
/// nonpartisan candidates. The report is read for the whole state, so nothing about the voter is sent.
/// </summary>
public class HawaiiElections : ILocalElectionSource
{
    /// <summary>Links the report for the current election, by its number.</summary>
    private const string ReportsPage = "https://elections.hawaii.gov/candidates/candidate-reports/";
    private const string Report = "https://olvr.hawaii.gov/Controls/CandidateFiling.aspx?elid=";
    private const string CacheKey = "hawaii_elections";

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<HawaiiElections> _logger;

    public HawaiiElections(HttpClient httpClient, IMemoryCache cache, ILogger<HawaiiElections> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    public string State => "HI";

    public string Source => BallotSources.Hawaii;

    /// <summary>Candidates who are on the primary ballot, whatever happened to them after it.</summary>
    private static readonly HashSet<string> OnPrimaryBallot = new(StringComparer.OrdinalIgnoreCase)
    {
        "Filed", "In Primary", "In General", "Elected After Primary", "Elected"
    };

    /// <summary>
    /// Candidates who are on the general ballot. "Elected After Primary" won a majority at the primary, so isn't. Before the
    /// primary no one has these, and there is no general election yet.
    /// </summary>
    private static readonly HashSet<string> OnGeneralBallot = new(StringComparer.OrdinalIgnoreCase) { "In General", "Elected" };

    public async Task<List<LocalElection>> GetUpcomingAsync(DateTime today)
    {
        if (!_cache.TryGetValue(CacheKey, out List<LocalElection>? elections) || elections == null)
        {
            try
            {
                elections = await ReadAsync();
                // Candidates file until June, and the report is updated after each election.
                _cache.Set(CacheKey, elections, TimeSpan.FromHours(6));
            }
            catch (Exception ex)
            {
                // The report can be down or change shape. Returning no elections keeps what is stored, and waiting a little
                // before trying again keeps every ballot from being slowed down.
                _logger.LogWarning(ex, "Could not read Hawaii's candidate report.");
                elections = new List<LocalElection>();
                _cache.Set(CacheKey, elections, TimeSpan.FromMinutes(5));
            }
        }
        return elections.Where(e => e.Date >= today).ToList();
    }

    private async Task<List<LocalElection>> ReadAsync()
    {
        var links = await _httpClient.GetStringAsync(ReportsPage);
        var id = Regex.Matches(links, @"CandidateFiling\.aspx\?elid=(\d+)", RegexOptions.IgnoreCase)
            .Select(m => int.Parse(m.Groups[1].Value))
            .DefaultIfEmpty()
            .Max();
        if (id == 0) throw new InvalidDataException("The candidate reports page links no report.");

        // The report is a page with a table; its export button sends the same form back and gets the whole table as CSV.
        var page = await _httpClient.GetStringAsync(Report + id);
        var year = Regex.Match(page, $@"<option[^>]*value=""{id}""[^>]*>\s*(\d{{4}})\b");
        var button = Regex.Match(page, @"name=""([^""]*ExportToCsvButton)""");
        if (!year.Success || !button.Success) throw new InvalidDataException("The candidate report has no election year or export.");

        var form = Regex.Matches(page, @"<input\b[^>]*\btype=""hidden""[^>]*>", RegexOptions.IgnoreCase)
            .Select(m => (Name: Attribute(m.Value, "name"), Value: Attribute(m.Value, "value") ?? ""))
            .Where(f => f.Name != null)
            .Select(f => new KeyValuePair<string, string>(f.Name!, f.Value))
            .Append(new KeyValuePair<string, string>(button.Groups[1].Value, ""))
            .ToList();
        using var response = await _httpClient.PostAsync(Report + id, new FormUrlEncodedContent(form));
        response.EnsureSuccessStatusCode();
        var csv = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync()).TrimStart('﻿');
        return ToElections(int.Parse(year.Groups[1].Value), ReadCsv(csv));
    }

    private static string? Attribute(string tag, string name) =>
        Regex.Match(tag, $@"\b{name}=""([^""]*)""") is { Success: true } m ? WebUtility.HtmlDecode(m.Groups[1].Value) : null;

    private static List<LocalElection> ToElections(int year, List<Dictionary<string, string>> rows)
    {
        if (rows.Count == 0 || !rows[0].ContainsKey("Contests") || !rows[0].ContainsKey("Status") || !rows[0].ContainsKey("BallotName"))
            throw new InvalidDataException("The candidate report doesn't have the expected columns.");

        var elections = new List<LocalElection>();
        foreach (var (primary, onBallot) in new[] { (true, OnPrimaryBallot), (false, OnGeneralBallot) })
        {
            var races = new Dictionary<(string Office, string Area), List<LocalCandidate>>();
            foreach (var row in rows.Where(r => onBallot.Contains(r["Status"].Trim())))
            {
                var party = PartyName(row.GetValueOrDefault("Party"));
                (string Office, string Area) race;
                if (Race(row["Contests"]) is { } county) (race, party) = (county, "Nonpartisan");
                else if (StateRace(row["Contests"]) is { } state)
                {
                    race = (state.Office, state.Area);
                    if (!state.Partisan) party = "Nonpartisan";
                    else if (primary) race.Office = PrimaryCalendar.OfficeName(state.Office, party);
                }
                else continue;
                if (!races.TryGetValue(race, out var list)) races[race] = list = new List<LocalCandidate>();
                var person = new LocalCandidate(PersonName(row["BallotName"]), party);
                if (person.Name != "" && !list.Contains(person)) list.Add(person);
            }
            if (races.Count == 0) continue;

            var date = primary ? PrimaryDate(year) : GeneralDate(year);
            var name = $"{year} Hawaii {(primary ? "Primary" : "General")} Election";
            elections.Add(new LocalElection(name, date, races.Select(r => new LocalRace(r.Key.Office, r.Key.Area, r.Value)).ToList(), []));
        }
        return elections;
    }

    /// <summary>The second Saturday of August in even-numbered years (HRS § 12-2).</summary>
    public static DateTime PrimaryDate(int year)
    {
        var first = new DateTime(year, 8, 1);
        return first.AddDays(((int)DayOfWeek.Saturday - (int)first.DayOfWeek + 7) % 7 + 7);
    }

    /// <summary>The first Tuesday after the first Monday in November of even-numbered years, as the Office of Elections gives it.</summary>
    public static DateTime GeneralDate(int year)
    {
        var first = new DateTime(year, 11, 1);
        return first.AddDays(((int)DayOfWeek.Monday - (int)first.DayOfWeek + 7) % 7 + 1);
    }

    /// <summary>
    /// The race's office and area from the report's contest, or null for an office that isn't a county's.
    /// "HONOLULU COUNCILMEMBER, DIST IV", "HAWAII COUNCILMEMBER, DIST 6", "MAUI COUNCILMEMBER (KAHULUI)", "KAUAI MAYOR".
    /// </summary>
    public static (string Office, string Area)? Race(string contest)
    {
        contest = Regex.Replace(contest, @"\s+", " ").Trim().ToUpperInvariant();
        var match = Regex.Match(contest, @"^(HONOLULU|HAWAII|MAUI|KAUAI) (MAYOR|PROSECUTING ATTORNEY|COUNCILMEMBER)\b\s*(.*)$");
        if (!match.Success) return null;
        var county = match.Groups[1].Value.ToLowerInvariant();
        var office = match.Groups[2].Value;
        var rest = match.Groups[3].Value.Trim();
        // The City and County of Honolulu goes by its own name.
        var name = county == "honolulu" ? "Honolulu" : $"{OfficeNames.WithoutCapitals(match.Groups[1].Value)} County";
        var area = HawaiiAreas.ForCounty(county)!;

        if (office != "COUNCILMEMBER")
        {
            return rest == "" ? ($"{name} {OfficeNames.WithoutCapitals(office)}", area) : null;
        }
        switch (county)
        {
            case "honolulu" or "hawaii":
                // Elected by the voters of their district.
                var district = Regex.Match(rest, @"^,?\s*DIST(?:RICT)?\.?\s+([IVX]+|\d+)$");
                if (!district.Success || HawaiiAreas.DistrictNumber(district.Groups[1].Value) is not { } number) return null;
                var council = county == "honolulu" ? "Honolulu City Council" : "Hawaii County Council";
                return ($"{council}, District {district.Groups[1].Value}", HawaiiAreas.ForDistrict(county, number));
            case "maui":
                // Each seat is for a residency area, but the whole county votes for it.
                var residency = Regex.Match(rest, @"^\((.+)\)$");
                return residency.Success ? ($"Maui County Council ({OfficeNames.WithoutCapitals(residency.Groups[1].Value)})", area) : null;
            default:
                // Kauai's seven members are all elected at large, in one race.
                return rest == "" ? ("Kauai County Council", area) : null;
        }
    }

    /// <summary>
    /// A state office from the report's contest, and whether it has party primaries; null for a county or federal office.
    /// "GOVERNOR", "STATE SENATOR, DIST 12 VACANCY", "STATE REPRESENTATIVE, DIST 41", "OHA MAUI RESIDENT TRUSTEE".
    /// </summary>
    public static (string Office, string Area, bool Partisan)? StateRace(string contest)
    {
        contest = Regex.Replace(contest, @"\s+", " ").Trim().ToUpperInvariant();
        var vacancy = Regex.IsMatch(contest, @"\bVACANCY$");
        contest = Regex.Replace(contest, @"\s*\bVACANCY$", "");
        var suffix = vacancy ? " (unexpired term)" : "";

        var seat = Regex.Match(contest, @"^STATE (SENATOR|REPRESENTATIVE), DIST(?:RICT)?\.? ([IVXLC]+|\d+)$");
        if (seat.Success && Number(seat.Groups[2].Value) is { } number)
        {
            var race = seat.Groups[1].Value == "SENATOR" ? StateRaces.Senate("HI", number.ToString()) : StateRaces.House("HI", number.ToString());
            return race is { } r ? (r.Office + suffix, r.Area, true) : null;
        }
        if (contest is "GOVERNOR" or "LIEUTENANT GOVERNOR")
        {
            var race = StateRaces.Statewide("HI", OfficeNames.WithoutCapitals(contest) + suffix);
            return (race.Office, race.Area, true);
        }
        // Every voter elects the trustees, whatever their island (Rice v. Cayetano, 528 U.S. 495 (2000)).
        var trustee = Regex.Match(contest, @"^OHA (AT-LARGE|[A-Z]+ RESIDENT) TRUSTEE$");
        if (trustee.Success)
        {
            var seatName = OfficeNames.WithoutCapitals(trustee.Groups[1].Value).Replace("At-Large", "At-large");
            var race = StateRaces.Statewide("HI", $"Office of Hawaiian Affairs Trustee, {seatName}{suffix}");
            return (race.Office, race.Area, false);
        }
        return null;
    }

    /// <summary>"41" or "XII" becomes 41 or 12.</summary>
    private static int? Number(string text)
    {
        if (int.TryParse(text, out var value)) return value > 0 ? value : null;
        var numerals = new Dictionary<char, int> { ['I'] = 1, ['V'] = 5, ['X'] = 10, ['L'] = 50, ['C'] = 100 };
        var total = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var current = numerals[text[i]];
            total += i + 1 < text.Length && numerals[text[i + 1]] > current ? -current : current;
        }
        return total > 0 ? total : null;
    }

    /// <summary>"DEMOCRATIC" becomes "Democratic"; "NONPARTISAN" and "NONPARTISAN SPECIAL" are "Nonpartisan".</summary>
    private static string PartyName(string? party)
    {
        var name = (party ?? "").Trim();
        if (name == "" || name.StartsWith("NONPARTISAN", StringComparison.OrdinalIgnoreCase)) return "Nonpartisan";
        return PrimaryCalendar.PartyName(OfficeNames.WithoutCapitals(name));
    }

    /// <summary>
    /// "BISSEN, Richard T., Jr." becomes "Richard T. Bissen Jr.". An Irish "O'" starts a capital, but a Hawaiian ʻokina,
    /// as in "U'u-Hodgins", doesn't.
    /// </summary>
    public static string PersonName(string ballotName)
    {
        var parts = ballotName.Split(',').Select(p => Regex.Replace(p, @"\s+", " ").Trim()).Where(p => p != "").ToList();
        if (parts.Count == 0) return "";
        var last = Regex.Replace(OfficeNames.WithoutCapitals(parts[0]), @"\bO'([a-z])", m => "O'" + m.Groups[1].Value.ToUpperInvariant());
        return parts.Count == 1 ? last : string.Join(' ', new[] { parts[1], last }.Concat(parts.Skip(2)));
    }

    /// <summary>Reads a CSV file with a header row. Quoted fields can hold commas, quotes and line breaks.</summary>
    private static List<Dictionary<string, string>> ReadCsv(string text)
    {
        var records = new List<List<string>>();
        var record = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') field.Append(text[++i]);
                else quoted = false;
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { record.Add(field.ToString()); field.Clear(); }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                record.Add(field.ToString());
                field.Clear();
                if (record.Count > 1 || record[0] != "") records.Add(record);
                record = new List<string>();
            }
            else field.Append(c);
        }
        record.Add(field.ToString());
        if (record.Count > 1 || record[0] != "") records.Add(record);

        if (records.Count == 0) return [];
        var header = records[0];
        return records.Skip(1)
            .Select(r => header.Select((h, i) => (h, Value: i < r.Count ? r[i] : "")).ToDictionary(p => p.h, p => p.Value))
            .ToList();
    }
}
