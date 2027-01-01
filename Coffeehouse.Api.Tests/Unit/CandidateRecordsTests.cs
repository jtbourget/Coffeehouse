using System.Net;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Coffeehouse.Api.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Coffeehouse.Api.Tests.Unit;

/// <summary>The FEC answers are shortened copies of real ones; the names are made up.</summary>
public sealed class CandidateRecordsTests
{
    private const string WisconsinSecond = "ocd-division/country:us/state:wi/cd:2";
    private const string Fairfax = "va:county:059";

    private readonly List<Election> _elections = new();

    private static StubHttpHandler Fec(HttpStatusCode status = HttpStatusCode.OK) => new(url => (status, url.Contains("/candidate/H8WI02123/")
        ? """{"results":[{"candidate_id":"H8WI02123","name":"DOE, JANE A. MRS.","office":"H","office_full":"House","state":"WI","district":"02"}]}"""
        : StubHttpHandler.EmptyResults));

    [Theory]
    [InlineData("Jane A. Doe", WisconsinSecond, true, "FEC record H8WI02123: DOE, JANE A. MRS., House WI-02.")]
    [InlineData("Jane Doe", WisconsinSecond, true, "FEC record H8WI02123")]
    [InlineData("John Doe", WisconsinSecond, false, "The name doesn't match")]
    [InlineData("Jane Doe", "ocd-division/country:us/state:wi/cd:3", false, "different race")]
    public async Task FecIds_AreCheckedWithTheFec(string name, string ocdId, bool matched, string summary)
    {
        var check = await Records(Fec()).CheckAsync(name, ocdId, " h8wi02123 ");

        Assert.Equal(matched, check.Matched);
        Assert.Contains(summary, check.Summary);
    }

    [Fact]
    public async Task UnknownFecIds_DontMatch()
    {
        var check = await Records(Fec()).CheckAsync("Jane Doe", WisconsinSecond, "H8WI09999");

        Assert.Equal((false, "The FEC has no candidate H8WI09999."), (check.Matched, check.Summary));
    }

    [Fact]
    public async Task WhenTheFecIsDown_TheReviewerIsTold()
    {
        var check = await Records(Fec(HttpStatusCode.ServiceUnavailable)).CheckAsync("Jane Doe", WisconsinSecond, "H8WI02123");

        Assert.Null(check.Matched);
        Assert.Contains("couldn't be reached", check.Summary);
    }

    [Theory]
    [InlineData("Pat  Example", Fairfax, true)]
    [InlineData("Pat Example", "va:county:041", false)]
    [InlineData("Sam Example", Fairfax, false)]
    public async Task OtherFilingIds_AreCheckedAgainstTheStoredBallots(string name, string ocdId, bool matched)
    {
        _elections.Add(new Election
        {
            Name = "2023 Virginia General Election",
            ElectionDate = new DateTime(2023, 11, 7),
            Contests = [new Contest { OfficeName = "Fairfax County, Sheriff", OcdId = Fairfax, Source = BallotSources.Virginia, Candidates = [new Candidate { Name = "Pat Example" }] }]
        });
        _elections.Add(new Election
        {
            Name = "2027 Virginia General Election",
            ElectionDate = new DateTime(2027, 11, 2),
            Contests = [new Contest { OfficeName = "Fairfax County, Sheriff", OcdId = Fairfax.ToUpperInvariant(), Source = BallotSources.Virginia, Candidates = [new Candidate { Name = "Pat Example" }] }]
        });
        var fec = Fec();

        var check = await Records(fec).CheckAsync(name, ocdId, "VA-2027-441");

        Assert.Equal(matched, check.Matched);
        if (matched) Assert.Contains("2027 Virginia General Election: Fairfax County, Sheriff", check.Summary);
        Assert.Empty(fec.Urls);
    }

    [Fact]
    public async Task BallotCandidates_AreFoundWithTheirRace()
    {
        const int id = 41;
        var contest = new Contest { OfficeName = "U.S. House", OcdId = WisconsinSecond, Candidates = [new Candidate { Id = id, Name = " Jane Doe ", FecCandidateId = "H8WI02123" }] };
        _elections.Add(new Election { Name = "2028 General", ElectionDate = new DateTime(2028, 11, 7), Contests = [contest] });

        var records = Records(Fec());

        Assert.Equal(new BallotCandidate("Jane Doe", WisconsinSecond, "U.S. House", "H8WI02123"), await records.FindBallotCandidateAsync(id));
        Assert.Null(await records.FindBallotCandidateAsync(id + 1));
    }

    private CandidateRecords Records(StubHttpHandler fec)
    {
        var elections = new Mock<IElectionRepository>();
        elections.Setup(r => r.GetAllAsync()).ReturnsAsync(() => _elections);
        return new(elections.Object, BallotServices.Fec(fec), NullLogger<CandidateRecords>.Instance);
    }
}
