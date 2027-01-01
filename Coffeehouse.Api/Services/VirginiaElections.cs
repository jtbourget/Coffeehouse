using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Coffeehouse.Api.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Reads the candidate and referendum lists that the Virginia Department of Elections publishes for each election: local
/// offices, statewide offices (Governor, Lieutenant Governor, Attorney General) and the General Assembly. Federal offices
/// come from the FEC.
/// Everything is read for the whole state, so nothing about the voter is sent. The site asks automated programs not to
/// download its spreadsheets, so only the lists it also shows as web pages are read.
/// </summary>
public class VirginiaElections : ILocalElectionSource
{
    private const string Site = "https://www.elections.virginia.gov";
    private const string ListsPage = Site + "/casting-a-ballot/candidate-list/";
    private const string CacheKey = "virginia_elections";

    /// <summary>"Member Town Council - Special", "-- Special" or "Special 24".</summary>
    private static readonly Regex Special = new(@"\s*-*\s*\bSpecial\b(\s*\d+)?", RegexOptions.IgnoreCase);

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<VirginiaElections> _logger;

    public VirginiaElections(HttpClient httpClient, IMemoryCache cache, ILogger<VirginiaElections> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    /// <param name="Heading">Such as "November 2, 2027 General and Special Elections".</param>
    private record Section(string Heading, DateTime Date, List<(string Text, string Url)> Links);

    public string State => "VA";

    public string Source => BallotSources.Virginia;

    public async Task<List<LocalElection>> GetUpcomingAsync(DateTime today)
    {
        if (!_cache.TryGetValue(CacheKey, out List<LocalElection>? elections) || elections == null)
        {
            var succeeded = true;
            elections = new();
            try
            {
                foreach (var section in ReadSections(await _httpClient.GetStringAsync(ListsPage)).Where(s => s.Date >= today).GroupBy(s => s.Date))
                {
                    try
                    {
                        if (await ReadElectionAsync(section.ToList()) is { } election) elections.Add(election);
                    }
                    catch (Exception ex)
                    {
                        // The pages can be unreadable in many ways. Anything already stored for that day is kept.
                        _logger.LogWarning(ex, "Could not read Virginia's election on {Date:yyyy-MM-dd}.", section.Key);
                        succeeded = false;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read Virginia's list of elections.");
                succeeded = false;
            }
            // Candidates can change until Election Day. After a failure, wait a little so every ballot isn't slowed down.
            _cache.Set(CacheKey, elections, succeeded ? TimeSpan.FromHours(6) : TimeSpan.FromMinutes(5));
        }
        return elections.Where(e => e.Date >= today).ToList();
    }

    /// <summary>Reads the headings that start with an election's date, and the links under each.</summary>
    private static List<Section> ReadSections(string page)
    {
        if (!page.Contains("Candidates &amp; Referendums")) throw new InvalidDataException("The page has a different layout.");
        var sections = new List<Section>();
        // Other headings, such as "Note:", end a section.
        foreach (Match match in Regex.Matches(page, @"<h([2-4])[^>]*>(?<heading>.*?)</h\1>|<a[^>]*href=""(?<url>[^""]+)""[^>]*>(?<text>.*?)</a>", RegexOptions.Singleline))
        {
            if (match.Groups["heading"].Success)
            {
                var heading = Text(match.Groups["heading"].Value);
                var date = Regex.Match(heading, @"^[A-Z][a-z]+ \d{1,2}, \d{4}");
                var dated = DateTime.TryParseExact(date.Value, "MMMM d, yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day);
                sections.Add(new Section(heading, dated ? day : DateTime.MinValue, new()));
            }
            else if (sections.Count > 0)
            {
                sections[^1].Links.Add((Text(match.Groups["text"].Value), WebUtility.HtmlDecode(match.Groups["url"].Value)));
            }
        }
        return sections.Where(s => s.Date != DateTime.MinValue).ToList();
    }

    private async Task<LocalElection?> ReadElectionAsync(List<Section> sections)
    {
        var date = sections[0].Date;
        var primary = sections.Any(s => s.Heading.Contains("Primar", StringComparison.OrdinalIgnoreCase));
        var races = new List<LocalRace>();
        var questions = new List<LocalQuestion>();
        // Only the web pages: links to spreadsheets end in their file name. Federal offices have their own lists, left to the FEC.
        foreach (var (text, link) in sections.SelectMany(s => s.Links).DistinctBy(l => l.Url).Where(l => !Regex.IsMatch(l.Url, @"\.\w{3,4}$")))
        {
            var url = new Uri(new Uri(Site), link).AbsoluteUri;
            if (!url.StartsWith(Site + "/casting-a-ballot/", StringComparison.OrdinalIgnoreCase)) continue;
            // "Local Offices Candidate List", but not "All Offices Candidates List by Locality".
            if (Regex.IsMatch(text, @"\bLocal\b", RegexOptions.IgnoreCase) && text.Contains("Candidate", StringComparison.OrdinalIgnoreCase)
                && !text.Contains("Referend", StringComparison.OrdinalIgnoreCase))
            {
                races.AddRange(ReadRaces(await _httpClient.GetStringAsync(url), primary));
            }
            // "Statewide Offices", "Virginia House of Delegates", "Statewide and VA House of Delegates" or "General Assembly Special
            // Elections", but not "All Offices" lists, which repeat them.
            else if (Regex.IsMatch(text, @"Statewide|House of Delegates|General Assembly|Senate of Virginia", RegexOptions.IgnoreCase)
                && !Regex.IsMatch(text, @"\bAll Offices\b|Referend", RegexOptions.IgnoreCase))
            {
                races.AddRange(ReadStateRaces(await _httpClient.GetStringAsync(url), primary));
            }
            else if (text.Contains("Referend", StringComparison.OrdinalIgnoreCase))
            {
                questions.AddRange(ReadQuestions(await _httpClient.GetStringAsync(url), url));
            }
        }
        if (races.Count == 0 && questions.Count == 0) return null;

        // A race that reaches into several counties and cities is listed under each of them.
        races = races.GroupBy(r => (r.Office, r.AreaId))
            .Select(g => new LocalRace(g.Key.Office, g.Key.AreaId, g.SelectMany(r => r.Candidates).Distinct().ToList())).ToList();
        var name = primary ? $"{date.Year} Virginia Primary Election"
            : date.Month == 11 ? $"{date.Year} Virginia General Election"
            : $"{date.ToString("MMMM yyyy", CultureInfo.InvariantCulture)} Virginia Special Election";
        return new LocalElection(name, date, races, questions.DistinctBy(q => (q.Title, q.AreaId)).ToList());
    }

    // --- Candidates ---

    private static List<LocalRace> ReadRaces(string page, bool primary)
    {
        var table = ReadTable(page);
        // The columns' names change from one election to the next.
        var (locality, office, district, name) = (table.Column("Locality", "Locality Name"), table.Column("Office Title"),
            table.Column("District", "Jurisdiction On Ballot"), table.Column("Candidate Name", "Name"));
        var party = table.Column("Candidate Party", "Political Party", "Political Party Descr");
        var status = table.OptionalColumn("Candidate Status");
        var unexpired = table.OptionalColumn("Special Office Unexpired Term End Date", "Special Office Term Expiration Date");

        var races = new List<LocalRace>();
        foreach (var row in table.Rows)
        {
            if (status >= 0 && !row[status].Equals("Qualified", StringComparison.OrdinalIgnoreCase)) continue;
            if (VirginiaAreas.ForRace(row[locality], row[office], row[district]) is not { } area) continue;

            var title = Office(row[locality], row[office], row[district], area);
            // The rest of someone else's term is a separate race from the full term. Older lists only call it "Special".
            if (unexpired >= 0 && row[unexpired] != "" || Special.IsMatch(row[office])) title += " (unexpired term)";
            if (primary) title = PrimaryCalendar.OfficeName(title, row[party]);
            races.Add(new LocalRace(title, area, [new LocalCandidate(row[name], PrimaryCalendar.PartyName(row[party]))]));
        }
        return races;
    }

    /// <summary>Statewide and General Assembly races, whose lists have no locality.</summary>
    private static List<LocalRace> ReadStateRaces(string page, bool primary)
    {
        var table = ReadTable(page);
        var (office, district, name) = (table.Column("Office Title"), table.Column("District"), table.Column("Candidate Name", "Name"));
        var party = table.Column("Political Party", "Candidate Party", "Political Party Descr");
        var status = table.OptionalColumn("Candidate Status");

        var races = new List<LocalRace>();
        foreach (var row in table.Rows)
        {
            if (status >= 0 && !row[status].Equals("Qualified", StringComparison.OrdinalIgnoreCase)) continue;
            if (StateRace(row[office], row[district]) is not { } race) continue;
            var title = race.Office + (Special.IsMatch(row[office]) ? " (unexpired term)" : "");
            if (primary) title = PrimaryCalendar.OfficeName(title, row[party]);
            races.Add(new LocalRace(title, race.Area, [new LocalCandidate(row[name], PrimaryCalendar.PartyName(row[party]))]));
        }
        return races;
    }

    /// <summary>A statewide or General Assembly office, or null for any other, such as a federal office.</summary>
    public static (string Office, string Area)? StateRace(string office, string district)
    {
        var title = Special.Replace(office.Trim(), "").Trim();
        if (Regex.IsMatch(title, @"House of Delegates", RegexOptions.IgnoreCase)) return StateRaces.House("VA", district);
        if (Regex.IsMatch(title, @"Senate of Virginia|State Senate", RegexOptions.IgnoreCase)) return StateRaces.Senate("VA", district);
        return title.ToLowerInvariant() switch
        {
            "governor" => StateRaces.Statewide("VA", "Governor"),
            "lieutenant governor" => StateRaces.Statewide("VA", "Lieutenant Governor"),
            "attorney general" => StateRaces.Statewide("VA", "Attorney General"),
            _ => null
        };
    }

    /// <summary>"CHESTERFIELD COUNTY", "Member Board of Supervisors" and "Dale District" become "Chesterfield County, Member Board of Supervisors, Dale District".</summary>
    private static string Office(string locality, string office, string district, string area)
    {
        // "Special" is said by "(unexpired term)".
        var title = Regex.Replace(Special.Replace(office.Trim(), ""), @"\.$", "");
        if (VirginiaAreas.TownName(area) is { } town)
        {
            // "Mayor - Belle Haven" and "Member Town Council, Buchanan" name the town again.
            title = Regex.Replace(title, @"\s*(?:-+|,)\s*(?:Town of )?[A-Z][\w .']*$", m => m.Value.Contains("At Large", StringComparison.OrdinalIgnoreCase) ? m.Value : "");
            return $"Town of {town}, {title}";
        }

        var place = OfficeNames.WithoutCapitals(district);

        var county = OfficeNames.WithoutCapitals(locality.Replace("&", "and"));
        // A shared office such as "Galax City, Grayson County" keeps both names.
        if (area.Count(c => c == ':') == 2) return place.Contains(',') ? $"{title} ({place})" : $"{county}, {title}";
        return $"{county}, {title}, {OfficeNames.Display(place)}";
    }

    // --- Referendums ---

    private static List<LocalQuestion> ReadQuestions(string page, string url)
    {
        var table = ReadTable(page);
        var (locality, title) = (table.Column("Locality", "Locality Name"), table.Column("Referendum Title", "Election Question Title", "Question Title"));
        var text = table.Column("Referendum Text", "Election Question Descr", "Question");
        var (area, active) = (table.OptionalColumn("Referendum Area"), table.OptionalColumn("Active"));

        var questions = new List<LocalQuestion>();
        foreach (var row in table.Rows)
        {
            if (active >= 0 && row[active].Equals("No", StringComparison.OrdinalIgnoreCase)) continue;
            if (VirginiaAreas.ForReferendum(row[locality], area >= 0 ? row[area] : null, row[text]) is not { } place) continue;

            var county = place == StateHelper.DivisionId("VA") ? "Virginia" : OfficeNames.WithoutCapitals(row[locality].Replace("&", "and"));
            var name = OfficeNames.WithoutCapitals(row[title]);
            // "[]YES []NO" are the ballot's boxes.
            var question = Regex.Replace(row[text], @"\s*\[\s*\]\s*(YES|NO)\b", "", RegexOptions.IgnoreCase).Trim();
            questions.Add(new LocalQuestion(name.Contains(county, StringComparison.OrdinalIgnoreCase) ? name : $"{county}, {name}", question, place, url));
        }
        return questions;
    }

    // --- Tables ---

    private sealed class Table(string[] header, List<string[]> rows)
    {
        public List<string[]> Rows { get; } = rows;

        public int Column(params string[] names) => OptionalColumn(names) is var i and >= 0 ? i
            : throw new InvalidDataException($"The list has no {names[0]} column.");

        public int OptionalColumn(params string[] names) =>
            names.Select(n => Array.FindIndex(header, h => h.Equals(n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(i => i >= 0, -1);
    }

    /// <summary>Reads the page's first table, whose first row names the columns.</summary>
    private static Table ReadTable(string page)
    {
        var table = Regex.Match(page, "<table.*?</table>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!table.Success) throw new InvalidDataException("The list has no table.");
        var rows = Regex.Matches(table.Value, "<tr.*?</tr>", RegexOptions.Singleline | RegexOptions.IgnoreCase)
            .Select(r => Regex.Matches(r.Value, "<t[dh][^>]*>(.*?)</t[dh]>", RegexOptions.Singleline | RegexOptions.IgnoreCase)
                .Select(c => Text(c.Groups[1].Value)).ToArray())
            .ToList();
        if (rows.Count == 0) throw new InvalidDataException("The list is empty.");
        // Empty cells at the end of a row are often left out.
        var width = rows[0].Length;
        return new Table(rows[0], rows.Skip(1).Where(r => r.Length <= width).Select(r => r.Concat(Enumerable.Repeat("", width - r.Length)).ToArray()).ToList());
    }

    private static string Text(string html) => Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim();
}
