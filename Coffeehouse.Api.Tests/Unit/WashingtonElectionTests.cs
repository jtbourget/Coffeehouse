using System.Net;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Tests.Unit;

/// <summary>The pages are shortened copies of the state's.</summary>
public sealed class WashingtonElectionTests : IDisposable
{
    private static readonly DateTime Today = new(2099, 7, 1);
    private const string Olympia = "wa:CTW310002";
    private const string Thurston = "wa:county:31";

    private const string Header = "\uFEFF\"District Type\",\"District\",\"Race\",\"Name\",\"Mailing Address\",\"Email\",\"Party Preference\",\"Status\",\"Election Status\"";
    private const string Mayor = "\"City/Town\",\"CITY OF OLYMPIA\",\"MAYOR\",\"Alex  Example, Jr.\",\"1 PRIVATE RD\",\"private@example.com\",\"\",\"Active\",\"In General\"";
    private const string Sheriff = "\"Countywide\",\"County\",\"COUNTY SHERIFF\",\"Pat Example\",\"2 PRIVATE RD\",\"\",\"DEMOCRAT\",\"Active\",\"In General\"";

    private const string Guide = """{"Categories":[{"CategoryCode":"CTY","Races":[{"RaceID":"1"}]},{"CategoryCode":"MEA","Races":[{"RaceID":"70"}]}]}""";
    private const string Levy = """
        {"JurisdictionID":"CTW310002","Jurisdiction":"CITY OF OLYMPIA","CountyCode":"31","MeasureName":"Proposition No. 1","ShortDescription":"Parks Levy",
        "BallotTitle":"<p>The City Council adopted <b>Ordinance 5</b>\r\nconcerning parks &amp; trails.</p>\n<p>&nbsp;</p><p>Should this be approved?</p>","TextFor":"Yes","TextAgainst":"No"}
        """;

    private readonly SqliteDatabase _database = new();

    [Theory]
    [InlineData("City/Town", "City of  Olympia", "31", Olympia)]
    [InlineData("Countywide", "County", "31", Thurston)]
    [InlineData("City Council", "SEATTLE CITY COUNCIL DISTRICT 2", "17", "wa:CCO170038")]
    // The same name in two counties.
    [InlineData("Fire", "FIRE DISTRICT 1", "22", "wa:FIR220001")]
    [InlineData("Fire", "FIRE DISTRICT 1", "02", "wa:FIR020002")]
    // Written differently than in the state's district list.
    [InlineData("Fire", "Fire Protection District No. 1", "22", "wa:FIR220001")]
    [InlineData("School", "Ritzville School District No. 160", "01", "wa:SCH010008")]
    // The other county that this district reaches into lists the race too.
    [InlineData("School", "Ritzville School District No. 160", "22", null)]
    // Not local, not known, or without a district.
    [InlineData("Legislative", "Legislative District 22", "31", null)]
    [InlineData("Precinct", "CITY OF OLYMPIA", "31", null)]
    [InlineData("City/Town", "City of Nowhere", "31", null)]
    [InlineData("", "", "31", null)]
    public void Races_AreMatchedToTheDistrictThatVotesOnThem(string type, string district, string county, string? area) =>
        Assert.Equal(area, WashingtonAreas.ForRace(type, district, county));

    [Theory]
    [InlineData("CTW310002", "31", Olympia)]
    [InlineData("3", "31", Thurston)]
    [InlineData("3", "99", null)]
    [InlineData("2", "99", null)]
    [InlineData("", "26", null)]
    public void Measures_AreMatchedByTheStatesCode(string jurisdiction, string county, string? area) =>
        Assert.Equal(area, WashingtonAreas.ForMeasure(jurisdiction, county));

    [Fact]
    public async Task StoresOnlyTheVotersOwnRacesAndMeasures()
    {
        var site = Site(rows: [Mayor, Sheriff]);

        await EnsureAsync(site, Olympia);

        var election = Assert.Single(await StoredAsync());
        Assert.Equal(("2099 Washington General Election", new DateTime(2099, 11, 3)), (election.Name, election.ElectionDate));
        var contest = Assert.Single(election.Contests);
        Assert.Equal("City of Olympia, Mayor", contest.OfficeName);
        Assert.Equal(("Alex Example, Jr.", "Nonpartisan"), contest.Candidates.Select(c => (c.Name, c.Party)).Single());
        var measure = Assert.Single(election.Referendums);
        Assert.Equal("City of Olympia, Proposition No. 1: Parks Levy", measure.Title);
        Assert.Equal("The City Council adopted Ordinance 5 concerning parks & trails.\nShould this be approved?\nYes / No", measure.Description);
        Assert.Equal("https://voter.votewa.gov/genericvoterguide.aspx?e=2", measure.SourceUrl);
        Assert.Equal(39, site.Urls.Count(u => u.Contains("&c=") && u.Contains("CandidateList")));
    }

