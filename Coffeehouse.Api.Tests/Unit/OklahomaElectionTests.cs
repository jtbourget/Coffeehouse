using System.Net;
using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Tests.Unit;

/// <summary>The list follows the State Election Board's page, shortened, with made-up candidates.</summary>
public sealed class OklahomaElectionTests : IDisposable
{
    private static readonly DateTime Today = new(2099, 1, 5);
    private static readonly DateTime ElectionDay = new(2099, 2, 10);

    private const string Hinton = "ok:school:4014610";
    private const string Edmond = "ok:school:4010590";
    private const string EdmondZoneTwo = Edmond + ":2";
    private const string OklahomaCity = "ok:city:55000";
    private const string OklahomaCityWardFive = OklahomaCity + ":ward:5";
    private const string Yukon = "ok:city:82950";
    private const string Choctaw = "ok:county:choctaw";

    private const string NextElection = """
        <p><b><a href=\"https://hosting.okelections.gov/electionlist.html\">February 10 Election</a></b></p>
        """;

    private static readonly string List = Page(
        County("09", "CANADIAN"),
        Entity("HINTON PUBLIC SCHOOLS"), Contest("BOARD MEMBER - OFFICE NO. 2"), Candidate("ANN LEE"), Candidate("SAMANTHA McGEE"),
        Entity("CITY OF YUKON"), Contest("MAYOR"), Candidate("BOB O'NEAL"), Candidate("CARL DAY"),
        Entity("CANADIAN VALLEY TECH CENTER"), Contest("BOARD MEMBER - OFFICE NO. 4"), Candidate("DAN FOX"), Candidate("EVE HALL"),
        County("10", "BLAINE"),
        // A district in several counties is listed under each.
        Entity("HINTON PUBLIC SCHOOLS"), Contest("BOARD MEMBER - OFFICE NO. 2"), Candidate("ANN LEE"), Candidate("SAMANTHA McGEE"),
        Contest("PROPOSITION NO. 1"),
        County("12", "CHOCTAW"),
        Entity("CHOCTAW COUNTY QUESTIONS"), Contest("PROPOSITION"),
        Entity("MONKEY ISLAND FIRE DISTRICT"), Contest("PROPOSITION"),
        County("55", "OKLAHOMA"),
        Entity("CITY OF OKLAHOMA CITY"), Contest("COUNCILMEMBER - COUNCILMEMBER, WARD 5"), Candidate("GIL WEST"), Candidate("HAL YOUNG"),
        Entity("CITY OF BETHANY"), Contest("COUNCILMEMBER - COUNCILMEMBER, WARD 2"), Candidate("IDA KING"), Candidate("JON LANE"),
        Entity("EDMOND PUBLIC SCHOOLS"), Contest("BOARD MEMBER - OFFICE NO. 2 (Unexpired Term)"), Candidate("KIM MOSS"), Candidate("LEO NASH"));

    private readonly SqliteDatabase _database = new();

    [Fact]
    public async Task List_IsStoredForTheVotersOwnAreas()
    {
        await EnsureAsync(Site(), Hinton, Yukon, OklahomaCity, OklahomaCityWardFive, Edmond, EdmondZoneTwo, Choctaw);

        var election = Assert.Single(await StoredAsync());
        Assert.Equal("February 2099 Oklahoma Election", election.Name);
        Assert.Equal(ElectionDay, election.ElectionDate);
        Assert.Equal(new[]
        {
            ("City of Oklahoma City Councilmember, Ward 5", OklahomaCityWardFive),
            ("City of Yukon Mayor", Yukon),
            ("Edmond Public Schools Board Member, Office No. 2 (unexpired term)", EdmondZoneTwo),
            ("Hinton Public Schools Board Member, Office No. 2", Hinton)
        }, election.Contests.Select(c => (c.OfficeName, c.OcdId)).Order());
        Assert.All(election.Contests, c => Assert.Equal(BallotSources.Oklahoma, c.Source));
        Assert.Equal(new[] { "Ann Lee", "Samantha McGee" },
            election.Contests.Single(c => c.OcdId == Hinton).Candidates.Select(c => c.Name).Order());
        Assert.Contains("Bob O'Neal", election.Contests.Single(c => c.OcdId == Yukon).Candidates.Select(c => c.Name));

        Assert.Equal(new[]
        {
            ("Choctaw County Questions Proposition", Choctaw),
            ("Hinton Public Schools Proposition No. 1", Hinton)
        }, election.Referendums.Select(r => (r.Title, r.OcdId)).Order());
        Assert.All(election.Referendums, r => Assert.Equal(OklahomaElections.VoterPortal, r.SourceUrl));
    }

