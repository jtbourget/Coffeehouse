using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Coffeehouse.Api.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Reads the candidate lists that the Delaware Department of Elections publishes for each election: statewide offices, the
/// General Assembly, county offices and the City of Wilmington in primaries, general and special elections, and every school
/// board election. Also lists upcoming school referendums. Federal offices come from the FEC. Everything is read for the whole
/// state, so nothing about the voter is sent.
/// </summary>
public class DelawareElections : ILocalElectionSource
{
    private const string Site = "https://elections.delaware.gov";
    private const string ListsPage = Site + "/candidates/candidatelist/index.html";
    private const string ReferendumsPage = Site + "/school/referendum.html";
    private const string CacheKey = "delaware_elections";

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<DelawareElections> _logger;

    public DelawareElections(HttpClient httpClient, IMemoryCache cache, ILogger<DelawareElections> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    /// <summary>The kinds of list, by the start of the file's name, in the order their names are used for an election day.</summary>
    private static readonly string[] Kinds = ["genl", "prim", "sb", "sp"];

    /// <param name="Kind">One of <see cref="Kinds"/>.</param>
    private record List(string Kind, DateTime Date, string Url);

    public string State => "DE";

    public string Source => BallotSources.Delaware;

    public async Task<List<LocalElection>> GetUpcomingAsync(DateTime today)
    {
        if (!_cache.TryGetValue(CacheKey, out List<LocalElection>? elections) || elections == null)
        {
            var succeeded = true;
            var days = new Dictionary<DateTime, (List<string> Kinds, List<LocalRace> Races, List<LocalQuestion> Questions)>();
            (List<string>, List<LocalRace>, List<LocalQuestion>) Day(DateTime date) =>
                days.TryGetValue(date, out var day) ? day : days[date] = (new(), new(), new());
            var failed = new HashSet<DateTime>();

            try
            {
                foreach (var list in ReadLists(await _httpClient.GetStringAsync(ListsPage)).Where(l => l.Date >= today))
                {
                    try
                    {
                        var page = await _httpClient.GetStringAsync(list.Url);
                        var (kinds, races, _) = Day(list.Date);
                        kinds.Add(list.Kind);
                        races.AddRange(list.Kind == "sb" ? ReadSchoolBoards(page, list.Date, today) : ReadRaces(page, list.Kind == "prim"));
                    }
                    catch (Exception ex)
                    {
                        // The pages can be unreadable in many ways. Anything already stored for that day is kept.
                        _logger.LogWarning(ex, "Could not read Delaware's candidate list for {Date:yyyy-MM-dd}.", list.Date);
                        failed.Add(list.Date);
                        succeeded = false;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read Delaware's list of candidate lists.");
                succeeded = false;
            }

            try
            {
                foreach (var (date, question) in await ReadReferendumsAsync(today))
                {
                    Day(date).Item3.Add(question);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read Delaware's school referendums.");
                succeeded = false;
            }

            elections = days.Where(d => !failed.Contains(d.Key) && (d.Value.Races.Count > 0 || d.Value.Questions.Count > 0))
                .Select(d => new LocalElection(ElectionName(d.Key, d.Value.Kinds), d.Key, Merge(d.Value.Races), d.Value.Questions))
                .OrderBy(e => e.Date)
                .ToList();
            // Candidates can change until Election Day. After a failure, wait a little so every ballot isn't slowed down.
            _cache.Set(CacheKey, elections, succeeded ? TimeSpan.FromHours(6) : TimeSpan.FromMinutes(5));
        }
        return elections.Where(e => e.Date >= today).ToList();
    }

    private static string ElectionName(DateTime date, List<string> kinds) => kinds.OrderBy(k => Array.IndexOf(Kinds, k)).FirstOrDefault() switch
    {
        "genl" => $"{date.Year} Delaware General Election",
        "prim" => $"{date.Year} Delaware Primary Election",
        "sb" => $"{date.Year} Delaware School Board Elections",
        "sp" => $"{date.ToString("MMMM yyyy", CultureInfo.InvariantCulture)} Delaware Special Election",
        _ => $"{date.ToString("MMMM yyyy", CultureInfo.InvariantCulture)} Delaware School Referendums"
    };

    private static List<LocalRace> Merge(List<LocalRace> races) => races.GroupBy(r => (r.Office, r.AreaId))
        .Select(g => new LocalRace(g.Key.Office, g.Key.AreaId, g.SelectMany(r => r.Candidates).Distinct().ToList()))
        .ToList();

    /// <summary>Reads the links to each election's list, such as "11/03/2026 Statewide General" to genl_fcddt_2026.html.</summary>
    private static List<List> ReadLists(string page)
    {
        var lists = new List<List>();
        foreach (Match link in Regex.Matches(page, @"<a[^>]*href=[""'](?<url>[^""']*/candidatelist/(?<kind>[a-z]+)_fcddt_[^""']+)[""'][^>]*>(?<text>.*?)</a>", RegexOptions.Singleline))
        {
            // Presidential primaries are federal, and "wcddt" lists are write-in candidates, who aren't listed.
            if (!Kinds.Contains(link.Groups["kind"].Value)) continue;
            var date = Regex.Match(Text(link.Groups["text"].Value), @"^\d{1,2}/\d{1,2}/\d{4}");
            if (!DateTime.TryParseExact(date.Value, "M/d/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) continue;
            lists.Add(new List(link.Groups["kind"].Value, day, new Uri(new Uri(ListsPage), WebUtility.HtmlDecode(link.Groups["url"].Value)).AbsoluteUri));
        }
        if (lists.Count == 0) throw new InvalidDataException("The page has no candidate lists.");
        return lists.DistinctBy(l => l.Url).ToList();
    }

    // --- County and city offices ---

    private static List<LocalRace> ReadRaces(string page, bool primary)
    {
        var table = Regex.Matches(page, "<table.*?</table>", RegexOptions.Singleline | RegexOptions.IgnoreCase)
            .Select(t => t.Value).FirstOrDefault(t => Regex.IsMatch(t, @"<th[^>]*>\s*Office\s*</th>", RegexOptions.IgnoreCase))
            ?? throw new InvalidDataException("The list has no table of candidates.");
        var header = Regex.Matches(table, "<th[^>]*>(.*?)</th>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Select(h => Text(h.Groups[1].Value)).ToList();
        int Column(params string[] names) => header.FindIndex(h => names.Any(n => h.StartsWith(n, StringComparison.OrdinalIgnoreCase))) is var i and >= 0 ? i
            : throw new InvalidDataException($"The list has no {names[0]} column.");
        // The 2024 lists name the candidate column "Name, Address, Phone".
        var (office, party, candidate, status) = (Column("Office"), Column("Party"), Column("Candidate", "Name"), Column("Status"));

        var races = new List<LocalRace>();
        foreach (var row in Rows(table))
        {
            if (row.Count <= status || !Text(row[status]).Equals("Qualified", StringComparison.OrdinalIgnoreCase)) continue;
            var title = Regex.Replace(Text(row[office]), @"\s+", " ");
            string area;
            if (DelawareAreas.ForOffice(title) is { } local) area = local;
            else if (StateRace(title) is { } state) (title, area) = state;
            else continue;

            var partyName = PartyName(Text(row[party]));
            races.Add(new LocalRace(primary ? PrimaryCalendar.OfficeName(title, partyName) : title, area,
                [new LocalCandidate(CandidateName(row[candidate]), partyName)]));
        }
        return races;
    }

    /// <summary>A statewide or General Assembly office, such as "State Senator District 5" or "Auditor of Accounts"; null for any other.</summary>
    public static (string Office, string Area)? StateRace(string office)
    {
        office = Regex.Replace(office, @"\s+", " ").Trim();
        if (Regex.Match(office, @"^State Senator,? District (\d+)$", RegexOptions.IgnoreCase) is { Success: true } senate)
            return StateRaces.Senate("DE", senate.Groups[1].Value);
        if (Regex.Match(office, @"^State Representative,? District (\d+)$", RegexOptions.IgnoreCase) is { Success: true } house)
            return StateRaces.House("DE", house.Groups[1].Value);
        return office.ToLowerInvariant() switch
        {
            "governor" => StateRaces.Statewide("DE", "Governor"),
            "lieutenant governor" => StateRaces.Statewide("DE", "Lieutenant Governor"),
            "attorney general" => StateRaces.Statewide("DE", "Attorney General"),
            "state treasurer" => StateRaces.Statewide("DE", "State Treasurer"),
            "auditor of accounts" => StateRaces.Statewide("DE", "Auditor of Accounts"),
            "insurance commissioner" => StateRaces.Statewide("DE", "Insurance Commissioner"),
            _ => null
        };
    }

    // --- School boards ---

    /// <summary>A school district's seats, from "Up for Election: Nominating District A* (1 seat), At-Large (2 Seats)".</summary>
    private record Seat(string Name, bool Unexpired, int Count);

    private static List<LocalRace> ReadSchoolBoards(string page, DateTime electionDay, DateTime today)
    {
        // Filing closes on the first Friday in March. After that, a seat with no more candidates than seats isn't on the
        // ballot: its candidates are declared elected, and the district's page says "No election" (14 Del. C. § 1075(b)).
        var filingCloses = new DateTime(electionDay.Year, 3, 1);
        while (filingCloses.DayOfWeek != DayOfWeek.Friday) filingCloses = filingCloses.AddDays(1);
        var filingClosed = today > filingCloses;

        var races = new List<LocalRace>();
        foreach (Match table in Regex.Matches(page, "<table.*?</table>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
        {
            var caption = Text(Regex.Match(table.Value, "<caption>(.*?)</caption>", RegexOptions.Singleline).Groups[1].Value);
            var named = Regex.Match(caption, @"^(?<district>.+? School District)\W*Up for Election:\s*(?<seats>.*)$", RegexOptions.IgnoreCase);
            if (!named.Success) continue;
            var district = named.Groups["district"].Value.Trim();
            var seats = Regex.Matches(named.Groups["seats"].Value, @"(?<name>[^,()]+?)\s*(?<star>\*?)\s*\((?<count>\d+)\s*seats?\)", RegexOptions.IgnoreCase)
                .Select(m => new Seat(m.Groups["name"].Value.Trim(), m.Groups["star"].Value == "*", int.Parse(m.Groups["count"].Value))).ToList();

            var candidates = new List<(string Seat, bool Unexpired, string Name)>();
            foreach (var row in Rows(table.Value))
            {
                // Nominating district, term, candidate, status and date filed.
                if (row.Count < 4 || !Text(row[3]).Equals("Qualified", StringComparison.OrdinalIgnoreCase)) continue;
                var seat = Text(row[0]);
                if (seat == "") continue;
                // "Two-Year Term Term expires June 30, 2028" fills the rest of someone else's four-year term.
                candidates.Add((seat, !Text(row[1]).StartsWith("Four-Year", StringComparison.OrdinalIgnoreCase), CandidateName(row[2])));
            }

            foreach (var race in candidates.GroupBy(c => (c.Seat, c.Unexpired)))
            {
                if (DelawareAreas.ForSchoolSeat(district, race.Key.Seat) is not { } area) continue;
                var openSeats = seats.FirstOrDefault(s => SameSeat(s.Name, race.Key.Seat) && s.Unexpired == race.Key.Unexpired)
                    ?? seats.FirstOrDefault(s => SameSeat(s.Name, race.Key.Seat));
                if (filingClosed && race.Count() <= (openSeats?.Count ?? 1)) continue;

                var board = Regex.Replace(district, @"\s*School District$", "", RegexOptions.IgnoreCase);
                var office = $"{board} School Board, {race.Key.Seat}" + (race.Key.Unexpired ? " (unexpired term)" : "");
                races.Add(new LocalRace(office, area, race.Select(c => new LocalCandidate(c.Name, "Nonpartisan")).ToList()));
            }
        }
        return races;
    }

    /// <summary>"At large" and "At-Large" are the same seat.</summary>
    private static bool SameSeat(string a, string b) =>
        Regex.Replace(a, @"[\s-]+", " ").Equals(Regex.Replace(b, @"[\s-]+", " "), StringComparison.OrdinalIgnoreCase);

    // --- School referendums ---

    /// <summary>
    /// Returns the upcoming school referendums. The Department posts each question only as a picture of the sample ballot,
    /// so the question links to it instead of quoting it.
    /// </summary>
    private async Task<List<(DateTime Date, LocalQuestion Question)>> ReadReferendumsAsync(DateTime today)
    {
        var found = new List<(DateTime, LocalQuestion)>();
        var page = await _httpClient.GetStringAsync(ReferendumsPage);
        var links = Regex.Matches(page, @"<a[^>]*href=[""'](?<url>[^""']*/school/[a-z]+/referenda/(?<year>\d{4})/(?:index\.html)?)[""'][^>]*>(?<text>.*?)</a>", RegexOptions.Singleline)
            .Where(m => int.Parse(m.Groups["year"].Value) >= today.Year)
            .Select(m => (Url: new Uri(new Uri(ReferendumsPage), WebUtility.HtmlDecode(m.Groups["url"].Value)).AbsoluteUri, District: Text(m.Groups["text"].Value).TrimEnd('*', ' ')))
            .DistinctBy(l => l.Url);
        foreach (var (url, district) in links)
        {
            if (DelawareAreas.ForSchoolDistrict(district) is not { } area) continue;
            var referendum = await _httpClient.GetStringAsync(url);
            // "Caesar Rodney School District February 9, 2026 Polls open...".
            var date = Regex.Match(Text(referendum), @"School District\s+([A-Z][a-z]+ \d{1,2}, \d{4})");
            if (!DateTime.TryParseExact(date.Groups[1].Value, "MMMM d, yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) || day < today) continue;

            var ballot = Regex.Match(referendum, @"<a[^>]*href=[""'](?<url>[^""']+)[""'][^>]*>\s*Sample Ballot\s*</a>", RegexOptions.IgnoreCase);
            var source = ballot.Success ? new Uri(new Uri(url), WebUtility.HtmlDecode(ballot.Groups["url"].Value)).AbsoluteUri : url;
            var name = Regex.Replace(district, @"\s*School District$", "", RegexOptions.IgnoreCase);
            found.Add((day, new LocalQuestion($"{name} School District Referendum",
                "The Department of Elections posts this question's wording only on the sample ballot. Open the source to read it.", area, source)));
        }
        return found;
    }

    // --- Pages ---

    /// <summary>
    /// The cells of each row. Some cells aren't closed, so a cell also ends where the next one starts, as in a browser.
    /// </summary>
    private static IEnumerable<List<string>> Rows(string table) =>
        Regex.Matches(table, "<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline | RegexOptions.IgnoreCase)
            .Select(r => Regex.Matches(r.Groups[1].Value, @"<td[^>]*>(.*?)(?:</td>|(?=<td[\s>])|$)", RegexOptions.Singleline | RegexOptions.IgnoreCase)
                .Select(c => c.Groups[1].Value).ToList())
            .Where(cells => cells.Count > 0);

    /// <summary>
    /// The name, without the address, phone and email the cell also holds. Newer lists put the name in a button and hide the
    /// rest; older ones make it bold or end it with a line break.
    /// </summary>
    private static string CandidateName(string cell)
    {
        var name = Regex.Match(cell, @"class=[""']main-span[""'][^>]*>(.*?)</span>", RegexOptions.Singleline) is { Success: true } button ? button.Groups[1].Value
            : Regex.Match(cell, "<strong>(.*?)</strong>", RegexOptions.Singleline) is { Success: true } bold ? bold.Groups[1].Value
            : Regex.Split(cell, "<br", RegexOptions.IgnoreCase)[0];
        return Text(name);
    }

    private static string PartyName(string party) => party switch
    {
        "Ind Pty of DE" => "Independent Party of Delaware",
        "Non-Partisan" or "Nonpartisan" or "" => "Nonpartisan",
        _ => PrimaryCalendar.PartyName(party)
    };

    private static string Text(string html) => Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim();
}
