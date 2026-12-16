using System.Net;
using Coffeehouse.Api.Services;

namespace Coffeehouse.Api.Tests.Unit;

public class FecCandidateServiceTests
{
    private const string Pocan = """
        {"results":[{"candidate_id":"H2WI02124","name":"POCAN, MARK","party":"DEM","incumbent_challenge":"I"}]}
        """;

    [Fact]
    public async Task HouseCandidates_AreMapped_AndCached()
    {
        var handler = StubHttpHandler.Returning(Pocan);
        var service = BallotServices.Fec(handler);

        var candidate = Assert.Single(await service.GetHouseCandidatesAsync("wi", "2", "2028"));
        await service.GetHouseCandidatesAsync("WI", "02", "2028");

        Assert.Equal("Mark Pocan", candidate.Name);
        Assert.Equal("Democratic", candidate.Party);
        Assert.True(candidate.IsIncumbent);
        Assert.Contains("P000607", candidate.PhotoUrl);
        Assert.NotEmpty(candidate.PhotoCredit);
        var url = Assert.Single(handler.Urls);
        Assert.Contains("state=WI&district=02", url);
    }

    [Fact]
    public async Task HouseCandidates_AreNeverTakenFromAnotherCycle_AndAnEmptyAnswerIsCached()
    {
        var handler = StubHttpHandler.Returning(StubHttpHandler.EmptyResults);
        var service = BallotServices.Fec(handler);

        Assert.Empty(await service.GetHouseCandidatesAsync("WI", "2", "2028"));
        Assert.Empty(await service.GetHouseCandidatesAsync("WI", "2", "2028"));

        Assert.Contains("election_year=2028", Assert.Single(handler.Urls));
    }

    [Fact]
    public async Task PresidentialCandidates_AreRequestedByFundsRaised_AndKeepThatOrder()
    {
        var handler = StubHttpHandler.Returning("""
            {"results":[{"candidate_id":"P2","name":"ZIMMER, ZOE","receipts":900.5},{"candidate_id":"P1","name":"ADAMS, AL","receipts":1}]}
            """);

        var candidates = await BallotServices.Fec(handler).GetPresidentialCandidatesAsync("2028");

        Assert.Equal(new[] { "Zoe Zimmer", "Al Adams" }, candidates.Select(c => c.Name));
        Assert.Contains("/candidates/totals/", Assert.Single(handler.Urls));
        Assert.Contains("sort=-receipts", handler.Urls[0]);
    }

    [Theory]
    [InlineData("I", "Incumbent candidate for U.S. Senate in the 2028 election, filed with the Federal Election Commission (FEC ID: S1). Party: Republican.")]
    [InlineData("O", "Candidate for U.S. Senate in the 2028 election, filed with the Federal Election Commission (FEC ID: S1). Party: Republican.")]
    public async Task Bio_OnlyClaimsWhatTheFilingSays(string status, string expected)
    {
        var handler = StubHttpHandler.Returning(
            $$"""{"results":[{"candidate_id":"S1","name":"DOE, JANE","party_full":"REPUBLICAN PARTY","incumbent_challenge":"{{status}}"}]}""");

        var candidate = Assert.Single(await BallotServices.Fec(handler).GetSenateCandidatesAsync("WI", "2028"));

        Assert.Equal(expected, candidate.Bio);
    }

    [Fact]
    public async Task ApiFailure_ReturnsEmpty_AndIsNotCached()
    {
        var handler = StubHttpHandler.Returning("{}", HttpStatusCode.TooManyRequests);
        var service = BallotServices.Fec(handler);

        Assert.Empty(await service.GetSenateCandidatesAsync("WI", "2028"));
        Assert.Empty(await service.GetSenateCandidatesAsync("WI", "2028"));
        Assert.Equal(2, handler.Urls.Count);
    }

    [Theory]
    [InlineData("BALDWIN, TAMMY", "Tammy Baldwin")]
    [InlineData("SMITH, JOHN A MR", "John A Smith")]
    [InlineData("JANE DOE", "Jane Doe")]
    [InlineData("JOHNSON, RON HAROLD MR.", "Ron Harold Johnson")]
    [InlineData("BRINK,, BRIDGET", "Bridget Brink")]
    [InlineData("BOOZMAN, SEN. JOHN", "John Boozman")]
    [InlineData("POPE SR, WAYNE ANTHONY", "Wayne Anthony Pope Sr")]
    [InlineData("BARLOW, WILLIAM EDWARD MR. III", "William Edward Barlow III")]
    [InlineData("CORDOVA, VINCENT DEAN MR. JR.", "Vincent Dean Cordova Jr")]
    [InlineData("BENNET, MICHAEL F.", "Michael F. Bennet")]
    [InlineData("O'BRIEN, MSIBA MCKAY", "Msiba McKay O'Brien")]
    [InlineData("VAN ORDEN, DERRICK", "Derrick Van Orden")]
    [InlineData("", "")]
    public void FormatCandidateName_ProducesNaturalOrder(string raw, string expected)
    {
        Assert.Equal(expected, FecCandidateService.FormatCandidateName(raw));
    }
}
