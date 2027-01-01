using System.Net;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Tests.Unit;

/// <summary>The pages are shortened copies of the state's.</summary>
public sealed class VirginiaElectionTests : IDisposable
{
    private static readonly DateTime Today = new(2099, 1, 1);
    private const string Chesterfield = "va:county:041";
    private const string Dale = "va:county:041:DALE DISTRICT";
    private const string BelleHaven = "va:town:05912";
    private const string State = "ocd-division/country:us/state:va";

    private const string Header = "<tr><td>Locality</td><td>Office Title</td><td>District</td><td>Number of Seats</td>" +
        "<td>Special Office Unexpired Term End Date</td><td>Candidate Party</td><td>Candidate Name</td><td>Campaign Email</td></tr>";
    // The state leaves out empty cells at the end of a row.
    private const string Supervisor = "<tr><td>CHESTERFIELD COUNTY</td><td>Member Board of Supervisors</td><td>Dale District</td><td>1</td><td></td><td>Independent</td><td>Alex  Example, Jr.</td></tr>";
    private const string Sheriff = "<tr><td>CHESTERFIELD COUNTY</td><td>Sheriff</td><td>Chesterfield County</td><td>1</td><td></td><td>Republican</td><td>Pat Example</td><td>private@example.com</td></tr>";
    private const string Mayor = "<tr><td>ACCOMACK COUNTY</td><td>Mayor - Belle Haven</td><td>Town of Belle Haven</td><td>1</td><td>12/31/2100</td><td>Independent</td><td>Sam Example</td><td></td></tr>";

    private const string StateHeader = "<tr><td>Office Ballot Order</td><td>Office Title</td><td>District</td><td>Political Party</td><td>Ballot Order</td>" +
        "<td>Candidate Name</td><td>Incumbent</td><td>Candidate Status</td><td>Campaign Email</td></tr>";

    private const string Referendums = """
        <table><tr><td>Locality</td><td>Active</td><td>Referendum Area</td><td>Referendum Title</td><td>Referendum Text</td></tr>
        <tr><td></td><td>Yes</td><td>Statewide</td><td>Proposed Constitutional Amendment Question 1</td><td>Question: Should the Constitution be amended?</td></tr>
        <tr><td>CHESTERFIELD COUNTY</td><td>Yes</td><td>Locality</td><td>Sales Tax</td><td>Shall the County levy a sales tax &amp; use it for schools? []YES []NO</td></tr>
        <tr><td>CHESTERFIELD COUNTY</td><td>Yes</td><td>District</td><td>Sanitary District</td><td>Shall part of the County form a district?</td></tr>
        </table>
        """;

    private readonly SqliteDatabase _database = new();

    [Theory]
    [InlineData("CHESTERFIELD COUNTY", "Member Board of Supervisors", "Dale District", Dale)]
    [InlineData("Chesterfield County", "Member School Board", "DALE", Dale)]
    [InlineData("CHESTERFIELD COUNTY", "Sheriff", "", Chesterfield)]
    [InlineData("CHESTERFIELD COUNTY", "Treasurer", "Chesterfield County", Chesterfield)]
    // An office shared by a county and a city is listed under both.
    [InlineData("GALAX CITY", "Sheriff", "Galax City, Grayson County", "va:county:640")]
    [InlineData("GRAYSON COUNTY", "Sheriff", "Galax City, Grayson County", "va:county:077")]
    [InlineData("ACCOMACK COUNTY", "Mayor - Belle Haven", "Town of Belle Haven", BelleHaven)]
    [InlineData("ACCOMACK COUNTY", "Mayor - Belle Haven", "", BelleHaven)]
    [InlineData("ROCKINGHAM COUNTY", "Member Town Council - Mt Crawford", "TOWN OF MT CRAWFORD", "va:town:53864")]
    [InlineData("WESTMORELAND COUNTY", "Member School Board - Colonial Beach", "COLONIAL BEACH", "va:town:18400")]
    [InlineData("HAMPTON CITY", "Mayor", "", "va:county:650")]
    // Wards of towns aren't on the map.
    [InlineData("NOTTOWAY COUNTY", "Member Town Council", "BLACKSTONE WARD A", null)]
    [InlineData("BRUNSWICK COUNTY", "Member Town Council - Lawrenceville", "District 1", null)]
    // A mayor of a county, a state office and names that aren't known.
    [InlineData("ACCOMACK COUNTY", "Mayor", "", null)]
    [InlineData("PRINCE WILLIAM COUNTY", "Member, House of Delegates", "20th District", null)]
    [InlineData("CHESTERFIELD COUNTY", "Member Board of Supervisors", "Nowhere District", null)]
    [InlineData("NOWHERE COUNTY", "Sheriff", "", null)]
    public void Races_AreMatchedToTheAreaThatVotesOnThem(string locality, string office, string district, string? area) =>
        Assert.Equal(area, VirginiaAreas.ForRace(locality, office, district));

