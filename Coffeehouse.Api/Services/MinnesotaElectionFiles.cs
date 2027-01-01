using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Coffeehouse.Api.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Reads the election files that the Minnesota Secretary of State publishes as plain text, with one folder per election day:
/// statewide offices, the Supreme Court and Court of Appeals, the Legislature, local offices, and local questions and
/// constitutional amendments. Federal offices come from the FEC. Only whole files are downloaded, so nothing about the voter
/// is sent.
/// </summary>
public class MinnesotaElectionFiles : ILocalElectionSource
{
    private const string BaseUrl = "https://electionresultsfiles.sos.mn.gov";

    /// <summary>How far ahead to look for files.</summary>
    private const int DaysAhead = 90;

    // The files are in the Windows character set.
    private static readonly Encoding FileEncoding = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    /// <summary>
    /// Offices elected by a whole city, township or school district. Any other title must match one of the districts
    /// in <see cref="LocalArea"/> or <see cref="CountyArea"/>, or the race is left out.
    /// </summary>
    private static readonly Regex WholeAreaOffice = new(
        @"^(Special Election for )?(Mayor|(City|Town) (Clerk|Treasurer|Clerk - Treasurer)"
        + @"|(Council Member|Town Supervisor|School Board Member)( At Large)?( (Seat|Position) \w+)?"
        + @"|Board of Public Works|Utility Board Commissioner|Board of Estimate and Taxation|Park and Recreation Commissioner At Large)$", RegexOptions.IgnoreCase);

    private static readonly Regex WholeCountyOffice = new(
        @"^(Special Election for )?County (Sheriff|Attorney|Auditor|Auditor/Treasurer|Treasurer|Recorder|Surveyor|Coroner)$", RegexOptions.IgnoreCase);

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<MinnesotaElectionFiles> _logger;

