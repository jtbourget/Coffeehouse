using System.Net;
using System.Text;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Tests.Unit;

/// <summary>The report's pages and export are shortened copies of the state's, with made-up candidates.</summary>
public sealed class HawaiiElectionTests : IDisposable
{
    private static readonly DateTime BeforeThePrimary = new(2100, 3, 1);
    private static readonly DateTime AfterThePrimary = new(2100, 9, 1);
    private const string Honolulu = "hi:county:honolulu";
    private const string HonoluluSix = "hi:county:honolulu:district:6";
    private const string Maui = "hi:county:maui";
    private const string Kauai = "hi:county:kauai";

    private readonly SqliteDatabase _database = new();

    [Theory]
    [InlineData("HONOLULU MAYOR", "Honolulu Mayor", Honolulu)]
    [InlineData("HONOLULU PROSECUTING ATTORNEY", "Honolulu Prosecuting Attorney", Honolulu)]
    [InlineData("HONOLULU COUNCILMEMBER, DIST VI", "Honolulu City Council, District VI", HonoluluSix)]
    [InlineData("HONOLULU COUNCILMEMBER, DIST IX", "Honolulu City Council, District IX", "hi:county:honolulu:district:9")]
    [InlineData("HAWAII COUNCILMEMBER, DIST 4", "Hawaii County Council, District 4", "hi:county:hawaii:district:4")]
    [InlineData("HAWAII MAYOR", "Hawaii County Mayor", "hi:county:hawaii")]
    [InlineData("MAUI COUNCILMEMBER (WAILUKU-WAIHEE-WAIKAPU)", "Maui County Council (Wailuku-Waihee-Waikapu)", Maui)]
    [InlineData("KAUAI COUNCILMEMBER", "Kauai County Council", Kauai)]
    [InlineData("KAUAI PROSECUTING ATTORNEY", "Kauai County Prosecuting Attorney", Kauai)]
    public void CountyContests_AreNamedAndPlaced(string contest, string office, string area) =>
        Assert.Equal((office, area), HawaiiElections.Race(contest));

    [Theory]
    [InlineData("STATE REPRESENTATIVE, DIST 14")]
    [InlineData("OHA MAUI RESIDENT TRUSTEE")]
    [InlineData("U.S. REPRESENTATIVE, DIST I")]
    [InlineData("HONOLULU COUNCILMEMBER, DIST X")]
    [InlineData("HAWAII COUNCILMEMBER")]
    [InlineData("KAUAI COUNCILMEMBER (LIHUE)")]
    public void OtherContests_AreLeftOut(string contest) => Assert.Null(HawaiiElections.Race(contest));

    [Theory]
    [InlineData("BELATTI, Della Au", "Della Au Belatti")]
    [InlineData("BISSEN, Richard T., Jr.", "Richard T. Bissen Jr.")]
    [InlineData("LINDSEY, Thomas, Jr. (Tom)", "Thomas Lindsey Jr. (Tom)")]
    [InlineData("DOS SANTOS-TAM, Tyler", "Tyler Dos Santos-Tam")]
    [InlineData("MAKAIO-SAN JOSE,  Alana N.", "Alana N. Makaio-San Jose")]
    [InlineData("NELSON, Kurt ", "Kurt Nelson")]
    [InlineData("U'U-HODGINS, Nohe", "Nohe U'u-Hodgins")]
    [InlineData("O'NEIL, Sam", "Sam O'Neil")]
    public void BallotNames_AreGivenFirstNameFirst(string ballotName, string name) =>
        Assert.Equal(name, HawaiiElections.PersonName(ballotName));

    [Theory]
    [InlineData(2024, "2024-08-10", "2024-11-05")]
    [InlineData(2026, "2026-08-08", "2026-11-03")]
    [InlineData(2028, "2028-08-12", "2028-11-07")]
    public void ElectionDates_FollowTheLaw(int year, string primary, string general)
    {
        Assert.Equal(DateTime.Parse(primary), HawaiiElections.PrimaryDate(year));
        Assert.Equal(DateTime.Parse(general), HawaiiElections.GeneralDate(year));
    }

