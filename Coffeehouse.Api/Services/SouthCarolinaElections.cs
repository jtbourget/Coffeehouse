using System.Globalization;
using System.Net;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Coffeehouse.Api.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Reads the South Carolina Election Commission's candidate tracking (vrems.scvotes.sc.gov), where counties and towns enter
/// every candidate who files, and its list of referendums. Kept: statewide offices such as Governor, state House and Senate,
/// county offices and county council, solicitors, school boards, towns and their councils, and statewide amendments and
/// county, town and school district questions. Federal races come from the FEC. Special purpose districts
/// (fire, water, sewer) and races whose district can't be told from the office's name are left out. Everything is read for
/// the whole state, so nothing about the voter is sent.
/// </summary>
public class SouthCarolinaElections : ILocalElectionSource
{
    private const string Site = "https://vrems.scvotes.sc.gov/Candidate/";
    private const string CacheKey = "south_carolina_elections";

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<SouthCarolinaElections> _logger;

    public SouthCarolinaElections(HttpClient httpClient, IMemoryCache cache, ILogger<SouthCarolinaElections> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    public string State => "SC";

    public string Source => BallotSources.SouthCarolina;

    /// <summary>Candidates who won't be on the ballot.</summary>
    private static readonly string[] OffTheBallot =
    [
        "Withdrew", "Deceased", "Not Certified", "Decertified", "Disqualified", "Petition Failed", "Defeated In Primary", "Defeated At Convention"
    ];

    /// <summary>Federal offices, which come from the FEC.</summary>
    private static readonly Regex Federal = new(@"^(U\.? ?S\.? |United States|President|Congress)", RegexOptions.IgnoreCase);

    /// <summary>Offices elected by the whole state, by the start of their name in the list, and the name shown.</summary>
    private static readonly (Regex Office, string Name)[] StateOffices =
    [
        // Elected together on one ticket since 2018.
        (new(@"^Governor and Lieutenant Governor\b", RegexOptions.IgnoreCase), "Governor and Lieutenant Governor"),
        (new(@"^Governor\b", RegexOptions.IgnoreCase), "Governor"),
        (new(@"^Lieutenant Governor\b", RegexOptions.IgnoreCase), "Lieutenant Governor"),
        (new(@"^Secretary of State\b", RegexOptions.IgnoreCase), "Secretary of State"),
        (new(@"^State Treasurer\b", RegexOptions.IgnoreCase), "State Treasurer"),
        (new(@"^Attorney General\b", RegexOptions.IgnoreCase), "Attorney General"),
        (new(@"^Comptroller General\b", RegexOptions.IgnoreCase), "Comptroller General"),
        (new(@"^(State )?Superintendent of Education\b", RegexOptions.IgnoreCase), "State Superintendent of Education"),
        (new(@"^Commissioner of Agriculture\b", RegexOptions.IgnoreCase), "Commissioner of Agriculture")
    ];

    /// <summary>County-wide offices by the start of their name in the list, and the name shown after the county's.</summary>
    private static readonly (Regex Office, string Name)[] CountyOffices =
    [
        (new(@"^Sheriff\b", RegexOptions.IgnoreCase), "Sheriff"),
        (new(@"^Probate Judge\b", RegexOptions.IgnoreCase), "Probate Judge"),
        (new(@"^(County )?Auditor\b", RegexOptions.IgnoreCase), "Auditor"),
        (new(@"^(County )?Treasurer\b", RegexOptions.IgnoreCase), "Treasurer"),
        (new(@"^Coroner\b", RegexOptions.IgnoreCase), "Coroner"),
        (new(@"^Clerk of Court\b", RegexOptions.IgnoreCase), "Clerk of Court"),
        (new(@"^Register of Deeds\b", RegexOptions.IgnoreCase), "Register of Deeds"),
        (new(@"^County Supervisor\b", RegexOptions.IgnoreCase), "Supervisor"),
        // Soil and water district commissioners are elected by the whole county.
        (new(@"^Soil and Water\b", RegexOptions.IgnoreCase), "Soil and Water District Commission")
    ];

    /// <param name="Kind">"Local", "Special" or "General".</param>
    private record ElectionInfo(string Id, string Name, DateTime Date, string Kind);

    /// <summary>What is on the ballot on one day.</summary>
    private sealed class Day
    {
        public Dictionary<(string Office, string Area), List<LocalCandidate>> Races { get; } = new();
        public List<LocalQuestion> Questions { get; } = new();
        public bool AnyGeneral { get; set; }
        public bool AllPrimaries { get; set; } = true;

        public void Add(string office, string area, LocalCandidate person)
        {
            if (!Races.TryGetValue((office, area), out var list)) Races[(office, area)] = list = new List<LocalCandidate>();
            if (person.Name != "" && !list.Contains(person)) list.Add(person);
        }
    }

    private record Row(string Election, string Office, string Counties, string Name, string Party, string Filed, string Status);

    public async Task<List<LocalElection>> GetUpcomingAsync(DateTime today)
    {
        if (!_cache.TryGetValue(CacheKey, out List<LocalElection>? elections) || elections == null)
        {
            try
            {
                elections = await ReadAsync(today);
                // Candidates file and withdraw until shortly before Election Day.
                _cache.Set(CacheKey, elections, TimeSpan.FromHours(6));
            }
            catch (Exception ex)
            {
                // The site can be down or change shape. Returning no elections keeps what is stored, and waiting a little
                // before trying again keeps every ballot from being slowed down.
                _logger.LogWarning(ex, "Could not read South Carolina's candidate tracking.");
                elections = new List<LocalElection>();
                _cache.Set(CacheKey, elections, TimeSpan.FromMinutes(5));
            }
        }
        return elections.Where(e => e.Date >= today).ToList();
    }

    private async Task<List<LocalElection>> ReadAsync(DateTime today)
    {
        var upcoming = new List<ElectionInfo>();
        foreach (var kind in new[] { "Local", "Special", "General" })
        {
            // Asking for a year with no elections of a kind is answered with an error page.
            var years = await GetJsonAsync<List<ListedYear>>($"GetYearsByElectionType?electionType={kind}") ?? [];
            foreach (var year in years.Select(y => y.ElectionYear).Where(y => y >= today.Year).Distinct())
            {
                var listed = await GetJsonAsync<List<ListedElection>>($"GetElections?electionType={kind}&year={year}") ?? [];
                upcoming.AddRange(listed
                    .Where(e => e.ElectionId != null && e.ElectionDate >= today.Date)
                    .Select(e => new ElectionInfo(e.ElectionId!, (e.ElectionName ?? "").Trim(), e.ElectionDate.Date, kind)));
            }
        }

        var days = new SortedDictionary<DateTime, Day>();
        Day DayOf(DateTime date) => days.TryGetValue(date, out var day) ? day : days[date] = new Day();

        // Candidates in a primary that is still ahead, who are also listed for the election after it but aren't on its ballot yet.
        var inEarlierPrimary = new HashSet<(string Office, string Name)>();
        foreach (var group in upcoming.DistinctBy(e => e.Id).GroupBy(e => e.Date).OrderBy(g => g.Key))
        {
            var date = group.Key.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);
            var rows = Rows(await PostAsync("CandidateSearchDate/", [("ElectionDate", date)]), "gridCandidateSearch");
            var kinds = group.GroupBy(e => e.Name).ToDictionary(g => g.Key, g => g.First().Kind);

            // A town's or county's own primary has its own election; its candidates are also listed under the election they
            // run in later, so the primary's own list tells who is in it that day.
            var inPrimary = new HashSet<(string Office, string Name)>();
            foreach (var primary in group.Where(e => e.Name.Contains("Primary", StringComparison.OrdinalIgnoreCase)))
            {
                var listed = Rows(await PostAsync("CandidateSearch/", [("ElectionId", primary.Id), ("SelectedOffice", "-1")]), "gridCandidateSearch");
                inPrimary.UnionWith(listed.Select(r => (r.Office, r.Name)));
            }
            // The state primary has no election of its own: candidates for the general election's party nominations are listed
            // under it until they win or lose the primary in June.
            var statePrimary = PrimaryCalendar.ForState(State).Where(p => p.Date >= today.Date && p.Date < group.Key).MinBy(p => p.Date);

            var day = DayOf(group.Key);
            day.AnyGeneral |= group.Any(e => e.Kind == "General");
            day.AllPrimaries &= group.All(e => e.Name.Contains("Primary", StringComparison.OrdinalIgnoreCase));
            foreach (var row in rows)
            {
                if (OffTheBallot.Any(s => row.Status.StartsWith(s, StringComparison.OrdinalIgnoreCase))) continue;
                if (Race(row.Office, row.Counties, row.Filed, row.Election) is not { } race) continue;
                var party = PartyName(row.Party);
                var person = new LocalCandidate(PersonName(row.Name), party);
                var partisan = party is not ("Nonpartisan" or "");
                if (partisan && statePrimary != null && kinds.GetValueOrDefault(row.Election) == "General")
                {
                    var primaryDay = DayOf(statePrimary.Date);
                    primaryDay.Add(PrimaryCalendar.OfficeName(race.Office, party), race.Area, person);
                    continue;
                }
                var primary = inPrimary.Contains((row.Office, row.Name));
                if (!primary && inEarlierPrimary.Contains((row.Office, row.Name))) continue;
                day.Add(partisan && primary ? PrimaryCalendar.OfficeName(race.Office, party) : race.Office, race.Area, person);
            }
            inEarlierPrimary.UnionWith(inPrimary);
            day.Questions.AddRange(await QuestionsAsync(date));
        }

        return days
            .Where(d => d.Value.Races.Count > 0 || d.Value.Questions.Count > 0)
            .Select(d =>
            {
                var month = d.Key.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
                var name = d.Value.AnyGeneral ? $"{month} South Carolina General Election"
                    : d.Value.AllPrimaries ? $"{month} South Carolina Primary Elections"
                    : $"{month} South Carolina Local Elections";
                return new LocalElection(name, d.Key, d.Value.Races.Select(r => new LocalRace(r.Key.Office, r.Key.Area, r.Value)).ToList(), d.Value.Questions);
            })
            .ToList();
    }

