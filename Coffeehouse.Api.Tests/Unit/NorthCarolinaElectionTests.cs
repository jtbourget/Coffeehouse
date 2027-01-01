using System.Net;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Coffeehouse.Api.Tests.Unit;

/// <summary>The rows are shortened copies of the state's files.</summary>
public sealed class NorthCarolinaElectionTests : IDisposable
{
    private static readonly DateTime Today = new(2099, 8, 1);
    private const string Charlotte = "nc:city:12000";
    private const string Mecklenburg = "nc:county:119";

    private const string Header = "\"election_dt\",\"county_name\",\"contest_name\",\"name_on_ballot\",\"street_address\",\"party_contest\",\"party_candidate\",\"has_primary\"";
    private const string Mayor = "\"11/03/2099\",\"MECKLENBURG\",\"CITY OF CHARLOTTE MAYOR\",\"Alex Example, Jr.\",\"1 PRIVATE RD\",\"\",\"DEM\",\"FALSE\"";
    private const string Council = "\"11/03/2099\",\"MECKLENBURG\",\"CITY OF CHARLOTTE CITY COUNCIL DISTRICT 04\",\"Pat Example\",\"2 PRIVATE RD\",\"\",\"\",\"FALSE\"";

    private readonly SqliteDatabase _database = new();

    [Theory]
    [InlineData("CITY OF CHARLOTTE MAYOR", "MECKLENBURG", Charlotte)]
    [InlineData("CITY OF CHARLOTTE CITY COUNCIL AT-LARGE", "MECKLENBURG", Charlotte)]
    [InlineData("CITY OF CHARLOTTE CITY COUNCIL DISTRICT 04", "MECKLENBURG", "nc:city:12000:DISTRICT 4")]
    [InlineData("TOWN OF GIBSONVILLE MAYOR (UNEXPIRED)", "ALAMANCE", "nc:city:25980")]
    [InlineData("TOWN OF CAJAHS MOUNTAIN TOWN COUNCIL", "CALDWELL", "nc:city:09530")]
    [InlineData("TOWN OF MT. PLEASANT MAYOR", "CABARRUS", "nc:city:45140")]
    [InlineData("MOREHEAD CITY MAYOR", "CARTERET", "nc:city:44320")]
    [InlineData("WAKE COUNTY SHERIFF", "WAKE", "nc:county:183")]
    [InlineData("WAKE COUNTY BOARD OF COMMISSIONERS DISTRICT 01", "WAKE", "nc:county:183:DISTRICT 1")]
    // The whole county votes on these districts.
    [InlineData("ORANGE COUNTY BOARD OF COMMISSIONERS DISTRICT 01", "ORANGE", "nc:county:135")]
    [InlineData("WAKE SOIL AND WATER CONSERVATION DISTRICT SUPERVISOR", "WAKE", "nc:county:183")]
    [InlineData("MOORESVILLE GRADED SCHOOL BOARD OF EDUCATION", "IREDELL", "nc:school:3703120")]
    [InlineData("CHARLOTTE-MECKLENBURG BOARD OF EDUCATION DISTRICT 03", "MECKLENBURG", "nc:school:3702970:DISTRICT 3")]
    // Not local, not mapped, or not known.
    [InlineData("NC HOUSE OF REPRESENTATIVES DISTRICT 019", "BRUNSWICK", null)]
    [InlineData("DISTRICT ATTORNEY DISTRICT 26", "MECKLENBURG", null)]
    [InlineData("FIRST CRAVEN SANITARY DISTRICT BOARD MEMBER", "CRAVEN", null)]
    [InlineData("CITY OF CHARLOTTE CITY COUNCIL DISTRICT 99", "MECKLENBURG", null)]
    [InlineData("TOWN OF NOWHERE MAYOR", "WAKE", null)]
    public void Contests_AreMatchedToTheAreaThatVotesOnThem(string contest, string county, string? area) =>
        Assert.Equal(area, NorthCarolinaAreas.ForContest(contest, county, primary: false));

