using System.Net;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Tests.Unit;

/// <summary>The pages are shortened copies of the state's, with made-up candidates.</summary>
public sealed class DelawareElectionTests : IDisposable
{
    private static readonly DateTime Today = new(2099, 1, 1);
    private const string NewCastle = "de:county:003";
    private const string Council4 = "de:county:003:district:4";
    private const string Wilmington = "de:city:wilmington";
    private const string Christina = "de:school:christina";

    /// <summary>The areas of the Louis L. Redding City/County Building in Wilmington, a public building.</summary>
    private static readonly string[] CityHall = [NewCastle, Council4, Christina, Wilmington, "de:city:wilmington:district:4"];

    private readonly SqliteDatabase _database = new();

    [Theory]
    [InlineData("New Castle County Council District 4", Council4)]
    [InlineData("New Castle County  Council District 10", "de:county:003:district:10")]
    [InlineData("Kent County Levy Court District 3", "de:county:001:district:3")]
    [InlineData("Sussex County Council District 5", "de:county:005:district:5")]
    [InlineData("Kent County Levy Court At-Large", "de:county:001")]
    [InlineData("New Castle County President of County Council", NewCastle)]
    [InlineData("Sussex County Register of Wills", "de:county:005")]
    [InlineData("City of Wilmington Mayor", Wilmington)]
    [InlineData("City of Wilmington City Council Member At-Large", Wilmington)]
    [InlineData("City of Wilmington City Council District 8", "de:city:wilmington:district:8")]
    // State and federal offices have their own sources.
    [InlineData("State Representative District 5", null)]
    [InlineData("U.S. Senator", null)]
    [InlineData("Governor", null)]
    public void Offices_AreMatchedToTheAreaThatVotesOnThem(string office, string? area) =>
        Assert.Equal(area, DelawareAreas.ForOffice(office));

    [Theory]
    // Every voter in the school district votes for every seat; nominating districts only say where candidates live.
    [InlineData("Christina School District", "Nominating District C", Christina)]
    [InlineData("Red Clay Consolidated School District", "Nominating District F", "de:school:red-clay")]
    [InlineData("Milford School District **", "At-Large", "de:school:milford")]
    [InlineData("Cape Henlopen School District", "At-large", "de:school:cape-henlopen")]
    // Except in Indian River, whose members are elected by their own district's voters.
    [InlineData("Indian River School District", "District 1", "de:school:indian-river:district:1")]
    [InlineData("Indian River School District", "Nominating District 5", "de:school:indian-river:district:5")]
    [InlineData("Indian River School District", "At-Large", null)]
    [InlineData("Nowhere School District", "At-Large", null)]
    public void SchoolSeats_AreMatchedToTheAreaThatVotesOnThem(string district, string seat, string? area) =>
        Assert.Equal(area, DelawareAreas.ForSchoolSeat(district, seat));

    [Theory]
    [InlineData("State Senator District 5", "Delaware State Senate, District 5", "ocd-division/country:us/state:de/sldu:5")]
    [InlineData("State Representative District 20", "Delaware House of Representatives, District 20", "ocd-division/country:us/state:de/sldl:20")]
    [InlineData("Auditor of Accounts", "Delaware Auditor of Accounts", "ocd-division/country:us/state:de")]
    [InlineData("Governor", "Delaware Governor", "ocd-division/country:us/state:de")]
    public void StateOffices_AreNamedAndPlaced(string office, string name, string area) =>
        Assert.Equal((name, area), DelawareElections.StateRace(office));

    [Theory]
    [InlineData("U.S. Senator")]
    [InlineData("Representative in Congress")]
    [InlineData("New Castle County Sheriff")]
    public void OtherOffices_AreNotStateRaces(string office) => Assert.Null(DelawareElections.StateRace(office));

    [Fact]
    public async Task GeneralAssemblyRaces_AreStoredForTheVotersDistrict()
    {
        await EnsureAsync(Site(), Today, [.. CityHall, "ocd-division/country:us/state:de", "ocd-division/country:us/state:de/sldl:4"]);

        var election = Assert.Single(await StoredAsync(), e => e.ElectionDate == new DateTime(2099, 11, 3));
        Assert.Contains(election.Contests, c => (c.OfficeName, c.OcdId) == ("Delaware House of Representatives, District 4", "ocd-division/country:us/state:de/sldl:4"));
        Assert.DoesNotContain(election.Contests, c => c.OfficeName.Contains("Senator"));
    }