    /// <summary>The county, town and school district questions on the ballot that day.</summary>
    private async Task<List<LocalQuestion>> QuestionsAsync(string date)
    {
        var page = await PostAsync("ReferendumSearch/", [("ElectionDate", date), ("SearchType", "Date")]);
        if (!page.Contains("id=\"gridReferendumSearch\"", StringComparison.Ordinal)) throw new InvalidDataException("The referendum list has no table.");

        var questions = new List<LocalQuestion>();
        foreach (var id in Regex.Matches(page, @"data-key=""(\d+)""").Select(m => m.Groups[1].Value).Distinct())
        {
            var url = $"{Site}ReferendumDetail?referendumId={id}&searchType=Default";
            var fields = DetailFields(await GetTextAsync(url));
            if (Question(fields, url) is { } question) questions.Add(question);
        }
        // Stored questions are told apart by their title, and a county can ask two under one.
        return questions
            .DistinctBy(q => (q.AreaId, q.Title, q.Text))
            .GroupBy(q => (q.AreaId, q.Title))
            .SelectMany(g => g.Count() == 1 ? g : g.Select((q, i) => q with { Title = $"{q.Title}, Question {i + 1}" }))
            .ToList();
    }

    /// <summary>
    /// A statewide amendment, or a question for a county, town or school district; null for a party's or a special purpose
    /// district's question.
    /// </summary>
    public static LocalQuestion? Question(Dictionary<string, string> fields, string url)
    {
        string Field(string name) => fields.TryGetValue(name, out var value) ? value : "";
        if (Field("Referendum Text") == "") return null;
        var title = Regex.Replace(Field("Title"), @"\s+", " ").Trim();
        if (!title.Any(char.IsLower)) title = OfficeNames.WithoutCapitals(title);

        if (Field("Referendum Type") == "Statewide Constitutional Amendments" && title != "")
        {
            // "Amendment 1" is only clear with the state it is for.
            if (!title.Contains("South Carolina", StringComparison.OrdinalIgnoreCase)) title = $"South Carolina {title}";
            return new LocalQuestion(title, Field("Referendum Text"), StateHelper.DivisionId("sc"), url);
        }
        // Advisory questions are only on a party's primary ballot.
        if (Field("Referendum Type") != "Local Questions") return null;
        if (SouthCarolinaAreas.CountyKey(Field("Responsible County")) is not { } county) return null;

        (string Area, string Name)? area = Field("District Type") switch
        {
            "" => (SouthCarolinaAreas.ForCounty(county), $"{SouthCarolinaAreas.CountyName(county)} County"),
            "Municipality" => FindTown(Field("District"), "") is { } town ? (SouthCarolinaAreas.ForTown(town), town.Name) : null,
            var type when type.StartsWith("School", StringComparison.OrdinalIgnoreCase) =>
                FindSchool(Field("District"), "", county) is { } school ? (SouthCarolinaAreas.ForSchool(school), school.Name) : null,
            _ => null
        };
        if (area is not { } found || title == "") return null;
        // "Question 1" is only clear with the place it is for.
        if (Regex.IsMatch(title, @"^((notice of )?(question|referendum|amendment)|local question)\s*\d*$", RegexOptions.IgnoreCase)) title = $"{found.Name} {title}";
        return new LocalQuestion(title, Field("Referendum Text"), found.Area, url);
    }

