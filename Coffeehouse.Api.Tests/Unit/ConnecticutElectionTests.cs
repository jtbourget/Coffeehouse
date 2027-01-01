using System.Net;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Tests.Unit;

/// <summary>The files are shortened copies of the state's.</summary>
public sealed class ConnecticutElectionTests : IDisposable
{
    private static readonly DateTime Today = new(2099, 1, 1);
    private const string Andover = "ct:town:01080";
    private const string NewHaven = "ct:town:52070";

    private readonly SqliteDatabase _database = new();

    [Theory]
    [InlineData("Andover", "First Selectman", Andover)]
    [InlineData("New Haven", "Mayor", NewHaven)]
    [InlineData(" new haven ", "Board of Education", NewHaven)]
    [InlineData("Killingly", "Council At Large", "ct:town:40500")]
    // Wards and districts aren't on any map.
    [InlineData("New Haven", "Board of Alder Ward 1", null)]
    [InlineData("Bridgeport", "Council Members District 130", null)]
    [InlineData("Stamford", "Representative Town Meeting 3rd District", null)]
    [InlineData("Groton", "Councilman Area 2", null)]
    [InlineData("Nowhere", "Mayor", null)]
    public void Races_AreMatchedToTheTownThatVotesOnThem(string town, string office, string? area) =>
        Assert.Equal(area, ConnecticutAreas.ForRace(town, office));

    [Fact]
    public async Task StoresOnlyTheVotersOwnRacesAndQuestions()
    {
        await EnsureAsync(Site(), Andover);

        var election = Assert.Single(await StoredAsync());
        Assert.Equal(("2099 Connecticut Municipal Election", new DateTime(2099, 11, 3)), (election.Name, election.ElectionDate));
        var contest = Assert.Single(election.Contests);
        Assert.Equal(("Andover, Board of Finance Full Term", Andover, BallotSources.Connecticut), (contest.OfficeName, contest.OcdId, contest.Source));
        // Someone on two parties' lines is listed once, and write-in candidates aren't on the ballot.
        Assert.Equal([("Alex Example", "Democratic / Republican"), ("Pat Example", "Petitioning")],
            contest.Candidates.Select(c => (c.Name, c.Party)).Order());

        var question = Assert.Single(election.Referendums);
        Assert.Equal(("Andover, Question 1", "Shall the Town of Andover appropriate $1,000,000 for roads?"), (question.Title, question.Description));
        Assert.Equal(ConnecticutElections.Site, question.SourceUrl);
    }

    [Fact]
    public async Task WardRaces_AreLeftOut()
    {
        await EnsureAsync(Site(), NewHaven);

        Assert.Equal(["New Haven, Mayor"], Assert.Single(await StoredAsync()).Contests.Select(c => c.OfficeName));
    }

    [Fact]
    public async Task StateOffices_AreOnlyForTheVotersDistrict()
    {
        await EnsureAsync(Site(kind: "SE"), NewHaven);

        var election = Assert.Single(await StoredAsync());
        Assert.Equal("2099 Connecticut General Election", election.Name);
        Assert.Equal(["New Haven, Mayor"], election.Contests.Select(c => c.OfficeName));
    }

    [Fact]
    public async Task StateOfficesAndQuestions_AreStoredOnceForTheVotersDistrict()
    {
        await EnsureAsync(Site(kind: "SE"), NewHaven, "ocd-division/country:us/state:ct", "ocd-division/country:us/state:ct/sldl:92");

        var election = Assert.Single(await StoredAsync());
        // The race is listed under both towns, but is one race with one candidate.
        var house = Assert.Single(election.Contests, c => c.OcdId == "ocd-division/country:us/state:ct/sldl:92");
        Assert.Equal("Connecticut House of Representatives, District 92", house.OfficeName);
        Assert.Equal("Jo Example", Assert.Single(house.Candidates).Name);
        var question = Assert.Single(election.Referendums, r => r.OcdId == "ocd-division/country:us/state:ct");
        Assert.Equal(("Connecticut, Question 2", "Shall the Constitution of the State be amended?"), (question.Title, question.Description));
    }

