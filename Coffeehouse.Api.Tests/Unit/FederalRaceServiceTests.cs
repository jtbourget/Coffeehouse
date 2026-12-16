using System.Net;
using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Coffeehouse.Api.Tests.Unit;

public sealed class FederalRaceServiceTests : IDisposable
{
    private const string District = "ocd-division/country:us/state:wi/cd:2";
    private const string Baker = """{"candidate_id":"H1","name":"BAKER, THOMAS","party":"DEM"}""";
    private const string Jones = """{"candidate_id":"H2","name":"JONES, ANN","party":"REP"}""";

    private static readonly DateTime GeneralElection = new(2028, 11, 7);

    private readonly SqliteDatabase _database = new();

    [Fact]
    public async Task Refresh_KeepsIds_RemovesWithdrawnCandidates_ButNotPickedOnes()
    {
        await EnsureAsync(Baker, Jones);
        var before = House();
        var baker = before.Candidates.Single(c => c.FecCandidateId == "H1");

        await EnsureAsync(Jones);
        Assert.Equal("H2", Assert.Single(House().Candidates).FecCandidateId);

        await EnsureAsync(Baker, Jones);
        baker = House().Candidates.Single(c => c.FecCandidateId == "H1");
        using (var context = _database.CreateContext())
        {
            context.FavoriteCandidates.Add(new FavoriteCandidate { Username = "alice", ContestId = before.Id, CandidateId = baker.Id });
            context.SaveChanges();
        }

        await EnsureAsync(Jones);

        Assert.Equal(before.Id, House().Id);
        Assert.Contains(House().Candidates, c => c.Id == baker.Id);
        Assert.Equal(2, House().Candidates.Count);
    }

    [Fact]
    public async Task EmptyFecResponse_KeepsStoredCandidates()
    {
        await EnsureAsync(Baker);
        await EnsureAsync();

        Assert.Single(House().Candidates);
    }

