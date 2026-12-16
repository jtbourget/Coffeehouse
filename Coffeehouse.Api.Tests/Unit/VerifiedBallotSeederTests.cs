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
        var contest = Assert.Single(stored.Contests.Include(c => c.Candidates), c => c.OcdId == Wisconsin);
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

    public void Dispose() => _database.Dispose();
}
