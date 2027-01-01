using System.Text.Json;
using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Tests.Unit;

public sealed class VerifiedBallotSeederTests : IDisposable
{
    private const string Wisconsin = "ocd-division/country:us/state:wi";

    private readonly SqliteDatabase _database = new();

    [Fact]
    public async Task Seeding_RemovesUnlistedEntries_KeepsFederalRaces_AndCanRunAgain()
    {
        int courtId;
        using (var context = _database.CreateContext())
        {
            var court = new Contest
            {
                OfficeName = "JUSTICE OF THE SUPREME COURT",
                OcdId = Wisconsin,
                Candidates = { new Candidate { Name = "Lyndsey Boon Brunette" }, new Candidate { Name = "Pedro A. Colón" } }
            };
            context.Elections.AddRange(
                new Election
                {
                    Name = "2027 Wisconsin Spring Election",
                    ElectionDate = new DateTime(2027, 4, 6),
                    Contests = { court, new Contest { OfficeName = "STATE SUPERINTENDENT OF PUBLIC INSTRUCTION", OcdId = Wisconsin } }
                },
                new Election
                {
                    Name = "2028 Alaska Statewide Election",
                    ElectionDate = new DateTime(2028, 11, 7),
                    Contests = { new Contest { OfficeName = FederalRaceService.SenateOffice("AK"), OcdId = "ocd-division/country:us/state:ak" } },
                    Referendums = { new Referendum { Title = "Alaska Supreme Court Judicial Retention", OcdId = "ocd-division/country:us/state:ak" } }
                });
            context.SaveChanges();
            context.FavoriteCandidates.Add(new FavoriteCandidate { Username = "alice", ContestId = court.Id, CandidateId = court.Candidates[0].Id });
            context.SaveChanges();
            courtId = court.Id;
        }

        for (var i = 0; i < 2; i++)
        {
            using var context = _database.CreateContext();
            await VerifiedBallotSeeder.SeedAsync(context);
        }

        using var stored = _database.CreateContext();
        var contest = Assert.Single(stored.Contests.Include(c => c.Candidates).Include(c => c.Election),
            c => c.OcdId == Wisconsin && c.Election!.ElectionDate == new DateTime(2027, 4, 6));
        Assert.Equal(courtId, contest.Id);
        Assert.Equal("Pedro A. Colón", Assert.Single(contest.Candidates).Name);
        Assert.Empty(stored.FavoriteCandidates);
        Assert.Contains(stored.Contests, c => c.OfficeName == "U.S. Senator (AK)");
        Assert.DoesNotContain(stored.Referendums, r => r.Title.Contains("Retention"));
        Assert.Single(stored.Referendums, r => r.Title.Contains("Act 38"));
    }

    [Fact]
    public void EveryEntry_HasASourceAndFitsTheDatabase()
    {
        using var stream = typeof(VerifiedBallotSeeder).Assembly.GetManifestResourceStream("VerifiedBallots.json")!;
        using var document = JsonDocument.Parse(stream);

        foreach (var election in document.RootElement.EnumerateArray())
        {
            Assert.Contains(election.GetProperty("state").GetString(), StateHelper.StateNameToCode.Values);
            var items = new[] { "contests", "referendums" }
                .Where(name => election.TryGetProperty(name, out _))
                .SelectMany(name => election.GetProperty(name).EnumerateArray())
                .ToList();
            Assert.NotEmpty(items);
            Assert.All(items, item =>
            {
                Assert.StartsWith("https://", item.GetProperty("sourceUrl").GetString());
                Assert.True(item.GetProperty("checkedOn").TryGetDateTime(out _));
                Assert.InRange((item.TryGetProperty("title", out var title) ? title : item.GetProperty("office")).GetString()!.Length, 1, 200);
            });
        }
    }