    [Fact]
    public async Task SimultaneousRequests_StoreEachRaceOnce()
    {
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() => EnsureAsync(Baker))));

        using var context = _database.CreateContext();
        var general = Assert.Single(context.Elections.Include(e => e.Contests).ThenInclude(c => c.Candidates), e => e.ElectionDate == GeneralElection);
        Assert.Equal(3, general.Contests.Count);
        Assert.Single(general.Contests.SelectMany(c => c.Candidates));
        Assert.All(context.Elections.Select(e => e.ElectionDate).ToList().GroupBy(d => d), day => Assert.Single(day));
    }

    [Fact]
    public async Task UnrecognizedState_StoresNothing()
    {
        using var context = _database.CreateContext();
        await Service(context).EnsureRacesAsync("XX", null);

        Assert.Empty(context.Elections);
    }

    [Fact]
    public async Task PresidentialCandidates_AreNotAddedToUnrelatedPresidentOffices()
    {
        using var context = _database.CreateContext();
        context.Elections.Add(new Election
        {
            Name = "2028 Alabama Statewide Election",
            ElectionDate = new DateTime(2028, 11, 7),
            Contests = { new Contest { OfficeName = "ALABAMA PUBLIC SERVICE COMMISSION (PRESIDENT)", OcdId = "ocd-division/country:us/state:al" } }
        });
        context.SaveChanges();

        var handler = new StubHttpHandler(url => (HttpStatusCode.OK, url.Contains("office=P") ? Results(Jones) : Results()));
        await Service(context, handler).EnsureRacesAsync("AL", null);

        Assert.Equal("President of the United States", Assert.Single(context.Candidates.Include(c => c.Contest), c => c.Contest!.Election!.ElectionDate == GeneralElection).Contest!.OfficeName);
    }

    [Theory]
    [InlineData("WI", true)]
    [InlineData("MI", false)]
    [InlineData("WV", false)]
    public async Task SenateRace_IsOnlyAddedWhereASeatIsUp_AndElectionsAreNotDuplicated(string state, bool expected)
    {
        using var context = _database.CreateContext();
        var handler = StubHttpHandler.Returning(StubHttpHandler.EmptyResults);
        await Service(context, handler).EnsureRacesAsync(state, null);
        await Service(context, handler).EnsureRacesAsync(state, null);

        Assert.Single(context.Elections, e => e.ElectionDate == GeneralElection);
        Assert.Equal(context.Elections.Count(), context.Elections.Select(e => e.ElectionDate).Distinct().Count());
        Assert.Equal(expected, context.Contests.Any(c => c.OfficeName.StartsWith("U.S. Senator")));
        Assert.DoesNotContain(handler.Urls, url => url.Contains("office=S") && url.Contains("election_year=2026"));
    }

    [Theory]
    [InlineData("WY", "state:wy", "Representative in Congress (At-Large)", true)]
    [InlineData("DC", "district:dc", "Delegate to the U.S. House of Representatives", true)]
    [InlineData("PR", "territory:pr", "Resident Commissioner of Puerto Rico", false)]
    [InlineData("GU", "territory:gu", "Delegate to the U.S. House of Representatives", false)]
    public async Task AtLargeDistricts_GetTheirHouseCandidates(string state, string division, string office, bool votesForPresident)
    {
        using var context = _database.CreateContext();
        var handler = new StubHttpHandler(url =>
            (HttpStatusCode.OK, url.Contains("office=H") && url.Contains("district=00") ? Results(Jones) : Results()));
        for (var i = 0; i < 2; i++)
        {
            await Service(context, handler).EnsureRacesAsync(state, $"ocd-division/country:us/{division}/cd:at-large");
        }

        Assert.Single(context.Elections, e => e.ElectionDate == GeneralElection);
        Assert.Equal(context.Elections.Count(), context.Elections.Select(e => e.ElectionDate).Distinct().Count());
        Assert.Equal(office, Assert.Single(context.Candidates.Include(c => c.Contest), c => c.Contest!.Election!.ElectionDate == GeneralElection).Contest!.OfficeName);
        Assert.Equal(votesForPresident, context.Contests.Any(c => c.OfficeName == FederalRaceService.President));
    }

    [Fact]
    public async Task Primaries_ListEachPartysOwnCandidates()
    {
        await EnsureAsync(Baker, Jones);

        using var context = _database.CreateContext();
        var elections = context.Elections.Include(e => e.Contests).ThenInclude(c => c.Candidates).OrderBy(e => e.ElectionDate).ToList();
        Assert.Equal(new[] { "2028 Wisconsin Presidential Primary", "2028 Wisconsin State Primary", "2028 Wisconsin General Election" }, elections.Select(e => e.Name));
        Assert.Equal(new[] { new DateTime(2028, 4, 4), new DateTime(2028, 8, 8), GeneralElection }, elections.Select(e => e.ElectionDate));
        Assert.All(elections[0].Contests, c => Assert.StartsWith(FederalRaceService.President, c.OfficeName));
        Assert.Equal("Thomas Baker", Assert.Single(elections[1].Contests.Single(c => c.OfficeName == "Representative in Congress District 2 (Democratic primary)").Candidates).Name);
        Assert.Equal("Ann Jones", Assert.Single(elections[1].Contests.Single(c => c.OfficeName == "Representative in Congress District 2 (Republican primary)").Candidates).Name);
    }

    [Fact]
    public async Task PresidentialShortlist_IsAppliedToEachPartySeparately()
    {
        using var context = _database.CreateContext();
        var filers = Enumerable.Range(0, 40).Select(i =>
            $$"""{"candidate_id":"P{{i}}","name":"PERSON{{(char)('A' + i / 26)}}{{(char)('A' + i % 26)}}, SAM","party":"{{(i < 20 ? "DEM" : "REP")}}"}""").ToArray();
        var handler = new StubHttpHandler(url => (HttpStatusCode.OK, url.Contains("office=P") ? Results(filers) : Results()));
        await Service(context, handler).EnsureRacesAsync("WI", null);

        var races = context.Contests.Include(c => c.Candidates).Where(c => c.OfficeName.StartsWith(FederalRaceService.President)).ToList();
        Assert.Equal(3, races.Count);
        Assert.All(races, r => Assert.Equal(15, r.Candidates.Count));
    }

    [Fact]
    public async Task OpenPrimaries_ListAllPartiesTogether()
    {
        using var context = _database.CreateContext();
        var handler = new StubHttpHandler(url => (HttpStatusCode.OK, url.Contains("office=H") ? Results(Baker, Jones) : Results()));
        for (var i = 0; i < 2; i++) await Service(context, handler).EnsureRacesAsync("WA", "ocd-division/country:us/state:wa/cd:7");

        var primary = context.Elections.Include(e => e.Contests).ThenInclude(c => c.Candidates).Single(e => e.Name == "2028 Washington State Primary");
        Assert.Equal(2, Assert.Single(primary.Contests, c => c.OcdId.EndsWith("/cd:7")).Candidates.Count);
    }

    [Fact]
    public async Task PrimaryPicks_SurviveStartup_UnlessThePrimaryMoved()
    {
        await EnsureAsync(Baker);
        using (var context = _database.CreateContext())
        {
            context.Elections.Add(new Election
            {
                Name = "2028 Wisconsin State Primary", ElectionDate = new DateTime(2028, 8, 9), OcdId = "ocd-division/country:us/state:wi",
                Contests = { new Contest { OfficeName = "U.S. Senator (WI) (Democratic primary)", OcdId = "ocd-division/country:us/state:wi" } }
            });
            context.SaveChanges();
            SeedData.PurgeMockData(context);
            await VerifiedBallotSeeder.SeedAsync(context);
        }

        using var stored = _database.CreateContext();
        Assert.DoesNotContain(stored.Elections, e => e.ElectionDate == new DateTime(2028, 8, 9));
        Assert.Contains(stored.Contests, c => c.OfficeName == "Representative in Congress District 2 (Democratic primary)");
    }

    [Fact]
    public async Task Photos_AreStoredWithTheirCredit()
    {
        using var context = _database.CreateContext();
        var handler = new StubHttpHandler(url => (HttpStatusCode.OK, url.Contains("office=P")
            ? """{"results":[{"candidate_id":"P00013524","name":"JORGENSEN, JO DR.","party":"LIB"},{"candidate_id":"P99999999","name":"JORGENSEN, JO","party":"IND"}]}"""
            : Results()));
        await Service(context, handler).EnsureRacesAsync("WY", null);

        var candidate = context.Candidates.First(c => c.FecCandidateId == "P00013524");
        Assert.Equal("/photos/jo-jorgensen.jpg", candidate.PhotoUrl);
        Assert.Contains("Gage Skidmore", candidate.PhotoCredit);
        Assert.StartsWith("https://commons.wikimedia.org/", candidate.PhotoSourceUrl);
        Assert.Null(CandidatePhotos.Find("P99999999"));
    }

    [Fact]
    public async Task StartupCleanup_KeepsFecCandidates_WhoShareAMockName()
    {
        await EnsureAsync(Baker);

        using (var context = _database.CreateContext())
        {
            SeedData.PurgeMockData(context);
        }

        Assert.Equal("Thomas Baker", Assert.Single(House().Candidates).Name);
    }

    [Fact]
    public void StartupCleanup_RemovesFinishedElections_EvenWhenVotersPickedCandidates()
    {
        using var context = _database.CreateContext();
        foreach (var year in new[] { 2026, 2028 })
        {
            var candidate = new Candidate { Name = $"Candidate {year}" };
            var contest = new Contest { OfficeName = "Governor", Candidates = { candidate } };
            context.Elections.Add(new Election
            {
                Name = $"{year} Wisconsin General Election",
                ElectionDate = new DateTime(year, 11, 3),
                Contests = { contest }
            });
            context.SaveChanges();
            context.FavoriteCandidates.Add(new FavoriteCandidate { Username = "alice", ContestId = contest.Id, CandidateId = candidate.Id });
            context.SaveChanges();
        }

        SeedData.PurgeMockData(context);

        using var stored = _database.CreateContext();
        Assert.Equal("2028 Wisconsin General Election", Assert.Single(stored.Elections).Name);
        Assert.Equal("Candidate 2028", Assert.Single(stored.FavoriteCandidates.Include(f => f.Candidate)).Candidate!.Name);
    }

    private async Task EnsureAsync(params string[] houseCandidates)
    {
        using var context = _database.CreateContext();
        var handler = new StubHttpHandler(url =>
            (HttpStatusCode.OK, url.Contains("office=H") ? Results(houseCandidates) : Results()));
        await Service(context, handler).EnsureRacesAsync("WI", District);
    }

    private static string Results(params string[] candidates) => $$"""{"results":[{{string.Join(',', candidates)}}]}""";

    private static FederalRaceService Service(AppDbContext context, StubHttpHandler? handler = null) =>
        new(context, BallotServices.Fec(handler ?? StubHttpHandler.Returning(StubHttpHandler.EmptyResults)),
            NullLogger<FederalRaceService>.Instance);

    private Contest House()
    {
        using var context = _database.CreateContext();
        return context.Contests.Include(c => c.Candidates).Single(c => c.OcdId == District && c.Election!.ElectionDate == GeneralElection);
    }

    public void Dispose() => _database.Dispose();
}