    [Fact]
    public async Task StoresOnlyTheVotersOwnRaces()
    {
        var site = Site();

        await EnsureAsync(site, Today, CityHall);

        var election = Assert.Single(await StoredAsync(), e => e.ElectionDate == new DateTime(2099, 11, 3));
        Assert.Equal("2099 Delaware General Election", election.Name);
        Assert.Equal(["City of Wilmington City Council District 4", "City of Wilmington Mayor", "New Castle County Council District 4",
            "New Castle County Sheriff"], election.Contests.Select(c => c.OfficeName).Order());
        // The address, phone and email under each name are left out, and withdrawn candidates too.
        Assert.Equal([("Alex Example", "Democratic"), ("Sam \"Sammy\" Example", "Independent Party of Delaware")],
            election.Contests.Single(c => c.OcdId == Council4).Candidates.Select(c => (c.Name, c.Party)).Order());
        // This cell isn't closed in the state's page.
        Assert.Equal("Lee Example", Assert.Single(election.Contests.Single(c => c.OcdId == Wilmington).Candidates).Name);
        Assert.All(election.Contests, c => Assert.Equal(BallotSources.Delaware, c.Source));
        // Presidential primaries and write-in lists aren't read, nor elections that are over.
        Assert.DoesNotContain(site.Urls, u => u.Contains("pres_") || u.Contains("_wcddt_") || u.Contains("2098"));
    }

    [Fact]
    public async Task Primaries_InTheOlderLayout_AreNamedByParty()
    {
        await EnsureAsync(Site(), Today, CityHall);

        var election = Assert.Single(await StoredAsync(), e => e.ElectionDate == new DateTime(2099, 9, 8));
        Assert.Equal("2099 Delaware Primary Election", election.Name);
        var contest = Assert.Single(election.Contests);
        Assert.Equal("New Castle County Council District 4 (Democratic primary)", contest.OfficeName);
        Assert.Equal(["Kim Example", "Robin Example"], contest.Candidates.Select(c => c.Name).Order());
    }

    [Fact]
    public async Task SchoolBoards_ListEveryoneWhoFiled_UntilFilingCloses()
    {
        await EnsureAsync(Site(), Today, Christina, "de:school:indian-river", "de:school:indian-river:district:1", "de:school:capital");

        var election = Assert.Single(await StoredAsync(), e => e.ElectionDate == new DateTime(2099, 5, 12));
        Assert.Equal("2099 Delaware School Board Elections", election.Name);
        Assert.Equal(["Capital School Board, At-Large", "Christina School Board, Nominating District C",
            "Christina School Board, Nominating District F (unexpired term)", "Indian River School Board, District 1"],
            election.Contests.Select(c => c.OfficeName).Order());
        Assert.All(election.Contests.SelectMany(c => c.Candidates), c => Assert.Equal("Nonpartisan", c.Party));
    }

    [Fact]
    public async Task AfterFilingCloses_SeatsWithNoMoreCandidatesThanSeats_AreLeftOut()
    {
        // Filing closed on Friday, March 6, 2099. Uncontested candidates are declared elected without a vote.
        await EnsureAsync(Site(), new DateTime(2099, 3, 9), Christina, "de:school:indian-river", "de:school:indian-river:district:1",
            "de:school:capital");

        var election = Assert.Single(await StoredAsync(), e => e.ElectionDate == new DateTime(2099, 5, 12));
        // Capital has 2 candidates for 2 seats, Christina's District C 1 for 1 seat, and Indian River 3 for 2 seats.
        Assert.Equal(["Christina School Board, Nominating District F (unexpired term)", "Indian River School Board, District 1"],
            election.Contests.Select(c => c.OfficeName).Order());
    }

    [Fact]
    public async Task IndianRiverSeats_AreOnlyForTheirOwnDistrictsVoters()
    {
        await EnsureAsync(Site(), Today, "de:school:indian-river", "de:school:indian-river:district:2");

        Assert.DoesNotContain(await StoredAsync(), e => e.ElectionDate == new DateTime(2099, 5, 12));
    }