    [Fact]
    public async Task ElectionsLeftEmpty_AreRemovedOnTheFirstStart()
    {
        using (var context = _database.CreateContext())
        {
            context.Elections.Add(new Election
            {
                Name = "Wisconsin Special Election", ElectionDate = new DateTime(2027, 6, 1), OcdId = Wisconsin,
                Contests = { new Contest { OfficeName = "TREASURER", OcdId = Wisconsin } }
            });
            context.SaveChanges();
            await VerifiedBallotSeeder.SeedAsync(context);
        }

        using var stored = _database.CreateContext();
        Assert.DoesNotContain(stored.Elections, e => e.Name == "Wisconsin Special Election");
    }

    [Fact]
    public async Task StatePrimaries_SurviveTheMockDataCleanup_WithEachPartysCandidates()
    {
        using (var context = _database.CreateContext())
        {
            await VerifiedBallotSeeder.SeedAsync(context);
            SeedData.PurgeMockData(context);
        }

        using var stored = _database.CreateContext();
        var kentucky = stored.Elections.Include(e => e.Contests).ThenInclude(c => c.Candidates).Single(e => e.Name == "2027 Kentucky Primary Election");
        Assert.Contains(kentucky.Contests.Single(c => c.OfficeName == "GOVERNOR (DEMOCRATIC PRIMARY)").Candidates, c => c.Name == "Rocky Adkins");
        Assert.All(kentucky.Contests, c => Assert.All(c.Candidates, x => Assert.Contains(x.Party, c.OfficeName, StringComparison.OrdinalIgnoreCase)));
        Assert.Contains(stored.Elections, e => e.Name == "2027 Mississippi Primary Election");
        Assert.Contains(stored.Elections, e => e.Name == "2027 Wisconsin Spring Primary (where needed)");
        Assert.Contains(stored.Elections, e => e.Name == "2027 Minnesota U.S. Senate Special Primary");
    }

    [Fact]
    public void WhatGoogleStored_IsRemoved_WithItsPicks_AndElectionsOnlyGoogleListed()
    {
        using (var context = _database.CreateContext())
        {
            var fromGoogle = new Contest
            {
                OfficeName = "State Senator", OcdId = Wisconsin + "/sldu:26", Source = BallotSources.RetiredGoogle,
                Candidates = { new Candidate { Name = "Ann Example" } }
            };
            context.Elections.Add(new Election
            {
                Name = "Wisconsin Special Election", ElectionDate = new DateTime(2099, 6, 1), OcdId = Wisconsin, ExternalId = "9",
                Contests = { fromGoogle },
                Referendums = { new Referendum { Title = "State Bonds", OcdId = Wisconsin, Source = BallotSources.RetiredGoogle } }
            });
            context.Elections.Add(new Election
            {
                Name = "2099 Wisconsin General Election", ElectionDate = new DateTime(2099, 11, 3), OcdId = Wisconsin, ExternalId = "10",
                Contests =
                {
                    new Contest { OfficeName = "Governor", OcdId = Wisconsin, Source = BallotSources.RetiredGoogle },
                    new Contest { OfficeName = "School Board", OcdId = "wi:school:3619", Source = BallotSources.Wisconsin }
                }
            });
            context.SaveChanges();
            context.FavoriteCandidates.Add(new FavoriteCandidate { Username = "voter", ContestId = fromGoogle.Id, CandidateId = fromGoogle.Candidates[0].Id });
            context.SaveChanges();

            SeedData.RemoveRetiredGoogleItems(context);
            // Once they are gone, later starts change nothing.
            SeedData.RemoveRetiredGoogleItems(context);
        }

        using var stored = _database.CreateContext();
        Assert.DoesNotContain(stored.Contests, c => c.Source == BallotSources.RetiredGoogle);
        Assert.Empty(stored.Referendums);
        Assert.Empty(stored.FavoriteCandidates);
        Assert.Equal("School Board", Assert.Single(stored.Elections.Include(e => e.Contests)).Contests.Single().OfficeName);
    }

    public void Dispose() => _database.Dispose();
}
