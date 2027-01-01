using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Coffeehouse.Api.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.VisualBasic.FileIO;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Reads the candidate list (CSV) and referendum lists (PDF) that the North Carolina State Board of Elections publishes for each
/// year: statewide offices, the General Assembly, local offices, and local and statewide referendums. Federal offices come from
/// the FEC. Only whole files are downloaded, so nothing about the voter is sent.
/// </summary>
public class NorthCarolinaElectionFiles : ILocalElectionSource
{
    private const string BaseUrl = "https://s3.amazonaws.com/dl.ncsbe.gov";
    private const string CacheKey = "north_carolina_elections";

    // The candidate list is in the Windows character set.
    private static readonly Encoding FileEncoding = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<NorthCarolinaElectionFiles> _logger;

    public NorthCarolinaElectionFiles(HttpClient httpClient, IMemoryCache cache, ILogger<NorthCarolinaElectionFiles> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    public string State => "NC";

    public string Source => BallotSources.NorthCarolina;

    public async Task<List<LocalElection>> GetUpcomingAsync(DateTime today)
    {
        if (!_cache.TryGetValue(CacheKey, out List<LocalElection>? elections) || elections == null)
        {
            elections = new();
            var succeeded = true;
            // Filing for a March primary starts in December of the year before.
            foreach (var year in new[] { today.Year, today.Year + 1 })
            {
                try
                {
                    elections.AddRange(await ReadYearAsync(year, today));
                }
                catch (Exception ex)
                {
                    // The files can be unreadable in many ways. Anything already stored for that year is kept.
                    _logger.LogWarning(ex, "Could not read North Carolina's election files for {Year}.", year);
                    succeeded = false;
                }
            }
            // Candidates can change until Election Day. After a failure, wait a little so every ballot isn't slowed down.
            _cache.Set(CacheKey, elections, succeeded ? TimeSpan.FromHours(6) : TimeSpan.FromMinutes(5));
        }
        return elections.Where(e => e.Date >= today).ToList();
    }

    private async Task<List<LocalElection>> ReadYearAsync(int year, DateTime today)
    {
        var files = await ListFilesAsync($"Elections/{year}/Candidate Filing/");

        var races = new List<(DateTime Date, LocalRace Race)>();
        if (files.FirstOrDefault(f => f.EndsWith($"/Candidate_Listing_{year}.csv", StringComparison.OrdinalIgnoreCase)) is { } candidates)
        {
            races = ReadRaces(FileEncoding.GetString(await DownloadAsync(candidates)));
        }

        var questions = new List<(DateTime Date, LocalQuestion Question)>();
        foreach (var file in files)
        {
            if (ReferendumDate(file) is { } date && date >= today)
            {
                Func<string, string?> area = file.Contains("/statewide_", StringComparison.OrdinalIgnoreCase)
                    ? _ => StateHelper.DivisionId("NC")
                    : NorthCarolinaAreas.ForReferendum;
                questions.AddRange(ReadQuestions(await DownloadAsync(file), Url(file), area).Select(q => (date, q)));
            }
        }

        return races.Select(r => r.Date).Concat(questions.Select(q => q.Date)).Where(d => d >= today).Distinct().Order()
            .Select(date => new LocalElection(ElectionName(date), date,
                races.Where(r => r.Date == date).Select(r => r.Race).ToList(),
                questions.Where(q => q.Date == date).Select(q => q.Question).ToList()))
            .ToList();
    }

    private static string ElectionName(DateTime date) => (date.Year % 2 == 0, date.Month) switch
    {
        (true, 3 or 5) => $"{date.Year} North Carolina Primary Election",
        (true, 11) => $"{date.Year} North Carolina General Election",
        _ => $"{date.ToString("MMMM yyyy", CultureInfo.InvariantCulture)} North Carolina Local Elections"
    };

    private static string Url(string file) => $"{BaseUrl}/{string.Join('/', file.Split('/').Select(Uri.EscapeDataString))}";

    private async Task<byte[]> DownloadAsync(string file) => await _httpClient.GetByteArrayAsync(Url(file));

    private async Task<List<string>> ListFilesAsync(string folder)
    {
        var list = XDocument.Parse(await _httpClient.GetStringAsync($"{BaseUrl}?max-keys=1000&prefix={Uri.EscapeDataString(folder)}"));
        return list.Descendants().Where(e => e.Name.LocalName == "Key").Select(e => e.Value).ToList();
    }

    /// <summary>
    /// Returns the date in a name such as referendums_20261103.pdf, referendums_11042025.pdf or, for the statewide list,
    /// statewide_referendums_20261103.pdf; null for other files.
    /// </summary>
    private static DateTime? ReferendumDate(string file)
    {
        var digits = Regex.Match(file, @"/(?:statewide_)?referendums_(\d{8})\.pdf$", RegexOptions.IgnoreCase).Groups[1].Value;
        return DateTime.TryParseExact(digits, digits.StartsWith("20") ? "yyyyMMdd" : "MMddyyyy", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date) ? date : null;
    }

    private static List<(DateTime, LocalRace)> ReadRaces(string csv)
    {
        using var parser = new TextFieldParser(new StringReader(csv)) { Delimiters = [","], HasFieldsEnclosedInQuotes = true };
        var header = parser.ReadFields() ?? [];
        // The file also has candidates' home addresses and phone numbers, which aren't read.
        int Column(string name) => Array.IndexOf(header, name) is var i and >= 0 ? i : throw new InvalidDataException($"The candidate list has no {name} column.");
        var (day, county, contest, name) = (Column("election_dt"), Column("county_name"), Column("contest_name"), Column("name_on_ballot"));
        var (contestParty, party, primary) = (Column("party_contest"), Column("party_candidate"), Column("has_primary"));

        var entries = new List<(DateTime Date, string Office, string AreaId, LocalCandidate Candidate)>();
        while (parser.ReadFields() is { } row)
        {
            var isPrimary = row[primary] == "TRUE";
            string office, area;
            if (NorthCarolinaAreas.ForContest(row[contest], row[county], isPrimary) is { } local) (office, area) = (OfficeNames.Display(row[contest]), local);
            else if (StateRace(row[contest]) is { } state) (office, area) = state;
            else continue;

            if (isPrimary) office = PrimaryCalendar.OfficeName(office, PartyName(row[contestParty]));
            entries.Add((DateTime.ParseExact(row[day], "MM/dd/yyyy", CultureInfo.InvariantCulture), office, area,
                new LocalCandidate(row[name].Trim(), PartyName(row[party]) ?? "Nonpartisan")));
        }

        // A race that reaches into several counties is listed once for each.
        return entries.GroupBy(e => (e.Date, e.Office, e.AreaId))
            .Select(g => (g.Key.Date, new LocalRace(g.Key.Office, g.Key.AreaId, g.Select(e => e.Candidate).Distinct().ToList())))
            .ToList();
    }

    /// <summary>
    /// A statewide or General Assembly contest, such as "NC STATE SENATE DISTRICT 01", "NC HOUSE OF REPRESENTATIVES DISTRICT 120"
    /// or "NC COURT OF APPEALS JUDGE SEAT 01"; null for any other.
    /// </summary>
    public static (string Office, string Area)? StateRace(string contest)
    {
        var text = Regex.Replace(contest, @"\s+", " ").Trim().ToUpperInvariant();
        var unexpired = Regex.IsMatch(text, @"\(UNEXPIRED[^)]*\)") ? " (unexpired term)" : "";
        text = Regex.Replace(text, @"\s*\((UNEXPIRED|VOTE)[^)]*\)", "").Trim();
        if (!text.StartsWith("NC ")) return null;
        (string Office, string Area)? race = Regex.Match(text, @"^NC (STATE SENATE|HOUSE OF REPRESENTATIVES) DISTRICT (\d+)$") is { Success: true } seat
            ? seat.Groups[1].Value == "STATE SENATE" ? StateRaces.Senate("NC", seat.Groups[2].Value) : StateRaces.House("NC", seat.Groups[2].Value)
            // The Council of State and the appellate courts. Anything else with a district isn't elected statewide.
            : text.Contains("DISTRICT") ? null
            : StateRaces.Statewide("NC", OfficeNames.Display(text[3..]));
        return race is { } r ? (r.Office + unexpired, r.Area) : null;
    }

    private static string? PartyName(string code) => code.Trim() switch
    {
        "" => null,
        "DEM" => "Democratic",
        "REP" => "Republican",
        "LIB" => "Libertarian",
        "GRE" => "Green",
        "CST" => "Constitution",
        "UNA" => "Unaffiliated",
        var other => other
    };

    /// <summary>
    /// Reads the questions by their position on the page. The title is at the left edge, the choices ("For") are indented,
    /// and the text of each choice is to their right.
    /// </summary>
    /// <param name="areaOf">The area that votes on a question, from its title.</param>
    private static List<LocalQuestion> ReadQuestions(byte[] pdf, string url, Func<string, string?> areaOf)
    {
        const double choiceLeft = 60, textLeft = 165, countySize = 9;
        var found = new List<(string Title, List<(string Choice, StringBuilder Text)> Choices)>();

        using var document = PdfDocument.Open(pdf);
        foreach (var line in document.GetPages().SelectMany(Lines))
        {
            var first = line[0].Letters[0];
            var text = string.Join(' ', line.Select(w => w.Text));
            if (first.StartBaseLine.X < choiceLeft)
            {
                // Skip county headings, page headings and the date at the bottom.
                if (first.PointSize > countySize || text.Contains("BOARD OF ELECTIONS") || text != text.ToUpperInvariant()) continue;
                found.Add((text, new()));
            }
            else if (found.Count > 0 && first.PointSize < countySize && !text.StartsWith("CHOICE DESCRIPTION") && !text.StartsWith("CONT_CAND_rpt"))
            {
                var choice = string.Join(' ', line.Where(w => w.BoundingBox.Left < textLeft).Select(w => w.Text));
                var choices = found[^1].Choices;
                if (choice.Length > 0) choices.Add((choice, new()));
                if (choices.Count > 0) choices[^1].Text.Append(' ').AppendJoin(' ', line.Where(w => w.BoundingBox.Left >= textLeft).Select(w => w.Text));
            }
        }
        if (found.Count == 0 || found.Any(q => q.Choices.Count == 0)) throw new InvalidDataException("The referendum list has a different layout.");

        var questions = new List<LocalQuestion>();
        foreach (var (title, choices) in found)
        {
            if (areaOf(title) is not { } area) continue;
            // Every choice usually repeats the question.
            var texts = choices.Select(c => c.Text.ToString().Trim()).ToList();
            var text = texts.Distinct().Count() == 1 ? texts[0] : string.Join("\n", choices.Zip(texts, (c, t) => $"{c.Choice}: {t}"));
            questions.Add(new LocalQuestion(OfficeNames.Display(title), text, area, url));
        }
        return questions.DistinctBy(q => (q.Title, q.AreaId)).ToList();
    }

    private static IEnumerable<List<Word>> Lines(Page page) => page.GetWords()
        .GroupBy(w => Math.Round(w.Letters[0].StartBaseLine.Y))
        .OrderByDescending(g => g.Key)
        .Select(g => g.OrderBy(w => w.BoundingBox.Left).ToList());
}
