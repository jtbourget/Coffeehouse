using System.Net;
using System.Text;
using System.Text.Json;
using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Tests.Unit;

/// <summary>The answers follow the fields MyVote Wisconsin's ballot page shows.</summary>
public sealed class WisconsinBallotsTests : IDisposable
{
    private static readonly DateTime Today = new(2099, 1, 5);
    private const string Combo = "96743edb-ddaf-e511-80ea-0050568c2fc0";
    private const string Ballot = "wi:ballot:" + Combo;
    private const string State = "ocd-division/country:us/state:wi";
    private const string Senate = State + "/sldu:4";
    private const string Assembly = State + "/sldl:10";

    private static readonly UserAddress Voter = new() { Street = "200 E Wells St Apt 4", City = "Milwaukee", State = "WI", ZipCode = "53202" };

    private const string SpringBallot = """
        {"$id":"20","electionDate":"2099-04-07T05:00:00Z","description":"2099 Spring Election","wardName":"City Of Milwaukee - Ward 141","isPartisanPrimary":false,
         "party":{"$id":"21","$values":[]},
         "contests":{"$id":"22","$values":[
           {"$id":"23","contestID":"c1","contestDescription":"Justice of the Supreme Court","party":"","ballotInstructions":"Vote for 1"},
           {"$id":"24","contestID":"c2","contestDescription":"Representative In Congress District 4","party":""},
           {"$id":"25","contestID":"c3","contestDescription":"State Senator District 4","party":""},
           {"$id":"26","contestID":"c4","contestDescription":"Representative to the Assembly District 10","party":""},
           {"$id":"27","contestID":"c5","contestDescription":"Milwaukee County Executive","party":""},
           {"$id":"28","contestID":"c6","contestDescription":"Alderperson District 4","party":""}]},
         "contestCandidates":{"$id":"30","$values":[
           {"$id":"31","contestID":"c1","candidateID":"a","candidateName":"Pat Jones","party":""},
           {"$id":"32","contestID":"c1","candidateID":"b","candidateName":"Lee Smith","party":""},
           {"$id":"33","contestID":"c2","candidateID":"c","candidateName":"Sam Reed","party":"Democratic"},
           {"$id":"34","contestID":"c3","candidateID":"d","candidateName":"Kim Park","party":"Republican"},
           {"$id":"35","contestID":"c4","candidateID":"e","candidateName":"Ana Cruz","party":"Democratic"},
           {"$id":"36","contestID":"c5","candidateID":"f","candidateName":"Jo Fox","party":""},
           {"$id":"37","contestID":"c6","candidateID":"g","candidateName":"Max  Gray ","party":""},
           {"$id":"38","contestID":"c6","candidateID":"","candidateName":"Write-in","isWriteIn":true}]},
         "referendums":{"$id":"40","$values":[
           {"$id":"41","contestID":"r1","contestDescription":"Constitutional Amendment Question 1","issueText":"Shall section 1 be amended?"},
           {"$id":"42","contestID":"r2","contestDescription":"City of Milwaukee Referendum","issueText":"Shall the city adopt a charter ordinance?"},
           {"$id":"43","contestID":"r3","contestDescription":"Milwaukee Public School District Referendum","issueText":"Shall the district exceed its revenue limit?"}]}}
        """;

    private const string PrimaryBallot = """
        {"electionDate":"2099-08-11T05:00:00Z","description":"2099 Partisan Primary","isPartisanPrimary":true,
         "party":{"$values":[{"partyName":"Democratic"},{"partyName":"Republican"}]},
         "contests":{"$values":[
           {"contestID":"g1","contestDescription":"Governor","party":"Democratic"},
           {"contestID":"g2","contestDescription":"Governor","party":"Republican"},
           {"contestID":"s1","contestDescription":"State Senator District 4","party":"Republican"}]},
         "contestCandidates":{"$values":[
           {"contestID":"g1","candidateName":"Ann Lee","party":"Democratic"},
           {"contestID":"g2","candidateName":"Bob Day","party":"Republican"},
           {"contestID":"s1","candidateName":"Kim Park","party":"Republican"}]},
         "referendums":{"$values":[]}}
        """;

    private readonly SqliteDatabase _database = new();