    [Fact]
    public void PrimariesCanHaveADifferentAreaThanTheGeneralElection()
    {
        const string contest = "ORANGE COUNTY BOARD OF COMMISSIONERS DISTRICT 02";

        Assert.Equal("nc:county:135:DISTRICT 2", NorthCarolinaAreas.ForContest(contest, "ORANGE", primary: true));
        Assert.Equal("nc:county:135", NorthCarolinaAreas.ForContest(contest, "ORANGE", primary: false));
    }

    [Theory]
    [InlineData("TOWN OF SANDYFIELD MALT BEVERAGE ELECTION", "nc:city:59135")]
    [InlineData("UNION COUNTY JAIL BONDS REFERENDUM", "nc:county:179")]
    [InlineData("TOWN OF STALLINGS DISTRICT S OCCUPANCY TAX REFERENDUM", null)]
    [InlineData("CONSTITUTIONAL AMENDMENT - PROPERTY TAX LEVY LIMIT", null)]
    public void Referendums_AreMatchedToTheirCityOrCounty(string title, string? area) =>
        Assert.Equal(area, NorthCarolinaAreas.ForReferendum(title));

    [Fact]
    public async Task StoresOnlyTheVotersOwnRaces()
    {
        await EnsureAsync(Files(Mayor, Council), Charlotte, Mecklenburg);

        var election = Assert.Single(await StoredAsync());
        Assert.Equal("November 2099 North Carolina Local Elections", election.Name);
        var contest = Assert.Single(election.Contests);
        Assert.Equal("City of Charlotte Mayor", contest.OfficeName);
        Assert.Equal(("Alex Example, Jr.", "Democratic"), contest.Candidates.Select(c => (c.Name, c.Party)).Single());
    }

    [Theory]
    [InlineData("NC STATE SENATE DISTRICT 01", "North Carolina State Senate, District 1", "ocd-division/country:us/state:nc/sldu:1")]
    [InlineData("NC HOUSE OF REPRESENTATIVES DISTRICT 120", "North Carolina House of Representatives, District 120", "ocd-division/country:us/state:nc/sldl:120")]
    [InlineData("NC COURT OF APPEALS JUDGE SEAT 01", "North Carolina Court of Appeals Judge Seat 1", "ocd-division/country:us/state:nc")]
    [InlineData("NC AUDITOR (UNEXPIRED)", "North Carolina Auditor (unexpired term)", "ocd-division/country:us/state:nc")]
    public void StateContests_AreNamedAndPlaced(string contest, string office, string area) =>
        Assert.Equal((office, area), NorthCarolinaElectionFiles.StateRace(contest));

    [Theory]
    [InlineData("US SENATE")]
    [InlineData("US HOUSE OF REPRESENTATIVES DISTRICT 01")]
    [InlineData("CITY OF CHARLOTTE MAYOR")]
    public void FederalAndLocalContests_AreNotStateRaces(string contest) => Assert.Null(NorthCarolinaElectionFiles.StateRace(contest));

    [Fact]
    public async Task StateRacesAndAmendments_AreStoredForTheVotersDistrict()
    {
        const string house = "\"11/03/2099\",\"MECKLENBURG\",\"NC HOUSE OF REPRESENTATIVES DISTRICT 099\",\"Pat State\",\"3 PRIVATE RD\",\"\",\"REP\",\"FALSE\"";
        var files = Files(Mayor, house, house.Replace("MECKLENBURG", "UNION"), house.Replace("099", "098").Replace("Pat State", "Kim Elsewhere"));
        files.Files["statewide_referendums_20991103.pdf"] = Pdf(
            (36, 7, "CONSTITUTIONAL AMENDMENT - REQUIRE PHOTO ID FOR VOTING"),
            (72, 7, "For"), (174, 7, "Constitutional amendment to require photo identification."),
            (72, 7, "Against"), (174, 7, "Constitutional amendment to require photo identification."));

        await EnsureAsync(files, Charlotte, "ocd-division/country:us/state:nc", "ocd-division/country:us/state:nc/sldl:99");

        var election = Assert.Single(await StoredAsync());
        // The race is listed under each of its counties, but is one race.
        var race = Assert.Single(election.Contests, c => c.OcdId == "ocd-division/country:us/state:nc/sldl:99");
        Assert.Equal(("North Carolina House of Representatives, District 99", "Pat State"), (race.OfficeName, Assert.Single(race.Candidates).Name));
        Assert.DoesNotContain(election.Contests, c => c.OfficeName.Contains("District 98"));
        var amendment = Assert.Single(election.Referendums, r => r.OcdId == "ocd-division/country:us/state:nc");
        Assert.Equal(("Constitutional Amendment - Require Photo Id for Voting", "Constitutional amendment to require photo identification."),
            (amendment.Title, amendment.Description));
        Assert.EndsWith("/statewide_referendums_20991103.pdf", amendment.SourceUrl);
    }