    /// <summary>The race's office and area, or null for an office that isn't kept or whose area isn't clear.</summary>
    public static (string Office, string Area)? Race(string listedOffice, string counties, string filed, string election)
    {
        var office = Regex.Replace(listedOffice, @"\s+", " ").Trim();
        var unexpired = Regex.IsMatch(office, @"unexpired", RegexOptions.IgnoreCase);
        // "(Two-Year Term)" tells two races for the same council apart.
        var term = Regex.Match(office, @"\((?!unexpired)([^)]*term)\)", RegexOptions.IgnoreCase) is { Success: true } t ? $" ({t.Groups[1].Value.ToLowerInvariant()})" : "";
        office = Regex.Replace(office, @"\s*[-,]?\s*\(?\bunexpired( term)?\)?", "", RegexOptions.IgnoreCase);
        office = Regex.Replace(office, @"\s*\([^)]*term\)", "", RegexOptions.IgnoreCase).Trim(' ', ',', '-');
        var suffix = term + (unexpired ? " (unexpired term)" : "");

        if (Regex.Match(office, @"^State House of Representatives,? District (\d+)$", RegexOptions.IgnoreCase) is { Success: true } house)
            return ($"State House of Representatives, District {house.Groups[1].Value}{suffix}", $"{StateHelper.DivisionId("sc")}/sldl:{house.Groups[1].Value}");
        if (Regex.Match(office, @"^State Senate,? District (\d+)$", RegexOptions.IgnoreCase) is { Success: true } senate)
            return ($"State Senate, District {senate.Groups[1].Value}{suffix}", $"{StateHelper.DivisionId("sc")}/sldu:{senate.Groups[1].Value}");
        if (Regex.Match(office, @"^Solicitor,? Circuit (\d+)$", RegexOptions.IgnoreCase) is { Success: true } solicitor)
            return ($"Solicitor, Circuit {solicitor.Groups[1].Value}{suffix}", SouthCarolinaAreas.ForCircuit(int.Parse(solicitor.Groups[1].Value)));
        if (Federal.IsMatch(office)) return null;
        foreach (var (pattern, name) in StateOffices)
        {
            if (pattern.IsMatch(office)) return ($"South Carolina {name}{suffix}", StateHelper.DivisionId("sc"));
        }
        if (office.StartsWith("State ", StringComparison.OrdinalIgnoreCase)) return null;

        // Every other race is for one county, or a town or school district, which is filed in its county. A town's race can
        // be filed with the state, and the town's name is enough.
        var county = SouthCarolinaAreas.CountyKey(filed) ?? (counties.Contains(',') ? null : SouthCarolinaAreas.CountyKey(counties));
        if (county == null) return IsTownOffice(office) ? TownRace(office, election, suffix) : null;
        var countyName = $"{SouthCarolinaAreas.CountyName(county)} County";

        if (office.StartsWith("County Council", StringComparison.OrdinalIgnoreCase))
        {
            if (Regex.IsMatch(office, @"\bchair", RegexOptions.IgnoreCase)) return ($"{countyName} Council Chair{suffix}", SouthCarolinaAreas.ForCounty(county));
            if (Regex.IsMatch(office, @"at[- ]large", RegexOptions.IgnoreCase)) return ($"{countyName} Council, At Large{suffix}", SouthCarolinaAreas.ForCounty(county));
            // Some councils are elected by township, which the map doesn't have.
            if (Regex.Match(office, @"District,? (?:District )?(\d+)$", RegexOptions.IgnoreCase) is not { Success: true } district) return null;
            var number = int.Parse(district.Groups[1].Value);
            return SouthCarolinaAreas.ForCouncilDistrict(county, number) is { } area ? ($"{countyName} Council, District {number}{suffix}", area) : null;
        }
        foreach (var (pattern, name) in CountyOffices)
        {
            if (pattern.IsMatch(office)) return ($"{countyName} {name}{suffix}", SouthCarolinaAreas.ForCounty(county));
        }
        if (Regex.IsMatch(office, @"School|Board of Education|Trustee", RegexOptions.IgnoreCase)) return SchoolRace(office, county, election, suffix);
        return IsTownOffice(office) ? TownRace(office, election, suffix) : null;
    }