    [Theory]
    [InlineData("CHESTERFIELD COUNTY", "Locality", "Shall the County levy a sales tax?", Chesterfield)]
    // Older lists don't say which area votes.
    [InlineData("CHESTERFIELD COUNTY", null, "Shall the County levy a sales tax?", Chesterfield)]
    [InlineData("FREDERICK COUNTY", null, "Shall the Town of Stephens City, Virginia contract a debt?", "va:town:75344")]
    [InlineData("PULASKI COUNTY", "District", "Shall pari-mutuel wagering be permitted?", null)]
    [InlineData("", "Statewide", "Should the Constitution be amended?", "ocd-division/country:us/state:va")]
    public void Referendums_AreMatchedToTheAreaThatVotesOnThem(string locality, string? area, string text, string? expected) =>
        Assert.Equal(expected, VirginiaAreas.ForReferendum(locality, area, text));

    [Fact]
    public async Task StoresOnlyTheVotersOwnRacesAndReferendums()
    {
        var site = Site(rows: [Supervisor, Sheriff, Mayor]);

        await EnsureAsync(site, Chesterfield, Dale);

        var election = Assert.Single(await StoredAsync());
        Assert.Equal(("2099 Virginia General Election", new DateTime(2099, 11, 3)), (election.Name, election.ElectionDate));
        Assert.Equal(["Chesterfield County, Member Board of Supervisors, Dale District", "Chesterfield County, Sheriff"],
            election.Contests.Select(c => c.OfficeName).Order());
        Assert.Equal(("Alex Example, Jr.", "Independent"), election.Contests.Single(c => c.OcdId == Dale).Candidates.Select(c => (c.Name, c.Party)).Single());
        Assert.All(election.Contests, c => Assert.Equal(BallotSources.Virginia, c.Source));

        var referendum = Assert.Single(election.Referendums);
        Assert.Equal(("Chesterfield County, Sales Tax", "Shall the County levy a sales tax & use it for schools?"), (referendum.Title, referendum.Description));
        Assert.Equal("https://www.elections.virginia.gov/casting-a-ballot/candidate-list/november-2099-referendums/", referendum.SourceUrl);
        // The site asks programs not to download its spreadsheets.
        Assert.DoesNotContain(site.Urls, u => u.EndsWith(".xlsx"));
    }

    [Fact]
    public async Task StatewideAndGeneralAssemblyRaces_AreStoredForTheVotersDistricts()
    {
        string[] stateRows =
        [
            "<tr><td>1</td><td>Governor</td><td></td><td>Democrat</td><td>1</td><td>Pat Statewide</td><td>No</td><td>Qualified</td><td></td></tr>",
            "<tr><td>2</td><td>Attorney General</td><td></td><td>Republican</td><td>1</td><td>Lee Statewide</td><td>No</td><td>Qualified</td><td></td></tr>",
            "<tr><td>3</td><td>Member, House of Delegates</td><td>48</td><td>Republican</td><td>1</td><td>Sam Delegate</td><td>No</td><td>Qualified</td><td></td></tr>",
            "<tr><td>3</td><td>Member, House of Delegates</td><td>49</td><td>Democrat</td><td>1</td><td>Kim Elsewhere</td><td>No</td><td>Qualified</td><td></td></tr>",
            "<tr><td>4</td><td>Member, Senate of Virginia</td><td>9</td><td>Democrat</td><td>1</td><td>Jo Senator</td><td>No</td><td>Withdrawn</td><td></td></tr>",
            "<tr><td>5</td><td>Member, House of Representatives</td><td>5</td><td>Democrat</td><td>1</td><td>Pat Federal</td><td>No</td><td>Qualified</td><td></td></tr>"
        ];

        await EnsureAsync(Site(rows: [Supervisor], stateRows: stateRows), Dale, State, State + "/sldl:48", State + "/sldu:9");

        var election = Assert.Single(await StoredAsync());
        Assert.Equal(
        [
            ("Chesterfield County, Member Board of Supervisors, Dale District", Dale),
            ("Virginia Attorney General", State),
            ("Virginia Governor", State),
            ("Virginia House of Delegates, District 48", State + "/sldl:48")
        ], election.Contests.Select(c => (c.OfficeName, c.OcdId)).Order());
        Assert.Equal(("Pat Statewide", "Democratic"), election.Contests.Single(c => c.OfficeName == "Virginia Governor").Candidates.Select(c => (c.Name, c.Party)).Single());
        // Constitutional amendments are on every ballot in the state.
        Assert.Contains(election.Referendums, r => (r.Title, r.OcdId) == ("Virginia, Proposed Constitutional Amendment Question 1", State));
    }

