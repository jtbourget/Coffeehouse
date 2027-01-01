using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Coffeehouse.Api.Controllers;
using Coffeehouse.Api.Data;
using Coffeehouse.Api.Infrastructure;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Repositories;
using Coffeehouse.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Coffeehouse.Api.Tests.Unit;

public sealed class CivicControllerTests : IDisposable
{
    private const string Wisconsin = "ocd-division/country:us/state:wi";

    private readonly SqliteDatabase _database = new();
    private readonly AppDbContext _context;
    private readonly FederalRaceService _federalRaces;
    private readonly StubHttpHandler _geocodio = StubHttpHandler.Returning("""
        {"results":[{"address_components":{"state":"WI"},"fields":{
          "congressional_districts":[{"district_number":2,"ocd_id":"ocd-division/country:us/state:wi/cd:2"}]}}]}
        """);
    private readonly StubHttpHandler _fec = new(url => (HttpStatusCode.OK, url.Contains("office=H")
        ? """{"results":[{"candidate_id":"H2WI02124","name":"POCAN, MARK","party":"DEM"}]}"""
        : StubHttpHandler.EmptyResults));

    private readonly List<CandidateProfile> _profiles = new();

    private StubHttpHandler _wisconsin = StubHttpHandler.Returning("""{"Data":[],"Total":0}""");
    private StubHttpHandler _myVote = StubHttpHandler.Returning("""{"Data":{"address":null,"sampleBallot":null},"Success":true}""");

    public CivicControllerTests()
    {
        _context = _database.CreateContext();
        _federalRaces = new FederalRaceService(_context, BallotServices.Fec(_fec), NullLogger<FederalRaceService>.Instance);
    }

    [Theory]
    // The profile must be verified, and for this candidate: the same race, or the FEC ID it was verified with.
    [InlineData(true, "ocd-division/country:us/state:wi/cd:2", null, true)]
    [InlineData(true, "ocd-division/country:us/state:mn/cd:2", "H2WI02124", true)]
    [InlineData(false, "ocd-division/country:us/state:wi/cd:2", "H2WI02124", false)]
    [InlineData(true, "ocd-division/country:us/state:mn/cd:2", null, false)]
    [InlineData(true, "ocd-division/country:us", "H9MN05123", false)]
    public async Task OnlyTheCandidatesOwnVerifiedProfile_IsShownOnTheBallot(bool verified, string ocdId, string? filingId, bool shown)
    {
        AddAddress("alice", "2 E Main St", "Madison", "WI");
        _profiles.Add(new CandidateProfile
        {
            Id = 7, Name = "MARK  pocan", OcdId = ocdId, IsVerified = verified, VerificationFilingId = filingId,
            Bio = "Written by the profile's owner.", WebsiteUrl = "https://example.org"
        });

        var house = General(await GetElectionsAsync("alice")).Contests.Single(c => c.OcdId.EndsWith("/cd:2"));

        var candidate = Assert.Single(house.Candidates);
        Assert.Equal(shown, candidate.IsVerified);
        Assert.Equal(shown ? 7 : null, candidate.ProfileId);
        // The FEC already gives a short bio, which is kept.
        Assert.Equal(shown, candidate.CampaignWebsite == "https://example.org");
    }

    [Fact]
    public async Task AnotherUsersAddress_IsNeverUsed()
    {
        AddElection("Wisconsin General Election", 2028, Wisconsin);
        AddAddress("alice", "742 Secret Ln", "Madison", "WI");

        var forGuest = JsonSerializer.Serialize(await GetElectionsAsync());
        var forBob = JsonSerializer.Serialize(await GetElectionsAsync("bob"));

        Assert.All(new[] { forGuest, forBob }, json =>
        {
            Assert.Contains("Wisconsin General Election", json);
            Assert.DoesNotContain("Secret", json);
            Assert.DoesNotContain("Madison", json);
        });
        Assert.Empty(_geocodio.Urls);
    }

    [Fact]
    public async Task SignedInUser_GetsTheirOwnAddress_OverTheDeviceAddress()
    {
        AddElection("Wisconsin General Election", 2028, Wisconsin);
        AddAddress("alice", "2 E Main St", "Madison", "WI");

        var election = General(await GetElectionsAsync("Alice", deviceAddress: DeviceHeader("Columbus", "OH")));

        Assert.Equal("Wisconsin General Election", election.Name);
        Assert.Contains("Madison", election.VotingLocationName);
    }