    [Fact]
    public async Task BeforeThePrimary_StoresTheVotersCountyRacesWithEveryoneWhoFiled()
    {
        var site = Site(
            Row("STATE REPRESENTATIVE, DIST 26", "DEMOCRATIC", "STATE, Pat", "In Primary"),
            Row("OHA AT-LARGE TRUSTEE", "NONPARTISAN SPECIAL", "TRUSTEE, Pat", "In Primary"),
            Row("HONOLULU MAYOR", "NONPARTISAN SPECIAL", "EXAMPLE, Alex", "In Primary"),
            Row("HONOLULU MAYOR", "NONPARTISAN SPECIAL", "O'EXAMPLE, Sam, Jr.", "Filed"),
            Row("HONOLULU MAYOR", "NONPARTISAN SPECIAL", "ISSUED, Only", "Issued"),
            Row("HONOLULU MAYOR", "NONPARTISAN SPECIAL", "WITHDREW, Lee", "Withdrawn"),
            Row("HONOLULU COUNCILMEMBER, DIST VI", "NONPARTISAN SPECIAL", "EXAMPLE, Jo \"Jojo\"", "In Primary"),
            Row("HONOLULU COUNCILMEMBER, DIST IV", "NONPARTISAN SPECIAL", "ELSEWHERE, Kim", "In Primary"),
            Row("MAUI MAYOR", "NONPARTISAN SPECIAL", "MAUI, Dana", "In Primary"));

        await EnsureAsync(site, BeforeThePrimary, Honolulu, HonoluluSix);

        var election = Assert.Single(await StoredAsync());
        Assert.Equal(("2100 Hawaii Primary Election", new DateTime(2100, 8, 14)), (election.Name, election.ElectionDate));
        Assert.Equal(["Honolulu City Council, District VI", "Honolulu Mayor"], election.Contests.Select(c => c.OfficeName).Order());
        Assert.Equal([("Alex Example", "Nonpartisan"), ("Sam O'Example Jr.", "Nonpartisan")],
            election.Contests.Single(c => c.OfficeName == "Honolulu Mayor").Candidates.Select(c => (c.Name, c.Party)).Order());
        Assert.Equal("Jo \"Jojo\" Example", Assert.Single(election.Contests.Single(c => c.OfficeName.StartsWith("Honolulu City")).Candidates).Name);
        Assert.Equal([(Honolulu, BallotSources.Hawaii), (HonoluluSix, BallotSources.Hawaii)], election.Contests.Select(c => (c.OcdId, c.Source)).Order());
    }

    [Theory]
    [InlineData("GOVERNOR", "Hawaii Governor", "ocd-division/country:us/state:hi", true)]
    [InlineData("STATE SENATOR, DIST 12 VACANCY", "Hawaii State Senate, District 12 (unexpired term)", "ocd-division/country:us/state:hi/sldu:12", true)]
    [InlineData("STATE REPRESENTATIVE, DIST 41", "Hawaii House of Representatives, District 41", "ocd-division/country:us/state:hi/sldl:41", true)]
    [InlineData("OHA MAUI RESIDENT TRUSTEE", "Hawaii Office of Hawaiian Affairs Trustee, Maui Resident", "ocd-division/country:us/state:hi", false)]
    [InlineData("OHA AT-LARGE TRUSTEE", "Hawaii Office of Hawaiian Affairs Trustee, At-large", "ocd-division/country:us/state:hi", false)]
    public void StateContests_AreNamedAndPlaced(string contest, string office, string area, bool partisan) =>
        Assert.Equal((office, area, partisan), HawaiiElections.StateRace(contest));

    [Theory]
    [InlineData("U.S. REPRESENTATIVE, DIST I")]
    [InlineData("HONOLULU MAYOR")]
    public void FederalAndCountyContests_AreNotStateRaces(string contest) => Assert.Null(HawaiiElections.StateRace(contest));

    [Fact]
    public async Task StateRaces_HaveAPrimaryForEachParty_AndOhaIsNonpartisan()
    {
        var site = Site(
            Row("STATE REPRESENTATIVE, DIST 26", "DEMOCRATIC", "STATE, Pat", "In Primary"),
            Row("STATE REPRESENTATIVE, DIST 26", "REPUBLICAN", "STATE, Lee", "In Primary"),
            Row("STATE REPRESENTATIVE, DIST 27", "DEMOCRATIC", "ELSEWHERE, Kim", "In Primary"),
            Row("OHA AT-LARGE TRUSTEE", "NONPARTISAN SPECIAL", "TRUSTEE, Pat", "In Primary"),
            Row("U.S. REPRESENTATIVE, DIST I", "DEMOCRATIC", "FEDERAL, Pat", "In Primary"));

        await EnsureAsync(site, BeforeThePrimary, Honolulu, "ocd-division/country:us/state:hi", "ocd-division/country:us/state:hi/sldl:26");

        var election = Assert.Single(await StoredAsync());
        Assert.Equal(
        [
            ("Hawaii House of Representatives, District 26 (Democratic primary)", "Democratic"),
            ("Hawaii House of Representatives, District 26 (Republican primary)", "Republican"),
            ("Hawaii Office of Hawaiian Affairs Trustee, At-large", "Nonpartisan")
        ], election.Contests.Select(c => (c.OfficeName, Assert.Single(c.Candidates).Party)).Order());
    }