    [Theory]
    [InlineData("Statewide", "Statewide", "Lt. Governor", "Washington Lieutenant Governor", "ocd-division/country:us/state:wa")]
    [InlineData("Judicial", "Supreme Court", "Justice Position #02", "Washington Supreme Court Justice, Position 2", "ocd-division/country:us/state:wa")]
    [InlineData("LEGISLATIVE", "LEGISLATIVE DISTRICT 31", "State Senator", "Washington State Senate, District 31", "ocd-division/country:us/state:wa/sldu:31")]
    [InlineData("Legislative", "Legislative District 1", "State Representative Pos. 2", "Washington House of Representatives, District 1, Position 2", "ocd-division/country:us/state:wa/sldl:1")]
    public void StateRaces_AreNamedAndPlaced(string type, string district, string race, string office, string area) =>
        Assert.Equal((office, area), WashingtonElections.StateRace(type, district, race));

    [Theory]
    [InlineData("Federal", "Federal", "U.S. Senator")]
    [InlineData("Congressional", "Congressional District 1", "U.S. Representative")]
    [InlineData("Judicial", "Court of Appeals, Division 1, District 1", "Judge Position 5")]
    [InlineData("City/Town", "CITY OF OLYMPIA", "MAYOR")]
    public void OtherRaces_AreNotStateRaces(string type, string district, string race) => Assert.Null(WashingtonElections.StateRace(type, district, race));

    [Fact]
    public async Task StateRacesAndMeasures_AreStoredForTheVotersDistrict()
    {
        const string house = "\"Legislative\",\"Legislative District 22\",\"State Representative Pos. 1\",\"Pat State\",\"\",\"\",\"DEMOCRATIC\",\"Active\",\"In General\"";
        const string amendment = """
            {"JurisdictionID":"2","Jurisdiction":"State Measures","CountyCode":"99","MeasureName":"Senate Joint Resolution No. 8201",
            "ShortDescription":"The legislature has proposed a constitutional amendment.","BallotTitle":"<p>Should this amendment be approved?</p>","TextFor":"Approved","TextAgainst":"Rejected"}
            """;
        var site = Site(rows: [Mayor, house, house.Replace("22", "35").Replace("Pat State", "Kim Elsewhere")], measure: amendment);

        await EnsureAsync(site, Olympia, "ocd-division/country:us/state:wa", "ocd-division/country:us/state:wa/sldl:22");

        var election = Assert.Single(await StoredAsync());
        Assert.Equal(["City of Olympia, Mayor", "Washington House of Representatives, District 22, Position 1"], election.Contests.Select(c => c.OfficeName).Order());
        var measure = Assert.Single(election.Referendums);
        Assert.Equal(("Washington, Senate Joint Resolution No. 8201: The legislature has proposed a constitutional amendment.", "ocd-division/country:us/state:wa"),
            (measure.Title, measure.OcdId));
    }

    [Fact]
    public async Task CountywideRaces_AreNamedAfterTheCounty()
    {
        await EnsureAsync(Site(rows: [Sheriff]), Thurston);

        var contest = Assert.Single(Assert.Single(await StoredAsync()).Contests);
        Assert.Equal("Thurston County Sheriff", contest.OfficeName);
        Assert.Equal("Democratic", contest.Candidates.Single().Party);
    }

    [Fact]
    public async Task CandidatesWhoArentOnTheBallot_AreLeftOut()
    {
        await EnsureAsync(Site(rows: [Mayor, Mayor.Replace("Alex  Example, Jr.", "Sam Example").Replace("\"Active\",\"In General\"", "\"Withdrawn\",\"\"")]), Olympia);

        Assert.Equal("Alex Example, Jr.", Assert.Single(Assert.Single(Assert.Single(await StoredAsync()).Contests).Candidates).Name);
    }

