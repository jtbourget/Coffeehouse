using System.Net;
using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Tests.Unit;

/// <summary>The rows are shortened copies of the state's report.</summary>
public sealed class WisconsinSchoolReferendumsTests : IDisposable
{
    private static readonly DateTime Today = new(2099, 1, 5);
    private const string Arrowhead = "wi:school:2450";

    private const string Bonds = """
        {"AgencyCode":"2450","AgencyName":"Arrowhead UHS School District (2450)","ReferendumId":4429,"VoteDate":"2099-02-17T00:00:00","ReferendumTypeCode":"ID","Amount":79000000.0,"BriefDescription":"Bonds","FullDescription":"Shall the District\r\nbe authorized to issue bonds?","ReferendumStatusCode":"BV"}
        """;
    private static readonly string Manitowoc = Bonds.Replace("2450", "3290").Replace("Arrowhead UHS", "Manitowoc").Replace("4429", "4431")
        .Replace("2099-02-17", "2099-04-07").Replace("\"ID\"", "\"NR\"");

    private readonly SqliteDatabase _database = new();

    [Fact]
    public async Task StoresOnlyTheVotersOwnDistrict()
    {
        await EnsureAsync(Report(Bonds, Manitowoc), Arrowhead);

        var election = Assert.Single(await StoredAsync());
        Assert.Equal("2099 Wisconsin Spring Primary", election.Name);
        var referendum = Assert.Single(election.Referendums);
        Assert.Equal("Arrowhead UHS School District: Borrow $79,000,000", referendum.Title);
        Assert.Equal("Shall the District be authorized to issue bonds?", referendum.Description);
        Assert.Equal(Arrowhead, referendum.OcdId);
    }

    [Fact]
    public async Task SeveralSimilarQuestions_AreAllKept()
    {
        await EnsureAsync(Report(Bonds, Bonds.Replace("4429", "4430")), Arrowhead);

        Assert.Equal(new[] { "Arrowhead UHS School District: Borrow $79,000,000", "Arrowhead UHS School District: Borrow $79,000,000 (2)" },
            Assert.Single(await StoredAsync()).Referendums.Select(r => r.Title).Order());
    }

    [Fact]
    public async Task CancelledReferendums_AreRemoved()
    {
        await EnsureAsync(Report(Bonds), Arrowhead);

        await EnsureAsync(Report(Bonds.Replace("\"BV\"", "\"EC\"")), Arrowhead);

        Assert.Empty(Assert.Single(await StoredAsync()).Referendums);
    }

    [Theory]
    [InlineData("{}", HttpStatusCode.InternalServerError)]
    [InlineData("not json", HttpStatusCode.OK)]
    [InlineData("""{"Data":[],"Total":3}""", HttpStatusCode.OK)]
    public async Task FailedOrIncompleteReports_KeepWhatIsStored(string body, HttpStatusCode status)
    {
        await EnsureAsync(Report(Bonds), Arrowhead);

        await EnsureAsync(StubHttpHandler.Returning(body, status), Arrowhead);

        Assert.Single(Assert.Single(await StoredAsync()).Referendums);
    }

    [Fact]
    public async Task VotersInOtherStates_CauseNoRequests()
    {
        var report = Report(Bonds);

        await EnsureAsync(report, "mn:school:012450");

        Assert.Empty(report.Urls);
    }

    [Fact]
    public async Task StoredReferendums_SurviveStartup()
    {
        await EnsureAsync(Report(Bonds), Arrowhead);

        using (var context = _database.CreateContext()) await VerifiedBallotSeeder.SeedAsync(context);

        Assert.Single((await StoredAsync()).Single(e => e.ElectionDate == new DateTime(2099, 2, 17)).Referendums);
    }

    [Fact]
    public async Task Addresses_AreMatchedToBothElementaryAndHighSchoolDistricts()
    {
        // Merton has its own elementary district and belongs to the Arrowhead high school district.
        var geocodio = StubHttpHandler.Returning("""
            {"results":[{"address_components":{"state":"WI"},"fields":{"school_districts":{
              "elementary":{"lea_code":"5509360"},"secondary":{"lea_code":"5506180"}}}}]}
            """);

        var ids = await BallotServices.Geocodio(geocodio).GetOcdIdsForAddressAsync("1 Main St, Merton, WI 53056");

        Assert.Equal(new[] { "wi:school:3528", Arrowhead }, ids.Where(LocalAreas.IsLocal));
        Assert.Contains("fields=cd,stateleg,school&", Assert.Single(geocodio.Urls));
    }

    public void Dispose() => _database.Dispose();

    private static StubHttpHandler Report(params string[] rows) =>
        StubHttpHandler.Returning($$"""{"Data":[{{string.Join(",", rows)}}],"Total":{{rows.Length}}}""");

    private async Task EnsureAsync(StubHttpHandler report, params string[] areas)
    {
        using var context = _database.CreateContext();
        await new LocalBallotService(context, [BallotServices.Wisconsin(report)]).EnsureBallotAsync(areas, Today);
    }

    private async Task<List<Election>> StoredAsync()
    {
        using var context = _database.CreateContext();
        return await context.Elections.AsNoTracking().Include(e => e.Referendums).ToListAsync();
    }
}