    [Fact]
    public async Task AfterThePrimary_TheGeneralHasOnlyThoseStillRunning()
    {
        var site = Site(
            Row("MAUI MAYOR", "NONPARTISAN SPECIAL", "WINNER, Alex", "Elected"),
            Row("MAUI MAYOR", "NONPARTISAN SPECIAL", "RUNNER, Sam", "In General"),
            Row("MAUI MAYOR", "NONPARTISAN SPECIAL", "LOSER, Lee", "In Primary"),
            // Won a majority at the primary, so the seat isn't on the general ballot.
            Row("MAUI COUNCILMEMBER (LANAI)", "NONPARTISAN SPECIAL", "MAJORITY, Kim", "Elected After Primary"),
            Row("KAUAI COUNCILMEMBER", "NONPARTISAN SPECIAL", "KAUAI, Dana", "In General"));

        await EnsureAsync(site, AfterThePrimary, Maui);

        var election = Assert.Single(await StoredAsync());
        Assert.Equal(("2100 Hawaii General Election", new DateTime(2100, 11, 2)), (election.Name, election.ElectionDate));
        var race = Assert.Single(election.Contests);
        Assert.Equal(("Maui County Mayor", Maui), (race.OfficeName, race.OcdId));
        Assert.Equal(["Alex Winner", "Sam Runner"], race.Candidates.Select(c => c.Name).Order());
    }

    [Fact]
    public async Task ReadsTheNewestReport_ByPostingItsFormForTheExport()
    {
        var site = Site(Row("KAUAI MAYOR", "NONPARTISAN SPECIAL", "KAUAI, Dana", "In Primary"));

        await EnsureAsync(site, BeforeThePrimary, Kauai);

        Assert.Equal("Kauai County Mayor", Assert.Single(Assert.Single(await StoredAsync()).Contests).OfficeName);
        Assert.Equal(["GET https://elections.hawaii.gov/candidates/candidate-reports/", "GET " + ReportUrl, "POST " + ReportUrl], site.Requests);
        var form = Assert.Single(site.Bodies);
        Assert.Contains("__VIEWSTATE=state%2B%2F%3D", form);
        Assert.Contains("__EVENTVALIDATION=check", form);
        Assert.Contains("ExportToCsvButton=", form);
    }

    [Fact]
    public async Task ElectionsThatAreOver_AreLeftOut()
    {
        await EnsureAsync(Site(Row("KAUAI MAYOR", "NONPARTISAN SPECIAL", "KAUAI, Dana", "Elected")), new DateTime(2100, 12, 1), Kauai);

        Assert.Empty(await StoredAsync());
    }

    [Fact]
    public async Task AnUnreadableReport_KeepsWhatIsStored()
    {
        await EnsureAsync(Site(Row("KAUAI MAYOR", "NONPARTISAN SPECIAL", "KAUAI, Dana", "In Primary")), BeforeThePrimary, Kauai);

        await EnsureAsync(new FormSite((_, _) => (HttpStatusCode.InternalServerError, "Server Error")), BeforeThePrimary, Kauai);
        await EnsureAsync(new FormSite((_, _) => (HttpStatusCode.OK, "<html>No reports</html>")), BeforeThePrimary, Kauai);
        await EnsureAsync(Exporting("<html>Down for maintenance</html>"), BeforeThePrimary, Kauai);

        Assert.Single(Assert.Single(await StoredAsync()).Contests);
    }