    [Fact]
    public async Task Ballot_IsStoredForEveryoneWithTheSameDistricts()
    {
        var site = MyVote(SpringBallot);

        var added = await EnsureAsync(site, State, Senate, Assembly);

        Assert.Equal(new[] { Ballot }, added);
        var election = Assert.Single(await StoredAsync());
        Assert.Equal("2099 Wisconsin Spring Election", election.Name);
        Assert.Equal(new DateTime(2099, 4, 7), election.ElectionDate);
        Assert.Equal(new[]
        {
            ("Alderperson District 4", Ballot),
            ("Milwaukee County Executive", Ballot),
            ("Wisconsin State Assembly, District 10", Assembly),
            ("Wisconsin State Senate, District 4", Senate),
            ("Wisconsin Supreme Court Justice", State)
        }, election.Contests.Select(c => (c.OfficeName, c.OcdId)).Order());
        Assert.All(election.Contests, c => Assert.Equal(BallotSources.WisconsinMyVote, c.Source));
        Assert.Equal(new[] { "Lee Smith", "Pat Jones" },
            election.Contests.Single(c => c.OfficeName == "Wisconsin Supreme Court Justice").Candidates.Select(c => c.Name).Order());
        // Write-in lines aren't candidates.
        var alder = Assert.Single(election.Contests.Single(c => c.OfficeName == "Alderperson District 4").Candidates);
        Assert.Equal("Max Gray", alder.Name);
        Assert.Equal("Republican", election.Contests.Single(c => c.OcdId == Senate).Candidates.Single().Party);
    }

    [Fact]
    public async Task Referendums_GoToTheStateOrTheBallot_AndSchoolOnesAreLeftToDpi()
    {
        await EnsureAsync(MyVote(SpringBallot), State);

        var referendums = Assert.Single(await StoredAsync()).Referendums.OrderBy(r => r.Title).ToList();
        Assert.Equal(new[]
        {
            ("City of Milwaukee Referendum", Ballot),
            ("Wisconsin, Constitutional Amendment Question 1", State)
        }, referendums.Select(r => (r.Title, r.OcdId)));
        Assert.Equal("Shall section 1 be amended?", referendums[1].Description);
        Assert.Equal(WisconsinBallots.BallotPage, referendums[1].SourceUrl);
    }

    [Fact]
    public async Task PartisanPrimary_SplitsRacesByParty()
    {
        await EnsureAsync(MyVote(PrimaryBallot), State, Senate);

        var election = Assert.Single(await StoredAsync());
        Assert.Equal("2099 Wisconsin Partisan Primary", election.Name);
        Assert.Equal(new[]
        {
            "Wisconsin Governor (Democratic primary)",
            "Wisconsin Governor (Republican primary)",
            "Wisconsin State Senate, District 4 (Republican primary)"
        }, election.Contests.Select(c => c.OfficeName).Order());
    }

    [Fact]
    public async Task CorrectedBallots_ReplaceWhatWasStored()
    {
        await EnsureAsync(MyVote(SpringBallot), State);

        await EnsureAsync(MyVote(SpringBallot.Replace("\"Milwaukee County Executive\"", "\"Milwaukee County Sheriff\"")), State);

        Assert.Contains("Milwaukee County Sheriff", Assert.Single(await StoredAsync()).Contests.Select(c => c.OfficeName));
        Assert.DoesNotContain("Milwaukee County Executive", Assert.Single(await StoredAsync()).Contests.Select(c => c.OfficeName));
    }

    [Fact]
    public async Task BallotNotPostedYet_StillGivesTheArea()
    {
        await EnsureAsync(MyVote(SpringBallot), State);

        var added = await EnsureAsync(MyVote(null), State);

        // What was stored stays until the state posts the ballot again.
        Assert.Equal(new[] { Ballot }, added);
        Assert.Equal(3, Assert.Single(await StoredAsync()).Contests.Count);
    }

    [Theory]
    [InlineData("""{"Data":{"address":null,"pollingPlace":null,"sampleBallot":null},"Success":true}""", HttpStatusCode.OK)]
    [InlineData("""{"Data":{"address":{"addressStatus":{"optionSetname":"Invalid"}}}}""", HttpStatusCode.OK)]
    [InlineData("not json", HttpStatusCode.OK)]
    [InlineData("{}", HttpStatusCode.InternalServerError)]
    public async Task UnknownAddressesOrFailures_KeepWhatIsStored(string body, HttpStatusCode status)
    {
        await EnsureAsync(MyVote(SpringBallot), State);

        var added = await EnsureAsync(new RecordingHandler(body, status), State);

        Assert.Empty(added);
        Assert.Equal(3, Assert.Single(await StoredAsync()).Contests.Count);
    }