    [Fact]
    public async Task OtherAreas_AreNotStored()
    {
        await EnsureAsync(Site(), "ok:city:99999", "ok:school:4000000", "ok:county:tulsa");

        Assert.Empty(await StoredAsync());
    }

    [Theory]
    // Edmond's board members are elected by their own zone only.
    [InlineData("EDMOND PUBLIC SCHOOLS", "BOARD MEMBER - OFFICE NO. 3", Edmond + ":3")]
    // Hinton's whole district votes.
    [InlineData("HINTON PUBLIC SCHOOLS", "BOARD MEMBER - OFFICE NO. 5", Hinton)]
    [InlineData("CITY OF OKLAHOMA CITY", "COUNCILMEMBER - WARD 5 COUNCILMEMBER", OklahomaCityWardFive)]
    [InlineData("CITY OF OKLAHOMA CITY", "MAYOR", OklahomaCity)]
    // Poteau has wards, but the whole city votes on each.
    [InlineData("CITY OF POTEAU", "COUNCILMEMBER - COUNCILMEMBER WARD 2", "ok:city:60350")]
    [InlineData("CITY OF SAND SPRINGS", "COUNCILMEMBER - CITY COUNCILMEMBER, AT LARGE", "ok:city:65300")]
    // Cities whose wards aren't mapped, tech centers, and districts two schools share a name with are left out.
    [InlineData("CITY OF BRISTOW", "COUNCILMEMBER - COUNCILMEMBER WARD 2", null)]
    [InlineData("CITY OF STILLWATER", "COUNCILMEMBER - COUNCILOR NO. 2", null)]
    [InlineData("CANADIAN VALLEY TECH CENTER", "BOARD MEMBER - OFFICE NO. 4", null)]
    [InlineData("GRAND VIEW PUBLIC SCHOOLS", "BOARD MEMBER - OFFICE NO. 2", null)]
    [InlineData("TULSA COUNTY", "COUNTY COMMISSIONER DISTRICT 2", null)]
    public void Races_AreMatchedToTheAreaThatVotes(string entity, string contest, string? expected)
    {
        var area = OklahomaElections.Race(entity, contest)?.Area;

        Assert.Equal(expected, area);
    }

    [Theory]
    [InlineData("FARGO-GAGE PUBLIC SCHOOLS", "4011430")]
    [InlineData("CHOCTAW-NICOMA PARK PS", "4007620")]
    [InlineData("THOMAS-FAY-CUSTER UNIFIED DIST", "4000015")]
    [InlineData("GRAND VIEW PUBLIC SCHOOLS", null)]
    public void SchoolNames_MatchCensusCodes(string name, string? code)
    {
        Assert.Equal(code, OklahomaAreas.SchoolCode(name));
    }

    [Fact]
    public async Task ListForAnotherDate_IsNotRead()
    {
        // While the list is being replaced, the next election page can already name another one.
        await EnsureAsync(Site(NextElection.Replace("February 10", "April 7")), Hinton);

        Assert.Empty(await StoredAsync());
    }

    [Theory]
    [InlineData("not found", HttpStatusCode.NotFound)]
    [InlineData("", HttpStatusCode.InternalServerError)]
    public async Task FailedReads_KeepWhatIsStored(string body, HttpStatusCode status)
    {
        await EnsureAsync(Site(), Hinton);

        await EnsureAsync(new StubHttpHandler(_ => (status, body)), Hinton);

        Assert.Single(Assert.Single(await StoredAsync()).Contests);
    }

    [Fact]
    public async Task VotersInOtherStates_CauseNoRequests()
    {
        var site = Site();

        await EnsureAsync(site, "ocd-division/country:us/state:tx", "mn:school:012450");

        Assert.Empty(site.Urls);
    }

    [Fact]
    public async Task StoredRaces_SurviveStartup()
    {
        await EnsureAsync(Site(), Hinton);

        using (var context = _database.CreateContext()) await VerifiedBallotSeeder.SeedAsync(context);

        Assert.Single((await StoredAsync()).Single(e => e.ElectionDate == ElectionDay).Contests);
    }