    [Theory]
    [InlineData("SW", "Governor and Lieutenant Governor", "Connecticut Governor and Lieutenant Governor", "ocd-division/country:us/state:ct")]
    [InlineData("S", "State Senator 13", "Connecticut State Senate, District 13", "ocd-division/country:us/state:ct/sldu:13")]
    [InlineData("A", "139th State Representative To Fill Vacancy", "Connecticut House of Representatives, District 139 (unexpired term)", "ocd-division/country:us/state:ct/sldl:139")]
    public void StateOffices_AreNamedAndPlaced(string type, string office, string name, string area) =>
        Assert.Equal((name, area), ConnecticutElections.StateRace(type, office));

    [Theory]
    [InlineData("C", "Representative in Congress 1")]
    [InlineData("PD", "Judge of Probate 01")]
    [InlineData("SM", "Mayor")]
    public void OtherOffices_AreNotStateRaces(string type, string office) => Assert.Null(ConnecticutElections.StateRace(type, office));

    [Fact]
    public async Task EachPartysPrimary_IsOneElection()
    {
        var site = new StubHttpHandler(url => (HttpStatusCode.OK, url switch
        {
            _ when url.EndsWith("/Elections.json") => """
                [{"ID":"7","Name":"09/08/2099 -- Republican Municipal Primary 2099","DefaultElection":"N"},
                 {"ID":"6","Name":"09/08/2099 -- Democratic Municipal Primary 2099","DefaultElection":"N"}]
                """,
            _ when url.Contains("/election/6/") => File(url, "Democratic Party"),
            _ => File(url, "Republican Party")
        }));

        await EnsureAsync(site, NewHaven);

        var election = Assert.Single(await StoredAsync());
        Assert.Equal(("2099 Connecticut Primary Election", new DateTime(2099, 9, 8)), (election.Name, election.ElectionDate));
        Assert.Equal(["New Haven, Mayor (Democratic primary)", "New Haven, Mayor (Republican primary)"], election.Contests.Select(c => c.OfficeName).Order());
        Assert.Equal("Democratic", election.Contests.Single(c => c.OfficeName.Contains("Democratic")).Candidates.First().Party);
    }

    [Fact]
    public async Task UnreadableFiles_KeepWhatIsStored()
    {
        await EnsureAsync(Site(), Andover);

        await EnsureAsync(StubHttpHandler.Returning("", HttpStatusCode.InternalServerError), Andover);
        await EnsureAsync(StubHttpHandler.Returning("<html>Down for maintenance</html>"), Andover);
        await EnsureAsync(new StubHttpHandler(url => url.EndsWith("/Elections.json") ? (HttpStatusCode.OK, Elections()) : (HttpStatusCode.NotFound, "")), Andover);

        Assert.Single(Assert.Single(await StoredAsync()).Contests);
    }

    [Fact]
    public async Task ElectionsThatAreOver_AreLeftOut()
    {
        var site = Site(date: "11/04/2098");

        await EnsureAsync(site, Andover);

        Assert.Empty(await StoredAsync());
        Assert.Single(site.Urls);
    }

    [Fact]
    public async Task Towns_AreFoundByCensusCode()
    {
        // New Haven's city hall, a public building.
        var geocodio = StubHttpHandler.Returning("""
            {"results":[{"address_components":{"state":"CT"},"location":{"lat":41.30695,"lng":-72.92514},"accuracy_type":"rooftop",
            "fields":{"census":{"2024":{"county_fips":"09170","county_subdivision":{"fips":"52070"} } } } }]}
            """);

        var areas = (await BallotServices.Geocodio(geocodio).GetOcdIdsForAddressAsync("165 Church St, New Haven, CT 06510")).Where(LocalAreas.IsLocal).ToList();

        Assert.Equal([NewHaven], areas);
        Assert.Contains("fields=cd,stateleg,census&", Assert.Single(geocodio.Urls));
    }