    [Fact]
    public async Task PastElections_AreLeftOut()
    {
        using var context = _database.CreateContext();
        var added = await new LocalBallotService(context, [], [BallotServices.WisconsinBallots(MyVote(SpringBallot))])
            .EnsureBallotAsync([State], new DateTime(2099, 4, 8), Voter);

        Assert.Equal(new[] { Ballot }, added);
        Assert.Empty(await StoredAsync());
    }

    [Fact]
    public async Task Request_SendsTheAddressAsMyVoteAsksForIt()
    {
        var site = MyVote(SpringBallot);

        await EnsureAsync(site, State);

        var request = JsonDocument.Parse(Assert.Single(site.Bodies)).RootElement;
        Assert.Equal("200 E Wells St", request.GetProperty("addressLine").GetString());
        Assert.Equal("4", request.GetProperty("unit").GetString());
        Assert.Equal("Milwaukee", request.GetProperty("city").GetString());
        Assert.Equal("53202", request.GetProperty("zip").GetString());
        Assert.Equal(3, request.GetProperty("AppModule").GetInt32());
    }

    [Fact]
    public async Task SameAddress_IsLookedUpOnce()
    {
        var site = MyVote(SpringBallot);
        var source = BallotServices.WisconsinBallots(site, new MemoryCache(new MemoryCacheOptions()));

        await source.GetForAddressAsync(Voter, Today);
        await source.GetForAddressAsync(Voter, Today);

        Assert.Single(site.Bodies);
    }

    [Fact]
    public async Task VotersInOtherStates_CauseNoRequests()
    {
        var site = MyVote(SpringBallot);

        var added = await EnsureAsync(site, "ocd-division/country:us", "ocd-division/country:us/state:mn");

        Assert.Empty(added);
        Assert.Empty(site.Bodies);
    }

    [Fact]
    public async Task StoredBallots_SurviveStartup()
    {
        await EnsureAsync(MyVote(SpringBallot), State);

        using (var context = _database.CreateContext()) await VerifiedBallotSeeder.SeedAsync(context);

        var election = (await StoredAsync()).Single(e => e.ElectionDate == new DateTime(2099, 4, 7));
        Assert.Equal(3, election.Contests.Count);
        Assert.Equal(2, election.Referendums.Count);
    }

    [Theory]
    [InlineData("200 E Wells St", "200 E Wells St", null)]
    [InlineData("200 E Wells St Apt 4", "200 E Wells St", "4")]
    [InlineData("200 E Wells St, Unit 2B", "200 E Wells St", "2B")]
    [InlineData("200 E Wells St #310", "200 E Wells St", "310")]
    [InlineData("12 Suite Rd", "12 Suite Rd", null)]
    public void Units_AreSentApart(string street, string expectedStreet, string? expectedUnit)
    {
        Assert.Equal((expectedStreet, expectedUnit), WisconsinBallots.SplitUnit(street));
    }

    [Theory]
    [InlineData("President and Vice President")]
    [InlineData("United States Senator")]
    [InlineData("Representative In Congress District 2")]
    public void FederalRaces_AreLeftToTheFec(string contest)
    {
        Assert.Null(WisconsinBallots.Race(contest, Ballot));
    }

    public void Dispose() => _database.Dispose();

    /// <summary>MyVote's answer for the test address, with the given sample ballot.</summary>
    private static RecordingHandler MyVote(string? sampleBallot) => new($$$"""
        {"Data":{"$id":"1",
          "address":{"$id":"2","addressStatus":{"$id":"3","optionSetname":"Valid","optionSetValue":757580000},"city":"MILWAUKEE",
            "districtCombo":{"$id":"10","districtComboId":"{{{Combo}}}"}},
          "pollingPlace":null,"clerk":null,
          "sampleBallot":{{{sampleBallot ?? "null"}}}},
         "Success":true,"ErrorMessage":null}
        """);

    private async Task<List<string>> EnsureAsync(HttpMessageHandler site, params string[] areas)
    {
        using var context = _database.CreateContext();
        return await new LocalBallotService(context, [], [BallotServices.WisconsinBallots(site)]).EnsureBallotAsync(areas, Today, Voter);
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

    /// <summary>Answers every request the same way and keeps what was sent.</summary>
    private sealed class RecordingHandler(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var sent = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (Bodies) Bodies.Add(sent);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