    [Fact]
    public async Task SchoolReferendums_LinkToTheSampleBallot()
    {
        await EnsureAsync(Site(), Today, "de:school:caesar-rodney");

        var election = Assert.Single(await StoredAsync());
        Assert.Equal(("February 2099 Delaware School Referendums", new DateTime(2099, 2, 9)), (election.Name, election.ElectionDate));
        var referendum = Assert.Single(election.Referendums);
        Assert.Equal("Caesar Rodney School District Referendum", referendum.Title);
        Assert.Equal("https://elections.delaware.gov/school/caesarrodney/referenda/2099/CaesarRodney_20990209_sample_ballot.pdf", referendum.SourceUrl);
    }

    [Fact]
    public async Task UnreadablePages_KeepWhatIsStored()
    {
        await EnsureAsync(Site(), Today, CityHall);
        var stored = (await StoredAsync()).Sum(e => e.Contests.Count);

        await EnsureAsync(StubHttpHandler.Returning("", HttpStatusCode.InternalServerError), Today, CityHall);
        await EnsureAsync(StubHttpHandler.Returning("<html>Down for maintenance</html>"), Today, CityHall);
        await EnsureAsync(Site(general: "<table><tr><th>Something else</th></tr></table>"), Today, CityHall);

        Assert.Equal(stored, (await StoredAsync()).Sum(e => e.Contests.Count));
    }

    [Theory]
    // The Louis L. Redding City/County Building in Wilmington.
    [InlineData(39.742947, -75.54672, "1077580", new[] { NewCastle, Council4, Christina, Wilmington, "de:city:wilmington:district:4" })]
    // Kent County's administration building in Dover.
    [InlineData(39.155186, -75.506797, "1021200", new[] { "de:county:001", "de:county:001:district:3", "de:school:capital" })]
    // Sussex County's offices on The Circle in Georgetown, in Indian River's first district.
    [InlineData(38.689882, -75.385152, "1029090",
        new[] { "de:county:005", "de:county:005:district:5", "de:school:indian-river", "de:school:indian-river:district:1" })]
    public async Task Addresses_AreMatchedByMap(double latitude, double longitude, string place, string[] expected)
    {
        var geocodio = StubHttpHandler.Returning($$$"""
            {"results":[{"address_components":{"state":"DE"},"location":{"lat":{{{latitude}}},"lng":{{{longitude}}}},"accuracy_type":"rooftop",
            "fields":{"census":{"2024":{"county_fips":"10003","place":{"fips":"{{{place}}}"} } } } }]}
            """);

        var areas = (await BallotServices.Geocodio(geocodio).GetOcdIdsForAddressAsync("Main St, DE 19801")).Where(LocalAreas.IsLocal).ToList();

        Assert.Equal(expected.Order(), areas.Order());
        Assert.Contains("fields=cd,stateleg,census&", Assert.Single(geocodio.Urls));
    }

    [Fact]
    public async Task WilmingtonManor_IsNotTheCity()
    {
        // A point in the city, but in a census place that isn't Wilmington: the city's races aren't given.
        var geocodio = StubHttpHandler.Returning("""
            {"results":[{"address_components":{"state":"DE"},"location":{"lat":39.742947,"lng":-75.54672},"accuracy_type":"rooftop",
            "fields":{"census":{"2024":{"place":{"fips":"1077840"} } } } }]}
            """);

        var areas = await BallotServices.Geocodio(geocodio).GetOcdIdsForAddressAsync("Main St, DE 19720");

        Assert.DoesNotContain(areas, a => a.StartsWith(Wilmington));
    }

    public void Dispose() => _database.Dispose();

    // --- The state's pages ---

    private const string Lists = """
        <h1>Ballot Qualified Candidates</h1><ul>
        <li><a href="/candidates/candidatelist/genl_fcddt_2098.html">11/04/2098 Statewide General</a></li>
        <li><a href="/candidates/candidatelist/genl_wcddt_2099.html">Declared Write-In Candidates</a></li>
        <li><a href='/candidates/candidatelist/genl_fcddt_2099.html'>11/03/2099 Statewide General</a></li>
        <li><a href="/candidates/candidatelist/pres_fcddt_2099.html">4/07/2099 Presidential Primary</a></li>
        <li><a href="/candidates/candidatelist/prim_fcddt_2099.html">9/8/2099 Statewide Primary</a></li>
        <li><a href="/candidates/candidatelist/sb_fcddt_2099.html">5/12/2099 School Board Elections</a></li></ul>
        """;

