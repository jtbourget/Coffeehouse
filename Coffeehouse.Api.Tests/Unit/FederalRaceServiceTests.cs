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
        Assert.Single(context.Elections);
        Assert.Equal(3, context.Contests.Count());
        Assert.Single(context.Candidates);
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

        Assert.Equal("President of the United States", Assert.Single(context.Candidates.Include(c => c.Contest)).Contest!.OfficeName);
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

        Assert.Single(context.Elections);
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

        Assert.Single(context.Elections);
        Assert.Equal(office, Assert.Single(context.Candidates.Include(c => c.Contest)).Contest!.OfficeName);
        Assert.Equal(votesForPresident, context.Contests.Any(c => c.OfficeName == FederalRaceService.President));
    }

    [Fact]
    public async Task Photos_AreStoredWithTheirCredit()
    {
        using var context = _database.CreateContext();
        var handler = new StubHttpHandler(url => (HttpStatusCode.OK, url.Contains("office=P")
            ? """{"results":[{"candidate_id":"P00013524","name":"JORGENSEN, JO DR.","party":"LIB"},{"candidate_id":"P99999999","name":"JORGENSEN, JO","party":"IND"}]}"""
            : Results()));
        await Service(context, handler).EnsureRacesAsync("WY", null);

        var candidate = context.Candidates.Single(c => c.FecCandidateId == "P00013524");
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
        return context.Contests.Include(c => c.Candidates).Single(c => c.OcdId == District);
    }

    public void Dispose() => _database.Dispose();
}