    [Theory]
    [InlineData("Governor", "", "Virginia Governor", "ocd-division/country:us/state:va")]
    [InlineData("Lieutenant Governor", "", "Virginia Lieutenant Governor", "ocd-division/country:us/state:va")]
    [InlineData("Member, House of Delegates", "048", "Virginia House of Delegates, District 48", "ocd-division/country:us/state:va/sldl:48")]
    [InlineData("Member, Senate of Virginia - Special", "9", "Virginia State Senate, District 9", "ocd-division/country:us/state:va/sldu:9")]
    public void StateOffices_AreNamedAndPlacedByDistrict(string office, string district, string name, string area) =>
        Assert.Equal((name, area), VirginiaElections.StateRace(office, district));

    [Fact]
    public void FederalOffices_AreLeftToTheFec() =>
        Assert.Null(VirginiaElections.StateRace("Member, House of Representatives", "5"));

    [Fact]
    public async Task TownRaces_AreNamedAfterTheTown_AndTheRestOfATermIsSeparate()
    {
        await EnsureAsync(Site(rows: [Mayor]), BelleHaven);

        Assert.Equal("Town of Belle Haven, Mayor (unexpired term)", Assert.Single(Assert.Single(await StoredAsync()).Contests).OfficeName);
    }

    [Fact]
    public async Task Primaries_AreNamedByParty()
    {
        var header = "<tr><td>Locality Name</td><td>Office Title</td><td>District</td><td>Political Party</td><td>Candidate Name</td><td>Candidate Status</td></tr>";
        string[] rows =
        [
            "<tr><td>CHESTERFIELD COUNTY</td><td>Sheriff</td><td></td><td>Democrat</td><td>Pat Example</td><td>Qualified</td></tr>",
            "<tr><td>CHESTERFIELD COUNTY</td><td>Sheriff</td><td></td><td>Democrat</td><td>Lee Example</td><td>Withdrawn</td></tr>"
        ];

        await EnsureAsync(Site("June 15, 2099 Primary Elections", rows, header), Chesterfield);

        var election = Assert.Single(await StoredAsync());
        Assert.Equal("2099 Virginia Primary Election", election.Name);
        var contest = Assert.Single(election.Contests);
        Assert.Equal("Chesterfield County, Sheriff (Democratic primary)", contest.OfficeName);
        Assert.Equal("Pat Example", Assert.Single(contest.Candidates).Name);
    }

    [Fact]
    public async Task UnreadablePages_KeepWhatIsStored()
    {
        await EnsureAsync(Site(rows: [Supervisor]), Dale);

        await EnsureAsync(StubHttpHandler.Returning("", HttpStatusCode.InternalServerError), Dale);
        await EnsureAsync(StubHttpHandler.Returning("<html>Down for maintenance</html>"), Dale);
        await EnsureAsync(Site(rows: [Supervisor], header: "<tr><td>Something else</td></tr>"), Dale);

        Assert.Single(Assert.Single(await StoredAsync()).Contests);
    }

    [Fact]
    public async Task ElectionsThatAreOver_AreLeftOut()
    {
        await EnsureAsync(Site("November 4, 2098 General and Special Elections", [Supervisor]), Dale);

        Assert.Empty(await StoredAsync());
    }