    [Fact]
    public async Task DistrictRaces_AreStoredForVotersInTheDistrict()
    {
        await EnsureAsync(Files(Mayor, Council), Charlotte, $"{Charlotte}:DISTRICT 4");

        var contests = Assert.Single(await StoredAsync()).Contests;
        Assert.Equal(new[] { "City of Charlotte City Council District 4", "City of Charlotte Mayor" }, contests.Select(c => c.OfficeName).Order());
        Assert.Equal("Nonpartisan", contests.Single(c => c.OfficeName.Contains("Council")).Candidates.Single().Party);
    }

    [Fact]
    public async Task PartyPrimaries_AreSeparateRaces()
    {
        var primary = Mayor.Replace("11/03", "09/15").Replace("\"\",\"DEM\",\"FALSE\"", "\"DEM\",\"DEM\",\"TRUE\"");

        await EnsureAsync(Files(primary, primary.Replace("DEM", "REP").Replace("Alex Example, Jr.", "Sam Example")), Charlotte);

        Assert.Equal(new[] { "City of Charlotte Mayor (Democratic primary)", "City of Charlotte Mayor (Republican primary)" },
            Assert.Single(await StoredAsync()).Contests.Select(c => c.OfficeName).Order());
    }

    [Fact]
    public async Task ReferendumLists_AreReadFromThePdf()
    {
        var files = Files(Mayor);
        files.Files["referendums_11032099.pdf"] = Pdf(
            (36, 10, "MECKLENBURG"),
            (36, 7, "CITY OF CHARLOTTE HOUSING BONDS REFERENDUM"),
            (72, 7, "Yes"), (174, 7, "Shall the order authorizing"),
            (174, 7, "$100,000,000 of bonds be approved?"),
            (72, 7, "No"), (174, 7, "Shall the order authorizing"),
            (174, 7, "$100,000,000 of bonds be approved?"),
            (44, 7, "Sep 02, 2099 3:05 pm"));

        await EnsureAsync(files, Charlotte);

        var referendum = Assert.Single(Assert.Single(await StoredAsync()).Referendums);
        Assert.Equal("City of Charlotte Housing Bonds Referendum", referendum.Title);
        Assert.Equal("Shall the order authorizing $100,000,000 of bonds be approved?", referendum.Description);
        Assert.EndsWith("/Elections/2099/Candidate%20Filing/referendums_11032099.pdf", referendum.SourceUrl);
    }

    [Fact]
    public async Task UnreadableFiles_KeepWhatIsStored()
    {
        await EnsureAsync(Files(Mayor), Charlotte);

        var badPdf = Files(Council);
        badPdf.Files["referendums_11032099.pdf"] = "not a PDF"u8.ToArray();
        await EnsureAsync(badPdf, Charlotte);
        await EnsureAsync(StubHttpHandler.Returning("", HttpStatusCode.InternalServerError), Charlotte);
        await EnsureAsync(new StubHttpHandler(url => (HttpStatusCode.OK, url.Contains("prefix=") ? List("Candidate_Listing_2099.csv") : "\"other\",\"columns\"")), Charlotte);

        Assert.Equal("City of Charlotte Mayor", Assert.Single(Assert.Single(await StoredAsync()).Contests).OfficeName);
    }

    [Fact]
    public async Task ElectionsThatAreOver_AreLeftOut()
    {
        await EnsureAsync(Files(Mayor.Replace("11/03/2099", "07/28/2099")), Charlotte);

        Assert.Empty(await StoredAsync());
    }

    [Fact]
    public async Task VotersInOtherStates_CauseNoRequests()
    {
        var files = Files(Mayor);

        await EnsureAsync(files, "mn:city:12000");

        Assert.Empty(files.Urls);
    }