    public MinnesotaElectionFiles(HttpClient httpClient, IMemoryCache cache, ILogger<MinnesotaElectionFiles> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    public string State => "MN";

    public string Source => BallotSources.Minnesota;

    /// <summary>Returns the upcoming elections that have files. Elections that could not be read are left out.</summary>
    public async Task<List<LocalElection>> GetUpcomingAsync(DateTime today)
    {
        var dates = ElectionDays(today.Year).Concat(ElectionDays(today.Year + 1))
            .Where(d => d >= today && d <= today.AddDays(DaysAhead));
        var elections = new List<LocalElection>();
        foreach (var date in dates)
        {
            // Without files, anything already stored is kept.
            if (await GetAsync(date) is { } election && election.Races.Count + election.Questions.Count > 0) elections.Add(election);
        }
        return elections;
    }

    /// <summary>
    /// The days Minnesota law allows for local elections. Townships that vote in March run their own elections,
    /// which are not in the state's files.
    /// </summary>
    public static IEnumerable<DateTime> ElectionDays(int year)
    {
        foreach (var month in new[] { 2, 4, 5, 8 }) yield return FirstTuesday(new DateTime(year, month, 1)).AddDays(7);
        // The Tuesday after the first Monday.
        yield return FirstTuesday(new DateTime(year, 11, 2));
    }

    private static string ElectionName(DateTime date) => date.Month switch
    {
        8 => $"{date.Year} Minnesota Primary Election",
        11 => $"{date.Year} Minnesota General Election",
        _ => $"{date.Year} Minnesota Special Elections"
    };

    private static DateTime FirstTuesday(DateTime from) => from.AddDays(((int)DayOfWeek.Tuesday - (int)from.DayOfWeek + 7) % 7);

    private async Task<LocalElection?> GetAsync(DateTime date)
    {
        var cacheKey = $"minnesota_election_{date:yyyyMMdd}";
        if (_cache.TryGetValue(cacheKey, out LocalElection? cached)) return cached;

        LocalElection? election = null;
        var succeeded = false;
        try
        {
            var folder = $"{BaseUrl}/{date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}";
            var questionsUrl = $"{folder}/BallotQuestions.txt";
            var local = await ReadRowsAsync($"{folder}/localcandtbl.txt");
            var county = await ReadRowsAsync($"{folder}/cand.txt");
            var questions = await ReadRowsAsync(questionsUrl);

            election = new LocalElection(ElectionName(date), date, ReadRaces(local, county, date.Month == 8), ReadQuestions(questions, questionsUrl));
            succeeded = true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Could not read Minnesota's election files for {Date:yyyy-MM-dd}.", date);
        }

        // Candidates can change until Election Day. After a failure, wait a little so every ballot isn't slowed down.
        _cache.Set(cacheKey, election, succeeded ? TimeSpan.FromHours(6) : TimeSpan.FromMinutes(5));
        return election;
    }

    /// <summary>Returns the rows of a file, or no rows if it isn't published.</summary>
    private async Task<List<string[]>> ReadRowsAsync(string url)
    {
        using var response = await _httpClient.GetAsync(url);
        if (response.StatusCode == HttpStatusCode.NotFound) return new();
        response.EnsureSuccessStatusCode();

        return FileEncoding.GetString(await response.Content.ReadAsByteArrayAsync())
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r').Split(';').Select(value => value.Trim()).ToArray())
            .ToList();
    }

    /// <param name="primary">Whether it is the August primary, where each party has its own race for a partisan office.</param>
    private static List<LocalRace> ReadRaces(List<string[]> local, List<string[]> county, bool primary)
    {
        var entries = new List<(string Office, string AreaId, LocalCandidate Candidate)>();

        // Candidate ID; name; office ID; office; county; city or township; school district
        foreach (var row in local.Where(r => r.Length >= 7))
        {
            // Ranked-choice races are listed once per choice, with the same candidates.
            var office = row[3].Replace(" First Choice", "", StringComparison.OrdinalIgnoreCase);
            if (LocalArea(office, row[5], row[6]) is { } area)
            {
                entries.Add((office, area, new LocalCandidate(row[1], "Nonpartisan")));
            }
        }

        // Candidate ID; name; office ID; office; county (88 = more than one); party number; party
        foreach (var row in county.Where(r => r.Length >= 7))
        {
            var party = row[6] == "NP" ? "Nonpartisan" : row[6];
            if (row[4] != "88")
            {
                if (CountyArea(row[3], row[4]) is { } area) entries.Add((row[3], area, new LocalCandidate(row[1], party)));
            }
            else if (StateRace(row[3]) is { } state)
            {
                var office = primary && party != "Nonpartisan" ? PrimaryCalendar.OfficeName(state.Office, PartyName(party)) : state.Office;
                entries.Add((office, state.Area, new LocalCandidate(row[1], PartyName(party))));
            }
        }

        return entries
            .Where(e => e.Candidate.Name.Length > 0 && !e.Candidate.Name.Equals("WRITE-IN", StringComparison.OrdinalIgnoreCase))
            .GroupBy(e => (e.Office, e.AreaId))
            .Select(g => new LocalRace(g.Key.Office, g.Key.AreaId, g.Select(e => e.Candidate).Distinct().ToList()))
            .ToList();
    }

    /// <summary>
    /// A statewide, appellate court or Legislature office, such as "Governor & Lt Governor", "State Representative District 10A"
    /// or "Associate Justice - Supreme Court 4"; null for any other. District court judges are elected by judicial district,
    /// which isn't mapped.
    /// </summary>
    public static (string Office, string Area)? StateRace(string office)
    {
        office = Regex.Replace(office, @"\s+", " ").Trim();
        var special = Regex.IsMatch(office, "^Special Election for ", RegexOptions.IgnoreCase) ? " (special election)" : "";
        office = Regex.Replace(office, "^Special Election for ", "", RegexOptions.IgnoreCase);
        (string Office, string Area)? race = office switch
        {
            _ when Regex.Match(office, @"^State Senator District (\d+)$", RegexOptions.IgnoreCase) is { Success: true } senate =>
                StateRaces.Senate("MN", senate.Groups[1].Value),
            _ when Regex.Match(office, @"^State Representative District (\d+[AB])$", RegexOptions.IgnoreCase) is { Success: true } house =>
                StateRaces.House("MN", house.Groups[1].Value),
            "Governor & Lt Governor" => StateRaces.Statewide("MN", "Governor and Lieutenant Governor"),
            "Secretary of State" or "State Auditor" or "Attorney General" => StateRaces.Statewide("MN", office),
            _ when Regex.Match(office, @"^(Chief Justice|Associate Justice) - Supreme Court(?: (\d+))?$", RegexOptions.IgnoreCase) is { Success: true } justice =>
                StateRaces.Statewide("MN", $"Supreme Court {justice.Groups[1].Value}" + (justice.Groups[2].Success ? $", Seat {justice.Groups[2].Value}" : "")),
            _ when Regex.Match(office, @"^Judge - Court of Appeals (\d+)$", RegexOptions.IgnoreCase) is { Success: true } appeals =>
                StateRaces.Statewide("MN", $"Court of Appeals Judge, Seat {appeals.Groups[1].Value}"),
            _ => null
        };
        return race is { } r ? (r.Office + special, r.Area) : null;
    }

    /// <summary>The file gives parties by their abbreviations.</summary>
    private static string PartyName(string party) => party switch
    {
        "DFL" => "Democratic-Farmer-Labor",
        "R" => "Republican",
        "LIB" => "Libertarian",
        "GP" => "Green",
        "IND" => "Independence-Alliance",
        "FI" => "Forward",
        "NP" or "Nonpartisan" => "Nonpartisan",
        _ => party
    };

    private static List<LocalQuestion> ReadQuestions(List<string[]> rows, string url)
    {
        var questions = new List<LocalQuestion>();
        // County (88 = statewide); office ID; city or township; school district; number; subject; text
        foreach (var row in rows.Where(r => r.Length >= 7))
        {
            var statewide = row[0] == "88" && (row[2] + row[3]).Length == 0;
            var area = statewide ? StateHelper.DivisionId("MN") : AreaId(row[2], row[3], row[4]) ?? (row[0] == "88" ? null : MinnesotaAreas.County(row[0]));
            if (area == null || !statewide && (row[2] + row[3]).Length == 0 && !row[4].StartsWith("COUNTY QUESTION", StringComparison.OrdinalIgnoreCase)) continue;

            // "CITY QUESTION 1 (Hopkins)" becomes "City Question 1 (Hopkins)".
            var note = row[4].IndexOf('(');
            var number = note < 0 ? row[4] : row[4][..note];
            var title = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(number.ToLowerInvariant()) + (note < 0 ? "" : row[4][note..]);
            questions.Add(new LocalQuestion(row[5].Length > 0 ? $"{title}: {row[5]}" : title, string.Join("; ", row.Skip(6)).Trim(), area, url));
        }
        // A school district's question is listed once for each county it reaches into.
        return questions.DistinctBy(q => (q.Title, q.AreaId)).ToList();
    }

    /// <summary>Returns the area that elects a city, township, school or hospital office, or null if it isn't known.</summary>
    private static string? LocalArea(string office, string city, string school)
    {
        var title = WithoutNotes(office);
        if (WholeAreaOffice.IsMatch(title)) return AreaId(city, school, office);

        if (city.Length > 0)
        {
            // Each of these cities calls its wards something different.
            if (Number(title, "Council Member (?:Ward|District|Precinct)") is { } ward) return MinnesotaAreas.Ward(city, ward);
            if (Number(title, "Park and Recreation Commissioner District") is { } park) return MinnesotaAreas.Park(city, park);
            if (title.EndsWith("Hospital District Board Member")) return MinnesotaAreas.HospitalCity(city);
        }
        else if (title.EndsWith("Hospital District Board Member At Large", StringComparison.OrdinalIgnoreCase))
        {
            return MinnesotaAreas.Hospital(Regex.Match(office, @"\(([^)]+)\)").Groups[1].Value);
        }
        return null;
    }

    /// <summary>Returns the area that elects a county office, or null if it isn't known.</summary>
    private static string? CountyArea(string office, string county)
    {
        var title = WithoutNotes(office);
        if (WholeCountyOffice.IsMatch(title)) return MinnesotaAreas.County(county);
        if (Number(title, "County Commissioner District") is { } commissioner) return MinnesotaAreas.Commissioner(county, commissioner);
        if (Number(title, "County Park Commissioner District") is { } park) return MinnesotaAreas.Park(county, park);
        if (Number(title, "Soil and Water Supervisor District") is { } soil)
        {
            return MinnesotaAreas.Soil(county, Regex.Match(office, @"\((North|South|East|West)\)").Groups[1].Value, soil);
        }
        return null;
    }

    /// <summary>Returns "3" for "Council Member Ward 3", or null if the title is for a different office.</summary>
    private static string? Number(string title, string office) =>
        Regex.Match(title, $@"^(?:Special Election for )?{office} (\w+)$") is { Success: true } match ? match.Groups[1].Value : null;

    private static string? AreaId(string city, string school, string title)
    {
        if (city.Length > 0) return MinnesotaAreas.City(city);
        if (school.Length == 0) return null;

        return Regex.Match(title, @"\(([ISC])SD #").Groups[1].Value switch
        {
            "I" => MinnesotaAreas.School("01", school),
            "C" => MinnesotaAreas.School("02", school),
            "S" => MinnesotaAreas.School("03", school),
            _ => null
        };
    }

    /// <summary>Removes the place and number of seats: "Council Member (Ada) (Elect 4)" becomes "Council Member".</summary>
    private static string WithoutNotes(string office) => office.Split('(')[0].Trim();
}