    [Fact]
    public async Task Primaries_OnlyHaveRacesWithEnoughCandidates()
    {
        var primary = Mayor.Replace("In General", "In Primary");
        var skipped = Mayor.Replace("MAYOR", "COUNCIL POSITION 01").Replace("In General", "Advanced to General");

        await EnsureAsync(Site("PRIMARY 2099 (08/04/2099) (Primary)", [primary, skipped]), Olympia);

        var election = Assert.Single(await StoredAsync());
        Assert.Equal("2099 Washington Primary Election", election.Name);
        Assert.Equal("City of Olympia, Mayor (primary)", Assert.Single(election.Contests).OfficeName);
    }

    [Fact]
    public async Task UnreadablePages_KeepWhatIsStored()
    {
        await EnsureAsync(Site(rows: [Mayor]), Olympia);

        await EnsureAsync(StubHttpHandler.Returning("", HttpStatusCode.InternalServerError), Olympia);
        await EnsureAsync(StubHttpHandler.Returning("<html>Down for maintenance</html>"), Olympia);
        await EnsureAsync(Site(rows: ["\"too\",\"short\""]), Olympia);
        await EnsureAsync(Site(rows: [Sheriff], measure: "not JSON"), Olympia);

        var election = Assert.Single(await StoredAsync());
        Assert.Single(election.Contests);
        Assert.Single(election.Referendums);
    }

    [Fact]
    public async Task SlowPages_DontHoldUpTheBallot()
    {
        using var ready = new ManualResetEventSlim();
        var site = Site(rows: [Mayor]);
        var slow = new StubHttpHandler(url => { ready.Wait(); return site.Respond(url); });
        var cache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());

        Assert.Empty(await BallotServices.Washington(slow, cache, TimeSpan.FromMilliseconds(20)).GetUpcomingAsync(Today));
        ready.Set();

        Assert.Single(await BallotServices.Washington(slow, cache).GetUpcomingAsync(Today));
        Assert.Single(slow.Urls, u => u.EndsWith("/CandidateList.aspx"));
    }

    [Fact]
    public async Task ElectionsThatAreOver_AreLeftOut()
    {
        await EnsureAsync(Site("April Special (04/28/2099) (Special)", [Mayor]), Olympia);

        Assert.Empty(await StoredAsync());
    }

    [Theory]
    [InlineData("rooftop", true)]
    // Only somewhere in the ZIP code.
    [InlineData("place", false)]
    public async Task Addresses_AreMatchedByMap(string accuracy, bool found)
    {
        // Olympia City Hall, a public building.
        var geocodio = StubHttpHandler.Returning($$$"""
            {"results":[{"address_components":{"state":"WA"},"location":{"lat":47.04507,"lng":-122.89473},"accuracy_type":"{{{accuracy}}}","fields":{} }]}
            """);

        var areas = (await BallotServices.Geocodio(geocodio).GetOcdIdsForAddressAsync("601 4th Ave E, Olympia, WA 98501")).Where(LocalAreas.IsLocal).ToList();

        // City, county, school district and port.
        foreach (var area in new[] { Olympia, Thurston, "wa:SCH310004", "wa:POR310004" }) Assert.Equal(found, areas.Contains(area));
        Assert.DoesNotContain("census", Assert.Single(geocodio.Urls));
    }

    public void Dispose() => _database.Dispose();

    /// <summary>Answers like the state's site, with one election and its rows in Thurston County.</summary>
    private static StubHttpHandler Site(string election = "GENERAL 2099 (11/03/2099) (General)", string[]? rows = null, string measure = Levy) => new(url =>
        (HttpStatusCode.OK, url switch
        {
            _ when url.Contains("voterguide.ashx") => Guide,
            _ when url.Contains("measure.ashx") => measure,
            _ when url.EndsWith("&c=31") => string.Join("\r\n", (rows ?? []).Prepend(Header)),
            _ when url.Contains("&c=") => Header,
            _ => $"""
                <select><option value="2">{election}</option><option selected="selected" value="1">GENERAL 2097 (11/05/2097) (General)</option></select>
                <input type="hidden" name="__VIEWSTATE" value="abc" /><input type="submit" name="grid$ExportToCsvButton" value=" " />
                """
        }));

    private async Task EnsureAsync(StubHttpHandler site, params string[] areas)
    {
        using var context = _database.CreateContext();
        await new LocalBallotService(context, [BallotServices.Washington(site)]).EnsureBallotAsync(areas, Today);
    }

    private async Task<List<Election>> StoredAsync()
    {
        using var context = _database.CreateContext();
        return await context.Elections.AsNoTracking().Include(e => e.Referendums).Include(e => e.Contests).ThenInclude(c => c.Candidates).ToListAsync();
    }
}