    [Fact]
    public async Task Guests_GetTheBallotForTheirOwnDevice_AndNothingIsStored()
    {
        AddAddress(null, "742 Secret Ln", "Milwaukee", "WI"); // legacy shared guest address

        var election = General(await GetElectionsAsync(deviceAddress: DeviceHeader("Madison", "WI")));

        Assert.Equal("2028 Wisconsin General Election", election.Name);
        Assert.Contains("Madison", election.VotingLocationName);
        Assert.Equal("Milwaukee", Assert.Single(_context.UserAddresses).City);
        Assert.DoesNotContain("Milwaukee", JsonSerializer.Serialize(await GetElectionsAsync()));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("%7B%22city%22%3A%22Madison%22%7D")]
    public async Task InvalidDeviceAddress_IsIgnored(string header)
    {
        Assert.Empty(await GetElectionsAsync(deviceAddress: header));
        Assert.Empty(_geocodio.Urls);
    }

    [Fact]
    public async Task Ballot_ContainsOnlyTheVotersStateAndDistrict_WithFederalRaces()
    {
        AddElection("Wisconsin General Election", 2028, Wisconsin, "ocd-division/country:us/state:wi/cd:7");
        AddElection("Alabama General Election", 2028, "ocd-division/country:us/state:al");
        AddAddress("alice", "2 E Main St", "Madison", "WI");

        var election = General(await GetElectionsAsync("alice"));

        Assert.Equal(
            new[]
            {
                "ocd-division/country:us",
                Wisconsin, // seeded statewide race
                Wisconsin, // synthesized U.S. Senate race
                "ocd-division/country:us/state:wi/cd:2"
            },
            election.Contests.Select(c => c.OcdId).OrderBy(id => id, StringComparer.Ordinal));
        Assert.All(election.Contests, c => Assert.True(c.Id > 0));
    }

    [Fact]
    public async Task StateWithoutElections_GetsASynthesized2028Ballot()
    {
        AddElection("Alabama General Election", 2028, "ocd-division/country:us/state:al");
        AddAddress("alice", "2 E Main St", "Madison", "WI");

        var election = General(await GetElectionsAsync("alice"));

        Assert.Equal("2028 Wisconsin General Election", election.Name);
        Assert.True(election.Id > 0);
    }

    [Fact]
    public async Task FecCandidates_AreMergedWithVerifiedProfiles()
    {
        AddElection("Wisconsin General Election", 2028, Wisconsin);
        AddAddress("alice", "2 E Main St", "Madison", "WI");
        _profiles.Add(new CandidateProfile
        {
            Name = "Mark Pocan",
            OcdId = "ocd-division/country:us/state:wi/cd:2",
            IsVerified = true,
            WebsiteUrl = "https://campaign.example.com"
        });

        var election = General(await GetElectionsAsync("alice"));
        var house = Assert.Single(election.Contests, c => c.OcdId.EndsWith("/cd:2"));
        var candidate = Assert.Single(house.Candidates);

        Assert.Equal("Mark Pocan", candidate.Name);
        Assert.True(candidate.IsVerified);
        Assert.Equal("https://campaign.example.com", candidate.CampaignWebsite);
    }

    [Fact]
    public async Task FederalCandidates_KeepTheirIds_AndTheVotersAddressIsNotStored()
    {
        AddAddress("alice", "2 E Main St", "Madison", "WI");

        var first = General(await GetElectionsAsync("alice"));
        var second = General(await GetElectionsAsync("alice"));
        var house = Assert.Single(first.Contests, c => c.OcdId.EndsWith("/cd:2"));
        var houseAgain = Assert.Single(second.Contests, c => c.OcdId.EndsWith("/cd:2"));

        Assert.Contains("Madison", first.VotingLocationName);
        Assert.Equal((first.Id, house.Id, Assert.Single(house.Candidates).Id),
            (second.Id, houseAgain.Id, Assert.Single(houseAgain.Candidates).Id));

        using var stored = _database.CreateContext();
        Assert.All(stored.Elections, e => Assert.Equal(string.Empty, e.VotingLocationName));
        Assert.Equal(house.Candidates[0].Id, Assert.Single(stored.Candidates, c => c.ContestId == house.Id).Id);
    }