    private static string Candidate(string name) =>
        $"<span class='main-span' tabindex='0' role='button'>{name}<i class='fa-solid fa-chevron-down'></i></span> " +
        "<span class='sub-span' style='display: none'>Mailing Address: <br>1 Private Rd <br>Wilmington, DE, 19801 <br>Phone #1: (302) 555-0100</span>";

    private static readonly string General = $"""
        <table class='lighthouse-table'><caption>Filed Candidates Table</caption>
        <thead><tr><th>Office</th><th>County</th><th>Party</th><th>Candidate</th><th>Status</th><th>Filed</th></tr></thead><tbody>
        <tr><td data-label='Office'>U.S. Senator</td><td>Statewide</td><td>Democratic</td><td>{Candidate("Pat Federal")}</td><td>Qualified</td><td>6/12/2099</td></tr>
        <tr><td data-label='Office'>State Representative District 4</td><td>New Castle</td><td>Democratic</td><td>{Candidate("Pat State")}</td><td>Qualified</td><td>6/12/2099</td></tr>
        <tr><td data-label='Office'>New Castle County Council District 4</td><td>New Castle</td><td>Democratic</td><td>{Candidate("Alex Example")}</td><td>Qualified</td><td>6/12/2099</td></tr>
        <tr><td data-label='Office'>New Castle County Council District 4</td><td>New Castle</td><td>Ind Pty of DE</td><td>{Candidate("Sam &quot;Sammy&quot; Example")}</td><td>Qualified</td><td>6/12/2099</td></tr>
        <tr><td data-label='Office'>New Castle County Council District 4</td><td>New Castle</td><td>Republican</td><td>{Candidate("Gone Example")}</td><td>Withdrawn</td><td>6/12/2099</td></tr>
        <tr><td data-label='Office'>New Castle County Council District 5</td><td>New Castle</td><td>Republican</td><td>{Candidate("Elsewhere Example")}</td><td>Qualified</td><td>6/12/2099</td></tr>
        <tr><td data-label='Office'>New Castle County Sheriff</td><td>New Castle</td><td>Democratic</td><td>{Candidate("Chris Example")}</td><td>Qualified</td><td>6/12/2099</td></tr>
        <tr><td data-label='Office'>Kent County Sheriff</td><td>Kent</td><td>Republican</td><td>{Candidate("Kent Example")}</td><td>Qualified</td><td>6/12/2099</td></tr>
        <tr><td data-label="Office">City of Wilmington Mayor</td><td>New Castle</td><td>Democratic</td><td data-label="Candidate">Lee Example<br>
            Email #2: <a href="/cdn-cgi/l/email-protection">[email&#160;protected]</a><br>
          <td data-label="Status">Qualified</td><td data-label="Filed">11/23/2099</td></tr>
        <tr><td>City of Wilmington City Council District 4</td><td>New Castle</td><td>Republican</td><td>{Candidate("Jo Example")}</td><td>Qualified</td><td>6/12/2099</td></tr>
        <tr><td>City of Wilmington City Council District 5</td><td>New Castle</td><td>Republican</td><td>{Candidate("Other Example")}</td><td>Qualified</td><td>6/12/2099</td></tr>
        </tbody></table>
        """;

    /// <summary>The layout of 2024 and before: counties by letter, and the name in bold.</summary>
    private const string Primary = """
        <table class="table"><thead><tr><th>Office</th><th>County</th><th>Party</th><th>Name, Address, Phone</th><th>Status</th><th>Date Filed</th></tr></thead>
        <tbody><tr><td>New Castle County Council District 4</td><td>N</td><td>Democratic</td><td> <span tabindex="0" class="main-span" role="button">
        <strong>Kim Example</strong> <i class="fa-solid fa-chevron-down"></i> <br></span> <span class="sub-span" style="display: none;"> Residential Address: <br>1 Private Rd</span> </td>
        <td>Qualified</td><td>2/23/2099</td></tr>
        <tr><td>New Castle County Council District 4</td><td>N</td><td>Democratic</td><td><strong>Robin Example</strong><br>Phone #1: (302) 555-0101</td>
        <td>Qualified</td><td>2/23/2099</td></tr></tbody></table>
        """;

