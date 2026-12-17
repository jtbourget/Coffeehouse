using System.Net;
using System.Text.Json;
using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

namespace Coffeehouse.Api.Tests.Unit;

public sealed class GoogleBallotServiceTests : IDisposable
{
    private const string Address = "742 Secret Ln, Chicago, IL 60602";
    private const string Illinois = "ocd-division/country:us/state:il";

    private static readonly string Soon = DateTime.Today.AddDays(20).ToString("yyyy-MM-dd");

    private const string StateSenate = """
        {"type":"General","office":"State Senator","district":{"name":"District 5","scope":"stateUpper","id":"ocd-division/country:us/state:il/sldu:5"},
         "candidates":[{"name":"Ann Jones","party":"Nonpartisan","candidateUrl":"ann.example.com"},{"name":"Bob Lee"}]}
        """;
    private const string Bonds = """
        {"type":"Referendum","referendumTitle":"State Park Bonds","referendumSubtitle":"Shall bonds be issued?",
         "referendumUrl":"https://parks.example.com/measure","district":{"name":"Illinois","scope":"statewide"}}
        """;

    private readonly SqliteDatabase _database = new();

    [Fact]
    public async Task StoresStateRacesAndReferendums_WithoutTheAddress()
    {
        var items = await EnsureAsync(Google(Elections(("9", "2099 Municipal Election", Illinois)), StateSenate, Bonds));

        using var context = _database.CreateContext();
        var election = Assert.Single(context.Elections.Include(e => e.Contests).ThenInclude(c => c.Candidates).Include(e => e.Referendums));
        var contest = Assert.Single(election.Contests);
        var referendum = Assert.Single(election.Referendums);

        Assert.Equal("Illinois: 2099 Municipal Election", election.Name);
        Assert.Equal("State Senator – District 5", contest.OfficeName);
        Assert.Equal(new[] { "Ann Jones", "Bob Lee" }, contest.Candidates.Select(c => c.Name));
        Assert.Equal("https://ann.example.com", contest.Candidates[0].CampaignWebsite);
        Assert.Equal("State Park Bonds", referendum.Title);
        Assert.Equal("Shall bonds be issued?", referendum.Description);
        Assert.Equal("https://parks.example.com/measure", referendum.SourceUrl);
        Assert.Equal(contest.Id, Assert.Single(items.ContestIds));
        Assert.Equal(referendum.Id, Assert.Single(items.ReferendumIds));
        Assert.DoesNotContain("Secret", JsonSerializer.Serialize(election));
    }

    [Theory]
    [InlineData("""{"name":"Chicago","scope":"citywide","id":"ocd-division/country:us/state:il/place:chicago"}""")]
    [InlineData("""{"name":"Cook","scope":"countywide","id":"ocd-division/country:us/state:il/county:cook"}""")]
    [InlineData("""{"name":"Ward 3","scope":"cityCouncil","id":"3"}""")]
    [InlineData("""{"name":"North Park","scope":"special","id":"7"}""")]
    [InlineData("null")]
    public async Task LocalRacesAndReferendums_AreNotTakenFromGoogle(string district)
    {
        var google = Google(Elections(("9", "Illinois Election", Illinois)),
            """{"type":"General","office":"Mayor","district":DISTRICT,"candidates":[{"name":"Ann Jones"}]}""".Replace("DISTRICT", district),
            """{"type":"Referendum","referendumTitle":"Local Bonds","district":DISTRICT}""".Replace("DISTRICT", district));

        var items = await EnsureAsync(google);

        using var context = _database.CreateContext();
        Assert.Empty(items.ContestIds);
        Assert.Empty(items.ReferendumIds);
        Assert.Empty(context.Elections);
    }

    [Fact]
    public async Task Refresh_KeepsIds_AndReflectsWithdrawals()
    {
        var elections = Elections(("9", "Illinois Election", Illinois));
        var before = await EnsureAsync(Google(elections, StateSenate));
        var after = await EnsureAsync(Google(elections, StateSenate.Replace(",{\"name\":\"Bob Lee\"}", "")));

        using var context = _database.CreateContext();
        Assert.Equal(before.ContestIds, after.ContestIds);
        Assert.Equal("Ann Jones", Assert.Single(context.Candidates).Name);
    }

    [Fact]
    public async Task OtherStates_TestElections_AndPastElections_AreNotRequested()
    {
        var google = Google("""
            {"elections":[
              {"id":"1","name":"Ohio Election","electionDay":"SOON","ocdDivisionId":"ocd-division/country:us/state:oh"},
              {"id":"2","name":"VIP Test Election","electionDay":"SOON","ocdDivisionId":"ocd-division/country:us","voterInfoStatus":"v2Test"},
              {"id":"3","name":"Illinois Election","electionDay":"2020-11-03","ocdDivisionId":"ocd-division/country:us/state:il"}]}
            """.Replace("SOON", Soon), StateSenate);

        Assert.Empty((await EnsureAsync(google)).ContestIds);
        Assert.DoesNotContain(google.Urls, url => url.Contains("voterinfo"));
    }