    [Theory]
    // Charlotte-Mecklenburg Government Center, a public building.
    [InlineData("rooftop", "12000", new[] { Mecklenburg, Charlotte, "nc:school:3702970", "nc:city:12000:DISTRICT 1", "nc:county:119:DISTRICT 4", "nc:school:3702970:DISTRICT 2" })]
    // Outside the city, its wards don't count.
    [InlineData("rooftop", "99999", new[] { Mecklenburg, "nc:city:99999", "nc:school:3702970", "nc:county:119:DISTRICT 4", "nc:school:3702970:DISTRICT 2" })]
    // Only somewhere in the ZIP code.
    [InlineData("place", "12000", new[] { Mecklenburg, Charlotte, "nc:school:3702970" })]
    public async Task Addresses_AreMatchedByCodesAndMap(string accuracy, string place, string[] areas)
    {
        var geocodio = StubHttpHandler.Returning($$$"""
            {"results":[{"address_components":{"state":"NC"},"location":{"lat":35.22138,"lng":-80.83793},"accuracy_type":"{{{accuracy}}}",
            "fields":{"census":{"2024":{"county_fips":"37119","place":{"fips":"37{{{place}}}"} } },"school_districts":{"unified":{"lea_code":"3702970"} } } }]}
            """);

        var ids = await BallotServices.Geocodio(geocodio).GetOcdIdsForAddressAsync("600 E 4th St, Charlotte, NC 28202");

        Assert.Equal(areas.Order(), ids.Where(LocalAreas.IsLocal).Order());
        Assert.Contains("fields=cd,stateleg,census,school&", Assert.Single(geocodio.Urls));
    }

    public void Dispose() => _database.Dispose();

    /// <summary>Answers like the state's file server, with one year of candidates.</summary>
    private static StubHttpHandler Files(params string[] rows) => new(url =>
        url.Contains("prefix=Elections%2F2099") ? (HttpStatusCode.OK, List("Candidate_Listing_2099.csv", "referendums_11032099.pdf", "statewide_referendums_20991103.pdf"))
        : url.Contains("prefix=") ? (HttpStatusCode.OK, List())
        : url.EndsWith("/Candidate_Listing_2099.csv") ? (HttpStatusCode.OK, string.Join("\r\n", rows.Prepend(Header)))
        : (HttpStatusCode.NotFound, ""))
    {
        Files =
        {
            ["referendums_11032099.pdf"] = Pdf((36, 7, "CONSTITUTIONAL AMENDMENT - PROPERTY TAX LEVY LIMIT"), (72, 7, "For"), (174, 7, "Limits.")),
            ["statewide_referendums_20991103.pdf"] = Pdf((36, 7, "CONSTITUTIONAL AMENDMENT - PROPERTY TAX LEVY LIMIT"), (72, 7, "For"), (174, 7, "Limits."))
        }
    };

    private static string List(params string[] names) =>
        $"<ListBucketResult xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">{string.Concat(names.Select(n => $"<Contents><Key>Elections/2099/Candidate Filing/{n}</Key></Contents>"))}</ListBucketResult>";

    /// <summary>Writes text at the same positions as the state's report. Text to the right of a choice goes on its line.</summary>
    private static byte[] Pdf(params (double Left, double Size, string Text)[] items)
    {
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage(PageSize.A4, isPortrait: false);
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        double y = 560, previous = 0;
        foreach (var (left, size, text) in items)
        {
            if (!(previous == 72 && left == 174)) y -= 12;
            page.AddText(text, size, new PdfPoint(left, y), font);
            previous = left;
        }
        return builder.Build();
    }

    private async Task EnsureAsync(StubHttpHandler files, params string[] areas)
    {
        using var context = _database.CreateContext();
        await new LocalBallotService(context, [BallotServices.NorthCarolina(files)]).EnsureBallotAsync(areas, Today);
    }

    private async Task<List<Election>> StoredAsync()
    {
        using var context = _database.CreateContext();
        return await context.Elections.AsNoTracking().Include(e => e.Referendums).Include(e => e.Contests).ThenInclude(c => c.Candidates).ToListAsync();
    }
}