    [Theory]
    [InlineData("rooftop", true)]
    // Only somewhere in the ZIP code.
    [InlineData("place", false)]
    public async Task Addresses_AreMatchedByMap(string accuracy, bool found)
    {
        // Chesterfield County's government center, a public building.
        var geocodio = StubHttpHandler.Returning($$$"""
            {"results":[{"address_components":{"state":"VA"},"location":{"lat":37.37668,"lng":-77.50608},"accuracy_type":"{{{accuracy}}}","fields":{} }]}
            """);

        var areas = (await BallotServices.Geocodio(geocodio).GetOcdIdsForAddressAsync("9901 Lori Rd, Chesterfield, VA 23832")).Where(LocalAreas.IsLocal).ToList();

        foreach (var area in new[] { Chesterfield, Dale }) Assert.Equal(found, areas.Contains(area));
        Assert.Contains("fields=cd,stateleg,census&", Assert.Single(geocodio.Urls));
    }

    [Fact]
    public async Task Towns_AreFoundByCensusPlace()
    {
        // Blacksburg's municipal building, a public building.
        var geocodio = StubHttpHandler.Returning("""
            {"results":[{"address_components":{"state":"VA"},"location":{"lat":37.22767,"lng":-80.41383},"accuracy_type":"rooftop",
            "fields":{"census":{"2024":{"county_fips":"51121","place":{"fips":"5107784"} } } } }]}
            """);

        var areas = (await BallotServices.Geocodio(geocodio).GetOcdIdsForAddressAsync("300 S Main St, Blacksburg, VA 24060")).Where(LocalAreas.IsLocal).ToList();

        Assert.Equal(["va:county:121", "va:county:121:DISTRICT A", "va:town:07784"], areas.Order());
    }

    public void Dispose() => _database.Dispose();

    /// <summary>Answers like the state's site, with one election's local candidate list and referendums.</summary>
    private static StubHttpHandler Site(string heading = "November 3, 2099 General and Special Elections", string[]? rows = null, string header = Header,
        string[]? stateRows = null) => new(url =>
        (HttpStatusCode.OK, url switch
        {
            _ when url.EndsWith("/local-offices/") => $"<h1>Local Offices</h1><table>{header}{string.Join("", rows ?? [])}</table>",
            _ when url.EndsWith("/statewide-and-house-of-del/") => $"<h1>Statewide</h1><table>{StateHeader}{string.Join("", stateRows ?? [])}</table>",
            _ when url.EndsWith("/november-2099-referendums/") => Referendums,
            _ => $"""
                <main><h1>Candidates &amp; Referendums</h1><h2><span>Qualified Candidate Lists</span></h2>
                <h4><span>{heading}</span></h4>
                <ul><li><a href="/casting-a-ballot/candidate-list/local-offices/">2099 Local Offices Candidate List</a></li>
                <li><a href="/media/castyourballot/candidatelist/2099/Local-Offices.xlsx">Local Offices Candidate List (spreadsheet)</a></li>
                <li><a href="/casting-a-ballot/candidate-list/statewide-and-house-of-del/">2099 Statewide and VA House of Delegates Candidates List</a></li>
                <li><a href="/casting-a-ballot/candidate-list/all-offices/">2099 All Offices Candidates List by Locality</a></li></ul>
                <h3>Note:</h3><p><a href="/casting-a-ballot/previous-candidate-lists/">Previous Candidate Lists</a></p>
                <h2>Referendum Lists</h2><h4>{heading}</h4>
                <ul><li><a href="/casting-a-ballot/candidate-list/november-2099-referendums/">Proposed Constitutional Amendments and Local Referendums</a></li></ul></main>
                """
        }));

    private async Task EnsureAsync(StubHttpHandler site, params string[] areas)
    {
        using var context = _database.CreateContext();
        await new LocalBallotService(context, [BallotServices.Virginia(site)]).EnsureBallotAsync(areas, Today);
    }

    private async Task<List<Election>> StoredAsync()
    {
        using var context = _database.CreateContext();
        return await context.Elections.AsNoTracking().Include(e => e.Referendums).Include(e => e.Contests).ThenInclude(c => c.Candidates).ToListAsync();
    }
}