    [Fact]
    public async Task Answers_AreRemembered_ButFailuresAreRetried()
    {
        var cache = new MemoryCache(new MemoryCacheOptions());
        var failing = new StubHttpHandler(url => url.Contains("voterinfo")
            ? (HttpStatusCode.InternalServerError, "")
            : (HttpStatusCode.OK, Elections(("9", "Illinois Election", Illinois))));
        await EnsureAsync(failing, cache);
        await EnsureAsync(failing, cache);
        Assert.Equal(2, failing.Urls.Count(url => url.Contains("voterinfo")));

        var working = Google(Elections(("9", "Illinois Election", Illinois)), StateSenate);
        var first = await EnsureAsync(working, cache);
        Assert.Equal(first.ContestIds, (await EnsureAsync(working, cache)).ContestIds);
        Assert.Single(working.Urls, url => url.Contains("voterinfo"));
    }

    [Fact]
    public async Task PublishedFederalRace_ReplacesFecFilers_AndKeepsTheContest()
    {
        int senateId;
        using (var context = _database.CreateContext())
        {
            var senate = new Contest
            {
                OfficeName = FederalRaceService.SenateOffice("IL"),
                OcdId = Illinois,
                Candidates = { new Candidate { Name = "Ann Q. Jones", FecCandidateId = "S1" }, new Candidate { Name = "Never Qualified", FecCandidateId = "S2" } }
            };
            context.Elections.Add(new Election { Name = "Illinois General Election", ElectionDate = DateTime.Today.AddDays(20), Contests = { senate } });
            context.SaveChanges();
            senateId = senate.Id;
        }

        await EnsureAsync(Google(Elections(("9", "US General Election", "ocd-division/country:us")),
            """{"type":"General","office":"U.S. Senator","district":{"scope":"statewide","name":"Illinois"},"candidates":[{"name":"Ann Jones"}]}""",
            """{"type":"General","office":"City Council President","district":{"scope":"citywide","name":"Chicago","id":"x"},"candidates":[{"name":"Bob Lee"}]}"""));

        using var stored = _database.CreateContext();
        Assert.Single(stored.Elections);
        var contest = stored.Contests.Include(c => c.Candidates).Single(c => c.Id == senateId);
        Assert.Equal("S1", Assert.Single(contest.Candidates).FecCandidateId);
        Assert.Single(stored.Contests);
    }

    [Fact]
    public async Task PrimaryRaces_AreKeptSeparateByParty()
    {
        await EnsureAsync(Google(Elections(("9", "Illinois Primary", Illinois)),
            """{"type":"Primary","office":"Governor","primaryParty":"Democratic","district":{"scope":"statewide"},"candidates":[{"name":"Ann Jones"}]}""",
            """{"type":"Primary","office":"Governor","primaryParty":"Republican","district":{"scope":"statewide"},"candidates":[{"name":"Bob Lee"}]}"""));

        using var context = _database.CreateContext();
        Assert.Equal(new[] { "Governor (Democratic primary)", "Governor (Republican primary)" }, context.Contests.Select(c => c.OfficeName).Order());
    }

    [Fact]
    public async Task FederalPrimaries_UseTheSameNamesAsTheFecRaces()
    {
        await EnsureAsync(Google(Elections(("9", "Illinois Primary", Illinois)),
            """{"type":"Primary","office":"President of the United States","primaryParty":"Democratic Party","district":{"scope":"national"},"candidates":[{"name":"Ann Jones"}]}""",
            """{"type":"Primary","office":"President of the United States","primaryParty":"REP","district":{"scope":"national"},"candidates":[{"name":"Bob Lee"}]}""",
            """{"type":"Primary","office":"Governor","district":{"scope":"statewide"},"candidates":[{"name":"Cy Poe"}]}"""));

        using var context = _database.CreateContext();
        Assert.Equal(
            new[] { "Governor (primary)", "President of the United States (Democratic primary)", "President of the United States (Republican primary)" },
            context.Contests.Select(c => c.OfficeName).ToList().Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task StartupCleanup_KeepsPublishedElections_WhateverTheirName()
    {
        await EnsureAsync(Google(Elections(("9", "2027 Illinois Municipal Election", Illinois)), StateSenate.Replace("Bob Lee", "Thomas Baker"), Bonds));

        using (var context = _database.CreateContext())
        {
            SeedData.PurgeMockData(context);
            await VerifiedBallotSeeder.SeedAsync(context);
        }

        using var stored = _database.CreateContext();
        Assert.Contains(stored.Contests, c => c.OfficeName == "State Senator – District 5");
        Assert.Contains(stored.Candidates, c => c.Name == "Thomas Baker");
        Assert.Contains(stored.Referendums, r => r.Title == "State Park Bonds");
    }

    private async Task<BallotItems> EnsureAsync(StubHttpHandler google, IMemoryCache? cache = null)
    {
        using var context = _database.CreateContext();
        cache ??= new MemoryCache(new MemoryCacheOptions());
        return await new GoogleBallotService(context, BallotServices.Google(google, cache), cache).EnsureBallotAsync(Address, "IL");
    }

    private static StubHttpHandler Google(string elections, params string[] contests) => new(url =>
        (HttpStatusCode.OK, url.Contains("voterinfo") ? $$"""{"contests":[{{string.Join(',', contests)}}]}""" : elections));

    private static string Elections(params (string Id, string Name, string Division)[] elections) =>
        JsonSerializer.Serialize(new { elections = elections.Select(e => new { id = e.Id, name = e.Name, electionDay = Soon, ocdDivisionId = e.Division }) });

    public void Dispose() => _database.Dispose();
}