    public void Dispose() => _database.Dispose();

    private static string Elections(string date = "11/03/2099") =>
        $$"""[{"ID":"5","Name":"{{date}} -- November 2099 Municipal Election","DefaultElection":"Y"}]""";

    /// <summary>Answers like the state's site, with one election in Andover and New Haven.</summary>
    private static StubHttpHandler Site(string date = "11/03/2099", string kind = "ME") =>
        new(url => (HttpStatusCode.OK, url.EndsWith("/Elections.json") ? Elections(date) : File(url, "", kind)));

    private static string File(string url, string party, string kind = "ME") => url.Split('/')[^1] switch
    {
        "Version.json" => """{"Version":42}""",
        "Lookupdata.json" => $$$"""
            {"election":{"ID":"5","ET":"{{{(party == "" ? "G" : "P")}}}","EC":"{{{kind}}}","P":"{{{party}}}"},
             "townIds":{"1":"Andover","93":"New Haven"},
             "officeList":[{"10":{"ID":"10","NM":"Board of Finance                 Full Term","OT":"SM"}},{"11":{"ID":"11","NM":"Mayor","OT":"SM"}},
               {"12":{"ID":"12","NM":"Board of Alder Ward 1","OT":"SM"}},{"13":{"ID":"13","NM":"State Representative 92","OT":"A"}}],
             "partyIds":{"1":{"CD":"D","NM":"Democratic Party"},"6":{"CD":"R","NM":"Republican Party"},"15":{"CD":"PC","NM":"Petitioning Candidate"},
               "1026":{"CD":"WI","NM":"Write In"}},
             "candidateIds":{"100":{"NM":"Alex  Example","P":"1"},"101":{"NM":"Alex Example","P":"6"},"102":{"NM":"Pat Example","P":"15"},
               "103":{"NM":"Lee Example","P":"1026"},"104":{"NM":".","P":"1"},"105":{"NM":"Sam Example","P":"1"},"106":{"NM":"Kim Example","P":"6"},
               "107":{"NM":"Jo Example","P":"1"} } }
            """,
        "townVotes_Electiondata.json" => """
            {"1":{"10":[{"100":{"V":"-","TO":"-"}},{"101":{"V":"-","TO":"-"}},{"102":{"V":"-","TO":"-"}},{"103":{"V":"-","TO":"-"}},{"104":{"V":"-","TO":"-"}}],
                  "13":[{"107":{"V":"-","TO":"-"}}]},
             "93":{"11":[{"105":{"V":"-","TO":"-"}}],"12":[{"106":{"V":"-","TO":"-"}}],"13":[{"107":{"V":"-","TO":"-"}}]}}
            """,
        // The state's question is listed under every town.
        "ballotQuestion_Electiondata.json" => party != "" ? "{}" : """
            {"Andover":[{"QN":"1.  \"Shall the Town of Andover appropriate $1,000,000 for roads?\"","YES":"-","NO":"-"},
                        {"QN":"2.  \"Shall the Constitution of the State be amended?\"","YES":"-","NO":"-"}],
             "New Haven":[{"QN":"1.  \"Shall the Constitution of the State be amended?\"","YES":"-","NO":"-"}]}
            """,
        _ => throw new HttpRequestException("Not found")
    };

    private async Task EnsureAsync(StubHttpHandler site, params string[] areas)
    {
        using var context = _database.CreateContext();
        await new LocalBallotService(context, [BallotServices.Connecticut(site)]).EnsureBallotAsync(areas, Today);
    }

    private async Task<List<Election>> StoredAsync()
    {
        using var context = _database.CreateContext();
        return await context.Elections.AsNoTracking().Include(e => e.Referendums).Include(e => e.Contests).ThenInclude(c => c.Candidates).ToListAsync();
    }
}