    private const string SchoolBoards = """
        <table class='lighthouse-table m-1' role='presentation'><caption>Table of Contents</caption>
        <tr><td><ul><li><a href='#cs'>Christina</a></li></ul></td></tr></table>
        <table class='lighthouse-table m-1'><caption>Christina School District<br><span>Up for Election: Nominating District C (1 Seat), Nominating District F* (1 Seat)</span></caption>
        <thead><tr><th scope='col'>Nominating District</th><th scope='col'>Term</th><th scope='col'>Candidate</th><th scope='col'>Status</th><th scope='col'>Date Filed</th></tr></thead><tbody>
        <tr><td data-label='Nominating District'>Nominating District C</td><td>Four-Year Term<br>Term expires June 30, 2103</td><td><strong>Ana Example</strong><br><span>Email: [email&#160;protected]</span></td><td>Qualified</td><td>12/4/2098</td></tr>
        <tr><td data-label='Nominating District'>Nominating District C</td><td>Four-Year Term<br>Term expires June 30, 2103</td><td><strong>Bo Example</strong></td><td>Withdrawn</td><td>12/5/2098</td></tr>
        <tr><td data-label='Nominating District'>Nominating District F</td><td>Two-Year Term<br>Term expires June 30, 2101</td><td><strong>Cy Example</strong></td><td>Qualified</td><td>1/4/2099</td></tr>
        <tr><td data-label='Nominating District'>Nominating District F</td><td>Two-Year Term<br>Term expires June 30, 2101</td><td><strong>Di Example</strong></td><td>Qualified</td><td>1/5/2099</td></tr>
        </tbody></table>
        <table class='lighthouse-table m-1'><caption>Capital School District<br><span>Up for Election: At-Large (2 Seats)</span></caption>
        <tbody><tr><td></td><td></td><td></td><td></td><td></td></tr>
        <tr><td>At-Large</td><td>Four-Year Term</td><td><strong>Ed Example</strong></td><td>Qualified</td><td>1/4/2099</td></tr>
        <tr><td>At-Large</td><td>Four-Year Term</td><td><strong>Fay Example</strong></td><td>Qualified</td><td>1/4/2099</td></tr></tbody></table>
        <table class='lighthouse-table m-1'><caption>Indian River School District<br><span>Up for Election: District 1 (2 seats)</span></caption>
        <tbody><tr><td>District 1</td><td>Four-Year Term</td><td><strong>Gus Example</strong></td><td>Qualified</td><td>1/4/2099</td></tr>
        <tr><td>District 1</td><td>Four-Year Term</td><td><strong>Hal Example</strong></td><td>Qualified</td><td>1/4/2099</td></tr>
        <tr><td>District 1</td><td>Four-Year Term</td><td><strong>Ida Example</strong></td><td>Qualified</td><td>1/4/2099</td></tr></tbody></table>
        """;

    private const string Referendums = """
        <h1>School Referenda</h1>
        <p><a href="/school/caesarrodney/referenda/2099/index.html">Caesar Rodney School District</a></p>
        <p><a href="/school/smyrna/referenda/2021/index.html">Smyrna*</a></p>
        """;

    private const string Referendum = """
        <h1>Caesar Rodney School District</h1><p>February 9, 2099</p><p>Polls open from 7 a.m. to 8 p.m.</p>
        <ul><li><a href="/school/caesarrodney/referenda/2099/CaesarRodney_20990209_sample_ballot.pdf">Sample Ballot</a></li></ul>
        """;

    /// <summary>Answers like the state's site.</summary>
    private static StubHttpHandler Site(string? general = null) => new(url =>
        (HttpStatusCode.OK, url switch
        {
            _ when url.EndsWith("/candidatelist/index.html") => Lists,
            _ when url.EndsWith("/genl_fcddt_2099.html") => general ?? General,
            _ when url.EndsWith("/prim_fcddt_2099.html") => Primary,
            _ when url.EndsWith("/sb_fcddt_2099.html") => SchoolBoards,
            _ when url.EndsWith("/school/referendum.html") => Referendums,
            _ when url.EndsWith("/caesarrodney/referenda/2099/index.html") => Referendum,
            _ => throw new InvalidOperationException($"Not expected: {url}")
        }));

    private async Task EnsureAsync(StubHttpHandler site, DateTime today, params string[] areas)
    {
        using var context = _database.CreateContext();
        await new LocalBallotService(context, [BallotServices.Delaware(site)]).EnsureBallotAsync(areas, today);
    }

    private async Task<List<Election>> StoredAsync()
    {
        using var context = _database.CreateContext();
        return await context.Elections.AsNoTracking().Include(e => e.Referendums).Include(e => e.Contests).ThenInclude(c => c.Candidates).ToListAsync();
    }
}