    private static bool IsTownOffice(string office) =>
        Regex.IsMatch(office, @"Mayor|Council|Commissioner of Public Works|Combined Utilities|\bWard\b|^At[- ]Large", RegexOptions.IgnoreCase)
        && !Regex.IsMatch(office, @"Fire|Water|Sewer|Public Service|Watershed|Special Purpose|Sanitation|Township", RegexOptions.IgnoreCase);

    private static (string Office, string Area)? SchoolRace(string office, string county, string election, string suffix)
    {
        if (FindSchool(office, election, county) is not { } school) return null;
        var name = $"{school.Name} Board of Trustees";
        // The school district's own number, as in "District 1 Area 5" in Anderson County, isn't a seat.
        var rest = school.Number is { } own && SouthCarolinaAreas.SchoolsIn(county).Count() > 1
            ? Regex.Replace(office, $@"(School )?(District|Dist\.?|No\.?) {own}\b|\b{own}\b(?= (Area|Seat))", " ", RegexOptions.IgnoreCase)
            : office;
        foreach (var alias in school.Names) rest = Regex.Replace(rest, Regex.Escape(alias), " ", RegexOptions.IgnoreCase);

        if (Regex.IsMatch(rest, @"\bchair", RegexOptions.IgnoreCase)) return ($"{name}, Chair{suffix}", SouthCarolinaAreas.ForSchool(school));
        // "1 Seat 2" in Saluda County is seat 2 of school district 1.
        var numbers = Regex.Match(rest, @"\b(?:Seat|Area) (\d+)\b", RegexOptions.IgnoreCase) is { Success: true } labeled
            ? [labeled.Groups[1].Value]
            : Regex.Matches(rest, @"\b\d+\b").Select(m => m.Value).ToList();
        if (Regex.IsMatch(rest, @"at[- ]large", RegexOptions.IgnoreCase))
        {
            return ($"{name}{(school.Seats.Count > 0 ? ", At Large" : "")}{suffix}", SouthCarolinaAreas.ForSchool(school));
        }
        if (numbers.Count == 0)
        {
            // A board with seats needs one; a board elected at large doesn't.
            return school.Seats.Count == 0 ? ($"{name}{suffix}", SouthCarolinaAreas.ForSchool(school)) : null;
        }
        if (numbers.Count > 1 || !school.Seats.TryGetValue(numbers[0], out var seat)) return null;
        return ($"{name}, {seat}{suffix}", SouthCarolinaAreas.ForSchoolSeat(school, int.Parse(numbers[0])));
    }