    [Theory]
    // Oklahoma City's ward 5, in Moore Public Schools' zone 4.
    [InlineData("rooftop", 35.32964, -97.5555, "4020250", new[] { "ok:county:cleveland", OklahomaCity, OklahomaCityWardFive, "ok:school:4020250", "ok:school:4020250:4" })]
    // Without the school district, its zone doesn't count.
    [InlineData("rooftop", 35.32964, -97.5555, null, new[] { "ok:county:cleveland", OklahomaCity, OklahomaCityWardFive })]
    // A ZIP code can be in several districts.
    [InlineData("place", 35.32964, -97.5555, "4020250", new string[0])]
    public async Task Addresses_AreMatchedToCitiesSchoolsAndWards(string accuracy, double lat, double lng, string? school, string[] expected)
    {
        var schools = school == null ? "" : ",\"school_districts\":{\"unified\":{\"lea_code\":\"" + school + "\"}}";
        var geocodio = StubHttpHandler.Returning(
            "{\"results\":[{\"address_components\":{\"state\":\"OK\",\"county\":\"Cleveland County\"},"
            + $"\"location\":{{\"lat\":{lat},\"lng\":{lng}}},\"accuracy_type\":\"{accuracy}\","
            + "\"fields\":{\"census\":{\"2020\":{\"county_fips\":\"40027\",\"place\":{\"fips\":\"4055000\"}}}" + schools + "}}]}");

        var areas = (await BallotServices.Geocodio(geocodio).GetOcdIdsForAddressAsync("1 Main St, Oklahoma City, OK 73160")).Where(LocalAreas.IsLocal);

        Assert.Equal(expected.Order(), areas.Order());
        Assert.Contains("fields=cd,stateleg,census,school&", Assert.Single(geocodio.Urls));
    }

    [Theory]
    [InlineData("BRANDI StCLAIR", "Brandi StClair")]
    [InlineData("MIRANDA  HUTCHINS", "Miranda Hutchins")]
    [InlineData("TRA' CHAMBERS", "Tra' Chambers")]
    [InlineData("DAVID M. MASON", "David M. Mason")]
    public void CandidateNames_LoseTheirCapitals(string listed, string expected)
    {
        Assert.Equal(expected, OklahomaElections.CandidateName(listed));
    }

    public void Dispose() => _database.Dispose();

    private static StubHttpHandler Site(string nextElection = NextElection) => new(url => url switch
    {
        OklahomaElections.NextElectionPage => (HttpStatusCode.OK, nextElection),
        OklahomaElections.ListUrl => (HttpStatusCode.OK, List),
        _ => (HttpStatusCode.NotFound, "")
    });

    private static string Page(params string[] rows) =>
        "<HTML><HEAD><TITLE>FEBRUARY / 2099  List of Elections</TITLE></HEAD><BODY>" + string.Join("\n", rows) + "</BODY></HTML>";

    private static string County(string number, string name) =>
        $"<BR>\n<font size=\"5\" ><B><U> <A NAME={number}>{name}</A></U></B></font>";

    private static string Row(int level, string text) =>
        "<TABLE CELLSPACING=3 BORDER=0 WIDTH=1000><TR>" + string.Concat(Enumerable.Repeat("<TD WIDTH=10></TD>", level))
        + $"<TD WIDTH={1000 - 10 * level}> {text}</TD></TR></TABLE>";

    private static string Entity(string name) => $"<font size=\"4\" ><B>{Row(1, name)}</B></font>";

    private static string Contest(string name) => $"<font size=\"3\" >{Row(2, $"<B>{name}</B>")}</font>";

    private static string Candidate(string name) => Row(3, name);

    private async Task EnsureAsync(StubHttpHandler site, params string[] areas)
    {
        using var context = _database.CreateContext();
        await new LocalBallotService(context, [BallotServices.Oklahoma(site)]).EnsureBallotAsync(areas, Today);
    }

    private async Task<List<Election>> StoredAsync()
    {
        using var context = _database.CreateContext();
        return await context.Elections.AsNoTracking()
            .Include(e => e.Contests).ThenInclude(c => c.Candidates)
            .Include(e => e.Referendums)
            .AsSplitQuery()
            .ToListAsync();
    }
}