    [Theory]
    // Honolulu Hale, in council district 6.
    [InlineData("rooftop", "Honolulu County", 21.3069, -157.8583, new[] { Honolulu, HonoluluSix })]
    // Hilo, in Hawaii County's district 2.
    [InlineData("range_interpolation", "Hawaii County", 19.7241, -155.0868, new[] { "hi:county:hawaii", "hi:county:hawaii:district:2" })]
    // Maui elects its council county-wide, so no district is needed.
    [InlineData("rooftop", "Maui County", 20.8893, -156.4729, new[] { Maui })]
    // A ZIP code is on one island, so the county is still known; the district isn't.
    [InlineData("place", "Honolulu County", 21.3069, -157.8583, new[] { Honolulu })]
    [InlineData("rooftop", "Kalawao County", 21.1880, -156.9800, new string[0])]
    public async Task Addresses_AreMatchedByCountyAndCouncilDistrict(string accuracy, string county, double lat, double lng, string[] expected)
    {
        var geocodio = StubHttpHandler.Returning($$"""
            {"results":[{"address_components":{"state":"HI","county":"{{county}}"},"location":{"lat":{{lat}},"lng":{{lng}}},"accuracy_type":"{{accuracy}}","fields":{} }]}
            """);

        var areas = (await BallotServices.Geocodio(geocodio).GetOcdIdsForAddressAsync("530 S King St, Honolulu, HI 96813")).Where(LocalAreas.IsLocal);

        Assert.Equal(expected.Order(), areas.Order());
        // The county comes with every address and the districts from the map, so no extra lookup is asked for.
        Assert.Contains("fields=cd,stateleg&", Assert.Single(geocodio.Urls));
    }

    public void Dispose() => _database.Dispose();

    private const string ReportUrl = "https://olvr.hawaii.gov/Controls/CandidateFiling.aspx?elid=101";

    private static string Row(string contest, string party, string ballotName, string status) =>
        string.Join(',', new[] { contest, party, ballotName, ballotName.ToUpperInvariant(), "PRIVATE", "HONOLULU, HI 96813", "8085550100",
            "private@example.com", "", "2/1/2100 12:00:00 AM", "6/1/2100 12:00:00 AM", status }.Select(f => "\"" + f.Replace("\"", "\"\"") + "\""));

    /// <summary>Answers like the Office of Elections: a page linking the reports, the newest report's page, and its export.</summary>
    private static FormSite Site(params string[] rows) => Exporting(
        "\"Contests\",\"Party\",\"BallotName\",\"LegalName\",\"MailingAddress\",\"CityStateZip\",\"Phone\",\"Email\",\"Website\",\"IssueDate\",\"FilingDate\",\"Status\"\r\n"
        + string.Join("\r\n", rows) + "\r\n");

    private static FormSite Exporting(string export) => new((request, body) =>
    {
        var url = request.RequestUri!.AbsoluteUri;
        if (url.StartsWith("https://elections.hawaii.gov/"))
        {
            return (HttpStatusCode.OK, """
                <a href="https://olvr.hawaii.gov/Controls/CandidateFiling.aspx?elid=99">Candidate Report</a>
                <a href="https://olvr.hawaii.gov/Controls/CandidateFiling.aspx?elid=101">Candidate Report</a>
                """);
        }
        if (url != ReportUrl) return (HttpStatusCode.NotFound, "");
        if (request.Method == HttpMethod.Get)
        {
            return (HttpStatusCode.OK, """
                <form method="post" action="./CandidateFiling.aspx?elid=101" id="form1">
                <input type="hidden" name="__VIEWSTATE" id="__VIEWSTATE" value="state+/=" />
                <input type="hidden" name="__EVENTVALIDATION" id="__EVENTVALIDATION" value="check" />
                <select name="ctl00$cphFooter$ddlElection" id="cphFooter_ddlElection">
                  <option selected="selected" value="101">2100 Candidate Report</option>
                  <option value="99">2098 Candidate Report</option>
                </select>
                <input type="submit" name="ctl00$cphFooter$rdgSearch$ctl00$ctl02$ctl00$ExportToCsvButton" value="" class="rgExpCSV" />
                </form>
                """);
        }
        return body.Contains("ExportToCsvButton") ? (HttpStatusCode.OK, export) : (HttpStatusCode.BadRequest, "");
    });

    private async Task EnsureAsync(FormSite site, DateTime today, params string[] areas)
    {
        using var context = _database.CreateContext();
        await new LocalBallotService(context, [BallotServices.Hawaii(site)]).EnsureBallotAsync(areas, today);
    }

    private async Task<List<Election>> StoredAsync()
    {
        using var context = _database.CreateContext();
        return await context.Elections.AsNoTracking().Include(e => e.Contests).ThenInclude(c => c.Candidates).ToListAsync();
    }

    /// <summary>Answers requests from their method, URL and body, and records them.</summary>
    private sealed class FormSite(Func<HttpRequestMessage, string, (HttpStatusCode Status, string Body)> respond) : HttpMessageHandler
    {
        public List<string> Requests { get; } = new();

        public List<string> Bodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add($"{request.Method} {request.RequestUri!.AbsoluteUri}");
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            if (request.Content != null) Bodies.Add(body);
            var (status, text) = respond(request, body);
            return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "text/html") };
        }
    }
}