    /// <summary>
    /// The school district a race or question is for: by a name it goes by, as the county's only district, by its number, or
    /// as the county's only district with a board seat of that number.
    /// </summary>
    public static SouthCarolinaAreas.School? FindSchool(string text, string election, string county)
    {
        var schools = SouthCarolinaAreas.SchoolsIn(county).ToList();
        // An election's name is only used for a name when it is a school election: "York County" isn't York School District 1.
        var named = schools
            .SelectMany(s => s.Names.Select(n => (School: s, Name: n)))
            .Where(s => Words(text).Contains(Words(s.Name))
                || (Regex.IsMatch(election, @"\bSchool\b", RegexOptions.IgnoreCase) && Words(election).Contains(Words(s.Name))))
            .OrderByDescending(s => s.Name.Length)
            .Select(s => s.School)
            .FirstOrDefault();
        if (named != null) return named;
        if (schools.Count == 1) return schools[0];

        SouthCarolinaAreas.School? Numbered(string number) => schools.FirstOrDefault(s => s.Number?.ToString(CultureInfo.InvariantCulture) == number);
        foreach (var words in new[] { text, election })
        {
            // "School District 2", "School Dist 2", or "District 1 Area 5" and "District 50 At Large", where the second part is the seat.
            var number = Regex.Match(words, @"(?:School )?(?:District|Dist\.?|No\.?) (\d+)(?=\s*(?:,\s*)?(?:Area|Seat|At[- ]Large)\b)", RegexOptions.IgnoreCase) is { Success: true } seated
                ? seated.Groups[1].Value
                : Regex.Match(words, @"School (?:District|Dist\.?) (?:No\.? )?(\d+)", RegexOptions.IgnoreCase) is { Success: true } numbered ? numbered.Groups[1].Value : null;
            if (number != null) return Numbered(number);
        }

        // A lone "District 1": a district whose board is elected at large, or the only board with a seat 1.
        if (Regex.Matches(text, @"\b\d+\b") is { Count: 1 } lone)
        {
            var number = lone[0].Value;
            if (Numbered(number) is { } whole && (whole.Seats.Count == 0 || Regex.IsMatch(text, @"at[- ]large", RegexOptions.IgnoreCase))) return whole;
            var seated = schools.Where(s => s.Seats.ContainsKey(number) && Numbered(number) == null).ToList();
            if (seated.Count == 1) return seated[0];
        }
        return null;
    }

