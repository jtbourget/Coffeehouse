using System.Net;
using System.Text.Json;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Tests.Unit;

/// <summary>The listing's answers are shortened copies of the state's, with made-up candidates.</summary>
public sealed class WestVirginiaElectionTests : IDisposable
{
    private static readonly DateTime Today = new(2099, 1, 1);
    private const string Kanawha = "wv:county:kanawha";
    private const string McDowell = "wv:county:mcdowell";

    private readonly SqliteDatabase _database = new();

    [Theory]
    [InlineData("Kanawha County", Kanawha)]
    [InlineData("KANAWHA", Kanawha)]
    [InlineData("McDowell County", McDowell)]
    [InlineData("MCDOWELL", McDowell)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Counties_AreNamedTheSameFromTheListingAndFromGeocodio(string? county, string? area) =>
        Assert.Equal(area, WestVirginiaAreas.ForCounty(county));

    [Fact]
    public async Task StoresOnlyCountyRaces_ForTheVotersCounty()
    {
        var site = Site(
            Candidate("GENERAL", "U.S. SENATE", "REPUBLICAN", "PAT FEDERAL", "KANAWHA"),
            Candidate("GENERAL", "HOUSE OF DELEGATES - DISTRICT 52", "DEMOCRAT", "PAT STATE", "KANAWHA"),
            Candidate("GENERAL", "COUNTY EXECUTIVE COMMITTEE - MALE", "REPUBLICAN", "PAT PARTY", "KANAWHA"),
            Candidate("GENERAL", "MAYOR", "DEMOCRAT", "PAT CITY", "KANAWHA"),
            Candidate("GENERAL", "COUNTY COMMISSION", "REPUBLICAN", "ALEX EXAMPLE", "KANAWHA"),
            Candidate("GENERAL", "COUNTY COMMISSION", "DEMOCRAT", "SAM O'EXAMPLE", "KANAWHA"),
            Candidate("GENERAL", "COUNTY COMMISSION", "MOUNTAIN", "JO \"JOJO\" EXAMPLE III", "KANAWHA"),
            Candidate("GENERAL", "COUNTY COMMISSION", "REPUBLICAN", "ELSEWHERE EXAMPLE", "MCDOWELL"),
            Candidate("GENERAL", "CIRCUIT CLERK - UNEXPIRED", "REPUBLICAN", "LEE EXAMPLE", "KANAWHA"));

        await EnsureAsync(site, Kanawha);

        var election = Assert.Single(await StoredAsync());
        Assert.Equal(("2099 West Virginia General Election", new DateTime(2099, 11, 3)), (election.Name, election.ElectionDate));
        Assert.Equal(["Kanawha County Circuit Clerk (unexpired term)", "Kanawha County Commission"], election.Contests.Select(c => c.OfficeName).Order());
        Assert.Equal([("Alex Example", "Republican"), ("Jo \"Jojo\" Example III", "Mountain Party"), ("Sam O'Example", "Democratic")],
            election.Contests.Single(c => c.OfficeName == "Kanawha County Commission").Candidates.Select(c => (c.Name, c.Party)).Order());
        Assert.All(election.Contests, c => Assert.Equal((Kanawha, BallotSources.WestVirginia), (c.OcdId, c.Source)));
        // Only candidates on the ballot are asked for; write-in candidates are listed apart.
        Assert.All(site.Bodies, b => Assert.Contains("\"candidateType\":\"R\"", b));
    }

    [Fact]
    public async Task AtThePrimary_PartyRacesAreNamedByParty_AndNonpartisanRacesAreTheElection()
    {
        var site = Site(
            Candidate("PRIMARY", "COUNTY COMMISSION", "REPUBLICAN", "ALEX EXAMPLE", "KANAWHA"),
            Candidate("PRIMARY", "COUNTY COMMISSION", "REPUBLICAN", "LEE EXAMPLE", "KANAWHA"),
            Candidate("PRIMARY", "COUNTY COMMISSION", "DEMOCRAT", "SAM EXAMPLE", "KANAWHA"),
            Candidate("PRIMARY", "BOARD OF EDUCATION", "NON-PARTISAN", "CATHY EXAMPLE MD", "KANAWHA"),
            Candidate("PRIMARY", "BOARD OF EDUCATION", "NON-PARTISAN", "DANA EXAMPLE", "KANAWHA"),
            Candidate("PRIMARY", "MAGISTRATE - UNEXPIRED", "NON-PARTISAN", "ROBIN EXAMPLE", "KANAWHA", division: "13"),
            Candidate("PRIMARY", "CONSERVATION DISTRICT SUPERVISOR", "NON-PARTISAN", "KIM EXAMPLE", "KANAWHA"));

        await EnsureAsync(site, Kanawha);

        var election = Assert.Single(await StoredAsync());
        Assert.Equal(("2099 West Virginia Primary Election", new DateTime(2099, 5, 12)), (election.Name, election.ElectionDate));
        Assert.Equal(
        [
            "Kanawha County Board of Education", "Kanawha County Commission (Democratic primary)", "Kanawha County Commission (Republican primary)",
            "Kanawha County Conservation District Supervisor", "Kanawha County Magistrate, Division 13 (unexpired term)"
        ], election.Contests.Select(c => c.OfficeName).Order());
        Assert.Equal(["Cathy Example MD", "Dana Example"],
            election.Contests.Single(c => c.OfficeName == "Kanawha County Board of Education").Candidates.Select(c => c.Name).Order());
        Assert.All(election.Contests.Single(c => c.OfficeName.StartsWith("Kanawha County Board")).Candidates, c => Assert.Equal("Nonpartisan", c.Party));
    }

    [Theory]
    [InlineData("HOUSE OF DELEGATES - DISTRICT 52", "STATE RACE", "West Virginia House of Delegates, District 52", "ocd-division/country:us/state:wv/sldl:52", false)]
    [InlineData("STATE SENATE - UNEXPIRED - DISTRICT 17", "STATE RACE", "West Virginia State Senate, District 17 (unexpired term)", "ocd-division/country:us/state:wv/sldu:17", false)]
    [InlineData("GOVERNOR", "STATEWIDE", "West Virginia Governor", "ocd-division/country:us/state:wv", false)]
    [InlineData("JUSTICE OF SUPREME COURT OF APPEALS (UNEXPIRED TERM) - DIVISION 1", "STATEWIDE",
        "West Virginia Justice of the Supreme Court of Appeals, Division 1 (unexpired term)", "ocd-division/country:us/state:wv", true)]
    public void StateOffices_AreNamedAndPlaced(string office, string description, string name, string area, bool nonpartisan) =>
        Assert.Equal((name, area, nonpartisan), WestVirginiaElections.StateRace(office, description));

    [Theory]
    [InlineData("U.S. SENATE", "FEDERAL")]
    [InlineData("STATE EXECUTIVE COMMITTEE - MALE - DISTRICT 8", "STATE RACE")]
    [InlineData("CIRCUIT COURT JUDGE - UNEXPIRED - DISTRICT 13", "STATE RACE")]
    // Only an office the listing calls statewide is taken for one.
    [InlineData("TREASURER", "COUNTY")]
    public void OtherOffices_AreNotStateRaces(string office, string description) =>
        Assert.Null(WestVirginiaElections.StateRace(office, description));

    [Fact]
    public async Task StateRaces_AreStoredForTheVotersState_ByPartyAtThePrimary()
    {
        var site = Site(
            Candidate("PRIMARY", "HOUSE OF DELEGATES - DISTRICT 52", "REPUBLICAN", "PAT STATE", "", description: "STATE RACE"),
            Candidate("PRIMARY", "HOUSE OF DELEGATES - DISTRICT 53", "REPUBLICAN", "LEE ELSEWHERE", "", description: "STATE RACE"),
            Candidate("PRIMARY", "JUDGE OF THE INTERMEDIATE COURT OF APPEALS", "NON-PARTISAN", "ROBIN JUDGE", "", description: "STATEWIDE"),
            Candidate("PRIMARY", "U.S. SENATE", "REPUBLICAN", "PAT FEDERAL", "", description: "FEDERAL"));

        await EnsureAsync(site, Kanawha, "ocd-division/country:us/state:wv", "ocd-division/country:us/state:wv/sldl:52");

        Assert.Equal(
        [
            "West Virginia House of Delegates, District 52 (Republican primary)",
            "West Virginia Judge of the Intermediate Court of Appeals"
        ], Assert.Single(await StoredAsync()).Contests.Select(c => c.OfficeName).Order());
    }

    [Fact]
    public async Task ReadsEveryPageOfTheListing()
    {
        var site = Site(Enumerable.Range(1, 3).Select(i => Candidate("GENERAL", "BOARD OF EDUCATION", "NON-PARTISAN", $"PERSON {i}", "KANAWHA")).ToArray(), pageSize: 2);

        await EnsureAsync(site, Kanawha);

        Assert.Equal(3, Assert.Single(Assert.Single(await StoredAsync()).Contests).Candidates.Count);
        Assert.Equal(2, site.Bodies.Count);
    }

    [Fact]
    public async Task ElectionsThatAreOver_AreLeftOut()
    {
        await EnsureAsync(Site(Candidate("GENERAL", "COUNTY COMMISSION", "REPUBLICAN", "ALEX EXAMPLE", "KANAWHA", date: "11/04/2098")), Kanawha);

        Assert.Empty(await StoredAsync());
    }

    [Fact]
    public async Task AnUnreadableListing_KeepsWhatIsStored()
    {
        await EnsureAsync(Site(Candidate("GENERAL", "COUNTY COMMISSION", "REPUBLICAN", "ALEX EXAMPLE", "KANAWHA")), Kanawha);

        await EnsureAsync(new BodyRecordingHandler(_ => (HttpStatusCode.InternalServerError, "Exception occurred internally.")), Kanawha);
        await EnsureAsync(new BodyRecordingHandler(_ => (HttpStatusCode.OK, "<html>Down for maintenance</html>")), Kanawha);
        await EnsureAsync(new BodyRecordingHandler(_ => (HttpStatusCode.OK, """{"data":{}}""")), Kanawha);

        Assert.Single(Assert.Single(await StoredAsync()).Contests);
    }

    [Theory]
    [InlineData("rooftop", "Kanawha County", new[] { Kanawha })]
    [InlineData("range_interpolation", "McDowell County", new[] { McDowell })]
    // Only somewhere in the ZIP code or city, which can cross a county line.
    [InlineData("place", "Kanawha County", new string[0])]
    public async Task Addresses_AreMatchedByTheirCounty(string accuracy, string county, string[] expected)
    {
        var geocodio = StubHttpHandler.Returning($$"""
            {"results":[{"address_components":{"state":"WV","county":"{{county}}"},"location":{"lat":38.35,"lng":-81.63},"accuracy_type":"{{accuracy}}","fields":{} }]}
            """);

        var areas = (await BallotServices.Geocodio(geocodio).GetOcdIdsForAddressAsync("1 Main St, Charleston, WV 25301")).Where(LocalAreas.IsLocal);

        Assert.Equal(expected, areas);
        // The county comes with every address, so no extra lookup is asked for.
        Assert.Contains("fields=cd,stateleg&", Assert.Single(geocodio.Urls));
    }

    public void Dispose() => _database.Dispose();

    private static object Candidate(string type, string office, string party, string name, string county, string? date = null, string? division = null,
        string description = "COUNTY") => new
    {
        electionName = $"{date ?? (type == "PRIMARY" ? "05/12/2099" : "11/03/2099")} - {type} 2099",
        electionDate = date ?? (type == "PRIMARY" ? "05/12/2099" : "11/03/2099"),
        electionType = type,
        officeName = office,
        partyDescription = party,
        candidateBallotName = name,
        townName = county,
        divisionNumber = division,
        officeDescription = description,
        candidateEmail = "private@example.com",
        residentialAddress = new { city = "PRIVATE", countyDescription = county }
    };

    /// <summary>Answers like the state's listing, a page at a time.</summary>
    private static BodyRecordingHandler Site(params object[] candidates) => Site(candidates, 1000);

    private static BodyRecordingHandler Site(object[] candidates, int pageSize) => new(body =>
    {
        var request = JsonDocument.Parse(body).RootElement;
        var page = request.GetProperty("page").GetInt32();
        var pages = Math.Max(1, (candidates.Length + pageSize - 1) / pageSize);
        var answer = new
        {
            data = new { candidates = candidates.Skip(page * pageSize).Take(pageSize) },
            meta = new { last = page + 1 >= pages, totalPages = pages, totalElements = candidates.Length, number = page }
        };
        return (HttpStatusCode.OK, JsonSerializer.Serialize(answer));
    });

    private async Task EnsureAsync(BodyRecordingHandler site, params string[] areas)
    {
        using var context = _database.CreateContext();
        await new LocalBallotService(context, [BallotServices.WestVirginia(site)]).EnsureBallotAsync(areas, Today);
    }

    private async Task<List<Election>> StoredAsync()
    {
        using var context = _database.CreateContext();
        return await context.Elections.AsNoTracking().Include(e => e.Contests).ThenInclude(c => c.Candidates).ToListAsync();
    }

    /// <summary>Answers POST requests from their bodies, and records them.</summary>
    private sealed class BodyRecordingHandler(Func<string, (HttpStatusCode Status, string Body)> respond) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Bodies.Add(body);
            var (status, text) = respond(body);
            return new HttpResponseMessage(status) { Content = new StringContent(text, System.Text.Encoding.UTF8, "application/json") };
        }
    }
}