    [Fact]
    public async Task WisconsinVoters_GetTheirMyVoteBallot_AndNotOtherBallots()
    {
        _myVote = StubHttpHandler.Returning("""
            {"Data":{"address":{"addressStatus":{"optionSetname":"Valid"},"districtCombo":{"districtComboId":"96743edb-ddaf-e511-80ea-0050568c2fc0"}},
              "sampleBallot":{"electionDate":"2099-04-07T05:00:00Z","isPartisanPrimary":false,
                "contests":{"$values":[{"contestID":"1","contestDescription":"Village President"}]},
                "contestCandidates":{"$values":[{"contestID":"1","candidateName":"Pat Jones"}]},
                "referendums":{"$values":[]}}}}
            """);
        // Another address's ballot, stored on the same day.
        _context.Elections.Add(new Election
        {
            Name = "2099 Wisconsin Spring Election", ElectionDate = new DateTime(2099, 4, 7), OcdId = Wisconsin,
            Contests = [new Contest { OfficeName = "Town Chair", OcdId = "wi:ballot:00000000-0000-0000-0000-000000000001" }]
        });
        await _context.SaveChangesAsync();

        var elections = await GetElectionsAsync(deviceAddress: DeviceHeader("Madison", "WI"));

        var spring = Assert.Single(elections, e => e.ElectionDate == new DateTime(2099, 4, 7));
        var village = Assert.Single(spring.Contests, c => c.OcdId.StartsWith("wi:ballot:"));
        Assert.Equal("Village President", village.OfficeName);
        Assert.Equal("Pat Jones", Assert.Single(village.Candidates).Name);
    }

    [Fact]
    public async Task PastElections_AreOnlyReturnedOnRequest()
    {
        AddElection("Old Election", 2020, Wisconsin);

        Assert.Empty(await GetElectionsAsync());
        Assert.Single(await GetElectionsAsync(includePast: true));
    }

    private async Task<List<Election>> GetElectionsAsync(
        string? username = null, bool includePast = false, string? deviceAddress = null)
    {
        var httpContext = new DefaultHttpContext();
        if (deviceAddress != null) httpContext.Request.Headers[DeviceAddress.HeaderName] = deviceAddress;
        var identity = username == null
            ? new ClaimsIdentity()
            : new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, username) }, "Test");
        var controller = new CivicController(
            _context, BallotServices.Geocodio(_geocodio), _federalRaces,
            new LocalBallotService(_context, [BallotServices.Wisconsin(_wisconsin)], [BallotServices.WisconsinBallots(_myVote)]),
            Profiles(), NullLogger<CivicController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };
        httpContext.User = new ClaimsPrincipal(identity);

        var result = await controller.GetElections(includePast);
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        return Assert.IsAssignableFrom<IEnumerable<Election>>(ok.Value).ToList();
    }

    private ICandidateProfileRepository Profiles()
    {
        var repository = new Mock<ICandidateProfileRepository>();
        repository.Setup(r => r.GetAllProfilesAsync(It.IsAny<string?>())).ReturnsAsync(() => _profiles);
        return repository.Object;
    }

    /// <summary>Picks the general election; the state's primaries are listed alongside it.</summary>
    private static Election General(IEnumerable<Election> elections) =>
        Assert.Single(elections, e => e.ElectionDate == new DateTime(2028, 11, 7));

    private static string DeviceHeader(string city, string state) => Uri.EscapeDataString(
        JsonSerializer.Serialize(new { Street = "1 Capitol Sq", City = city, State = state, ZipCode = "00000" }));

    private void AddElection(string name, int year, params string[] ocdIds)
    {
        _context.Elections.Add(new Election
        {
            Name = name,
            ElectionDate = new DateTime(year, 11, 7),
            Contests = ocdIds.Select(id => new Contest { OfficeName = "Governor", OcdId = id }).ToList()
        });
        _context.SaveChanges();
    }

    private void AddAddress(string? username, string street, string city, string state)
    {
        _context.UserAddresses.Add(new UserAddress
        {
            Username = username, Street = street, City = city, State = state, ZipCode = "00000"
        });
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Dispose();
        _database.Dispose();
    }
}