    private static (string Office, string Area)? TownRace(string office, string election, string suffix)
    {
        if (FindTown(office, election) is not { } town) return null;
        var rest = TownNames(town).Aggregate(Words(office), (text, name) => text.Replace(name, " "));
        var atLarge = Regex.IsMatch(rest, @"at large");
        var mayor = Regex.IsMatch(rest, @"\bmayor\b");

        var role = mayor ? $"Mayor of {town.Name}"
            : Regex.IsMatch(rest, @"commissioner of public works") ? $"{town.Name} Commissioner of Public Works"
            : Regex.IsMatch(rest, @"combined utilities") ? $"{town.Name} Combined Utilities Commissioner"
            : Regex.IsMatch(rest, @"\bcity council\b") ? $"{town.Name} City Council"
            : Regex.IsMatch(rest, @"\btown council\b") ? $"{town.Name} Town Council"
            : $"{town.Name} Council";

        // "District 5" or "Ward 3"; a special election can have it only in its own name, such as "Pageland Town Council Dist 5".
        var district = Regex.Match(rest, @"\b(district|dist|ward) (\d+)\b");
        if (!district.Success && !mayor && !atLarge) district = Regex.Match(Words(election), @"\b(district|dist|ward) (\d+)\b");
        if (district.Success)
        {
            var number = int.Parse(district.Groups[2].Value);
            if (mayor || !town.Districts.Contains(number)) return null;
            var word = district.Groups[1].Value == "ward" ? "Ward" : "District";
            return ($"{role}, {word} {number}{suffix}", SouthCarolinaAreas.ForTownDistrict(town, number));
        }
        // A numbered seat, or a ward or district with no number, could be anywhere in town.
        if (!mayor && !atLarge && Regex.IsMatch(rest, @"\d|\bward\b|\bdistrict\b|\barea\b")) return null;
        return ($"{role}{(atLarge && town.Districts.Length > 0 ? ", At Large" : "")}{suffix}", SouthCarolinaAreas.ForTown(town));
    }

    /// <summary>The town named in the office, or else in the election's name; the longest name wins, so North Charleston isn't Charleston.</summary>
    public static SouthCarolinaAreas.Town? FindTown(string office, string election)
    {
        foreach (var text in new[] { Words(office), Words(election) })
        {
            var town = SouthCarolinaAreas.Towns
                .SelectMany(t => TownNames(t).Select(n => (Town: t, Name: n)))
                .Where(t => text.Contains(t.Name))
                .OrderByDescending(t => t.Name.Length)
                .Select(t => t.Town)
                .FirstOrDefault();
            if (town != null) return town;
        }
        return null;
    }

    /// <summary>A town's name as words, and without "Island", as in "Hilton Head".</summary>
    private static IEnumerable<string> TownNames(SouthCarolinaAreas.Town town)
    {
        var name = Words(town.Name);
        yield return name;
        if (name.EndsWith(" island ") && name.Trim().Split(' ').Length > 2) yield return name[..^"island ".Length];
    }

    /// <summary>"St. George Town Council" becomes " st george town council ", so names are found as whole words.</summary>
    private static string Words(string text) => " " + Regex.Replace(text.ToLowerInvariant(), "[^a-z0-9]+", " ").Trim() + " ";

    /// <summary>Names entered in capitals become "Nick Kalkas"; others are kept as entered.</summary>
    private static string PersonName(string name)
    {
        var person = Regex.Replace(name, @"\s+", " ").Trim();
        if (person.Any(char.IsLower)) return person;
        person = OfficeNames.WithoutCapitals(person);
        return Regex.Replace(person, @"\b(O'|Mc)([a-z])", m => m.Groups[1].Value + m.Groups[2].Value.ToUpperInvariant());
    }

    private static string PartyName(string party) => party.Trim() switch
    {
        "" or "Nonpartisan" or "Non-Partisan" => "Nonpartisan",
        "Other Party/Party Not Specified" => "",
        var name => PrimaryCalendar.PartyName(name)
    };

    /// <summary>Reads a results table by its column names, so a reordered or added column doesn't shift the values.</summary>
    private static List<Row> Rows(string page, string table)
    {
        if (!page.Contains($"id=\"{table}\"", StringComparison.Ordinal)) throw new InvalidDataException("The candidate list has no table.");
        var header = Regex.Match(page, @"<thead.*?</thead>", RegexOptions.Singleline).Value;
        var columns = Regex.Matches(header, @"<th\b.*?</th>", RegexOptions.Singleline).Select(m => Text(m.Value)).ToList();
        int Column(string name) => columns.FindIndex(c => c.Equals(name, StringComparison.OrdinalIgnoreCase));
        var (election, office, counties, person, party, filed, status) =
            (Column("Election Name"), Column("Office"), Column("Associated Counties"), Column("Name on Ballot"), Column("Party"), Column("Location of Filing"), Column("Candidate Status"));
        if (new[] { office, person, party, status }.Any(i => i < 0)) throw new InvalidDataException("The candidate list's columns have changed.");

        return Regex.Matches(page, @"<tr data-index.*?</tr>", RegexOptions.Singleline)
            .Select(m => Regex.Matches(m.Value, @"<td\b.*?</td>", RegexOptions.Singleline).Select(c => Text(c.Value)).ToList())
            .Where(c => c.Count == columns.Count)
            .Select(c => new Row(election < 0 ? "" : c[election], c[office], counties < 0 ? "" : c[counties], c[person], c[party], filed < 0 ? "" : c[filed], c[status]))
            .ToList();
    }

    /// <summary>The labeled fields of a referendum's page: "Title", "District Type", "District", "Referendum Text" and the rest.</summary>
    public static Dictionary<string, string> DetailFields(string page)
    {
        var body = Regex.Replace(page, @"<(script|style|head)\b.*?</\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        var lines = Regex.Split(body, "<[^>]+>").Select(l => WebUtility.HtmlDecode(l).Trim()).Where(l => l != "").ToList();
        var fields = new Dictionary<string, string>();
        var labels = new[] { "Election", "Election Date", "Responsible County", "District Type", "District", "Referendum Type" };
        var back = lines.IndexOf("Back to Search");
        if (back >= 0 && back + 1 < lines.Count) fields["Title"] = lines[back + 1];
        for (var i = 0; i < lines.Count; i++)
        {
            // A label followed by another label has no value.
            if (labels.Contains(lines[i]) && !fields.ContainsKey(lines[i]))
                fields[lines[i]] = i + 1 < lines.Count && !labels.Contains(lines[i + 1]) && lines[i + 1] != "Referendum Text" ? lines[i + 1] : "";
        }
        var text = lines.IndexOf("Referendum Text");
        var responses = lines.IndexOf("Responses");
        if (text >= 0) fields["Referendum Text"] = string.Join(" ", lines.Skip(text + 1).Take((responses > text ? responses : lines.Count) - text - 1));
        return fields;
    }

    private static string Text(string html) =>
        Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim();

    private async Task<T?> GetJsonAsync<T>(string path)
    {
        using var response = await _httpClient.GetAsync(Site + path);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>();
    }

    private async Task<string> GetTextAsync(string url)
    {
        using var response = await _httpClient.GetAsync(url);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }

    private async Task<string> PostAsync(string path, (string Name, string Value)[] fields)
    {
        using var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields) form.Add(new StringContent(value), name);
        using var response = await _httpClient.PostAsync(Site + path, form);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }

    private record ListedElection(string? ElectionId, string? ElectionName, DateTime ElectionDate);

    private record ListedYear(int ElectionYear);
}
