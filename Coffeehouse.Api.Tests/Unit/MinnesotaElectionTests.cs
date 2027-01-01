using System.Net;
using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Repositories;
using Coffeehouse.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Coffeehouse.Api.Tests.Unit;

/// <summary>The rows are copied from the state's files for November 2025 and 2026.</summary>
public sealed class MinnesotaElectionTests : IDisposable
{
    private static readonly DateTime Today = new(2099, 10, 20);
    private static readonly DateTime ElectionDay = new(2099, 11, 3);

    private const string Mayor = "0017210019001;James Austinson;1001;Mayor (Ada);54;00172;";
    private const string Council = "0017210109001;Jeff Peacock;1010;Council Member (Ada) (Elect 4);54;00172;";
    private const string Ward = "0661621019001;Aaron C Smith;2101;Council Member Ward 1 First Choice (Bloomington);27;06616;";
    private const string FirstChoice = "0661620419001;Isaak Rooble;2041;Council Member At Large First Choice (Bloomington);27;06616;";
    private const string SecondChoice = "0661620429001;Isaak Rooble;2042;Council Member At Large Second Choice (Bloomington);27;06616;";
    private const string Aitkin = "0000150009001;Kimberly Clement;5000;School Board Member (ISD #1) (Elect 4);01;;0001";
    private const string Minneapolis = "0000150009001;Christin Crabtree;5000;School Board Member At Large (SSD #1) (Elect 2);27;;0001";
    private const string CityQuestion = "27;2801;30140;;CITY QUESTION 1 (Hopkins);Even-Year Elections;Should the charter be amended?";
    private const string SchoolQuestion = "10;5031;;0110;SCHOOL DISTRICT QUESTION 1 (ISD #110);Referendum Revenue;Shall the levy be approved?";
    private const string CountyQuestion = "82;0421;;;COUNTY QUESTION 1;PRESERVATION;Shall bonds be issued?";
    private const string Amendment = "88;0351;;;CONSTITUTIONAL AMENDMENT 1;Schools;Shall the Constitution be amended?";

    private readonly SqliteDatabase _database = new();

    [Fact]
    public async Task StoresOnlyTheVotersOwnAreas()
    {
        await EnsureAsync(Files([Mayor, Council, Aitkin], questions: [CityQuestion]), MinnesotaAreas.City("00172"));

        var election = await StoredElectionAsync();
        Assert.Equal("2099 Minnesota General Election", election.Name);
        Assert.Equal(new[] { "Council Member (Ada) (Elect 4)", "Mayor (Ada)" }, election.Contests.Select(c => c.OfficeName).Order());
        Assert.Equal("Nonpartisan", election.Contests[0].Candidates.Single().Party);
        Assert.Empty(election.Referendums);
    }

    [Fact]
    public async Task RankedChoiceRaces_AreListedOnce_AndOtherWardsAreLeftOut()
    {
        await EnsureAsync(Files([Ward, FirstChoice, SecondChoice]), MinnesotaAreas.City("06616"), MinnesotaAreas.Ward("06616", "2"));

        Assert.Equal("Council Member At Large (Bloomington)", Assert.Single((await StoredElectionAsync()).Contests).OfficeName);
    }

    [Fact]
    public async Task SchoolDistrictsWithTheSameNumber_AreKeptApart()
    {
        await EnsureAsync(Files([Aitkin, Minneapolis]), MinnesotaAreas.School("03", "0001"));

        var contest = Assert.Single((await StoredElectionAsync()).Contests);
        Assert.Equal("Christin Crabtree", contest.Candidates.Single().Name);
    }

    [Fact]
    public async Task LocalQuestions_CoverCitiesSchoolsAndCounties()
    {
        var files = Files([], questions: [CityQuestion, SchoolQuestion, SchoolQuestion.Replace("10;5031", "27;5031"), CountyQuestion, Amendment]);

        await EnsureAsync(files, MinnesotaAreas.City("30140"), MinnesotaAreas.School("01", "0110"), MinnesotaAreas.County("82"), MinnesotaAreas.County("88"));

        var referendums = (await StoredElectionAsync()).Referendums;
        Assert.Equal(new[]
        {
            "City Question 1 (Hopkins): Even-Year Elections",
            "County Question 1: PRESERVATION",
            "School District Question 1 (ISD #110): Referendum Revenue"
        }, referendums.Select(r => r.Title).Order());
        Assert.All(referendums, r => Assert.EndsWith("/20991103/BallotQuestions.txt", r.SourceUrl));
    }

    [Theory]
    [InlineData("Governor & Lt Governor", "Minnesota Governor and Lieutenant Governor", "ocd-division/country:us/state:mn")]
    [InlineData("State Representative District 10A", "Minnesota House of Representatives, District 10A", "ocd-division/country:us/state:mn/sldl:10a")]
    [InlineData("Special Election for State Senator District 29", "Minnesota State Senate, District 29 (special election)", "ocd-division/country:us/state:mn/sldu:29")]
    [InlineData("Associate Justice - Supreme Court 4", "Minnesota Supreme Court Associate Justice, Seat 4", "ocd-division/country:us/state:mn")]
    [InlineData("Judge - Court of Appeals 13", "Minnesota Court of Appeals Judge, Seat 13", "ocd-division/country:us/state:mn")]
    public void StateOffices_AreNamedAndPlaced(string office, string name, string area) =>
        Assert.Equal((name, area), MinnesotaElectionFiles.StateRace(office));

    [Theory]
    [InlineData("U.S. Senator")]
    [InlineData("U.S. Representative District 1")]
    [InlineData("Judge - 10th District Court 1")]
    public void OtherOffices_AreNotStateRaces(string office) => Assert.Null(MinnesotaElectionFiles.StateRace(office));

    [Fact]
    public async Task StateRacesAndAmendments_AreStoredForTheVotersDistrict()
    {
        var files = Files([], county:
        [
            "03310402;Amy Klobuchar and Ben Schierer;0331;Governor & Lt Governor;88;04;DFL",
            "01880301;Pat State;0188;State Representative District 10A;88;03;R",
            "01880302;Kim Elsewhere;0188;State Representative District 10B;88;04;DFL",
            "3;Peggy Flanagan;0102;U.S. Senator;88;04;DFL"
        ], questions: [Amendment]);

        await EnsureAsync(files, MinnesotaAreas.County("27"), "ocd-division/country:us/state:mn", "ocd-division/country:us/state:mn/sldl:10a");

        var election = await StoredElectionAsync();
        Assert.Equal(
        [
            ("Minnesota Governor and Lieutenant Governor", "Democratic-Farmer-Labor"),
            ("Minnesota House of Representatives, District 10A", "Republican")
        ], election.Contests.Select(c => (c.OfficeName, Assert.Single(c.Candidates).Party)).Order());
        var amendment = Assert.Single(election.Referendums);
        Assert.Equal(("Constitutional Amendment 1: Schools", "ocd-division/country:us/state:mn"), (amendment.Title, amendment.OcdId));
    }

    [Fact]
    public async Task CountyOffices_AreIncluded_ButNotOtherCommissionerDistricts()
    {
        var files = Files([], county:
        [
            "1;Pat Lee;0392;County Sheriff;27;09;NP",
            "2;Timothy Catlin;0391;County Commissioner District 1;27;09;NP",
            "3;Peggy Flanagan;0102;U.S. Senator;88;04;DFL"
        ]);

        await EnsureAsync(files, MinnesotaAreas.County("27"), MinnesotaAreas.Commissioner("27", "02"));

        Assert.Equal("County Sheriff", Assert.Single((await StoredElectionAsync()).Contests).OfficeName);
    }

    [Theory]
    [InlineData("Council Member Ward 1 First Choice (Bloomington)", "06616", "27", "mn:ward:06616:1")]
    [InlineData("Special Election for Council Member District 3 (Rochester)", "54880", "55", "mn:ward:54880:3")]
    [InlineData("Park and Recreation Commissioner District 4 First Choice (Minneapolis)", "43000", "27", "mn:park:43000:4")]
    [InlineData("Hospital District Board Member (Westport Township)", "69646", "61", "mn:hospital-city:69646")]
    [InlineData("Hospital District Board Member At Large (Glacial Ridge)", "", "61", "mn:hospital:glacial ridge")]
    [InlineData("Council Member Wards 1 & 2 (Red Wing)", "53620", "25", null)]
    [InlineData("Council Member Section II (Crystal)", "14158", "27", null)]
    [InlineData("School Board Member District 1 (ISD #728)", "", "71", null)]
    public async Task LocalDistricts_AreRecognized_AndUnknownOnesAreLeftOut(string office, string city, string county, string? area)
    {
        var race = await SingleRaceAsync(Files([$"1;Pat Lee;1020;{office};{county};{city};"]));

        Assert.Equal(area, race?.AreaId);
    }

    [Theory]
    [InlineData("County Commissioner District 1", "mn:commissioner:56:1")]
    [InlineData("Soil and Water Supervisor District 2", "mn:soil:56:2")]
    [InlineData("Special Election for Soil and Water Supervisor District 2 (East)", "mn:soil:56east:2")]
    [InlineData("County Park Commissioner District 5", "mn:park:56:5")]
    public async Task CountyDistricts_AreRecognized(string office, string area)
    {
        var race = await SingleRaceAsync(Files([], county: [$"1;Pat Lee;0431;{office};56;90;NP"]));

        Assert.Equal(area, race?.AreaId);
    }

    [Fact]
    public void SoilAndWaterVoters_GetOnlyTheirOwnSupervisor_WhereDistrictsVoteSeparately()
    {
        static IEnumerable<string> Areas(string county, string soil) =>
            MinnesotaAreas.ForPrecinct(new MinnesotaPrecinct(county, "00000", null, null, soil, null, null, null, []));

        Assert.Equal(["mn:soil:02:2"], Areas("2", "Anoka District 2"));
        Assert.Equal(["mn:soil:01:1", "mn:soil:01:2", "mn:soil:01:3", "mn:soil:01:4", "mn:soil:01:5"], Areas("1", "Aitkin"));
        Assert.Contains("mn:soil:56east:3", Areas("56", "Otter Tail East"));
    }

    [Fact]
    public async Task Corrections_AreApplied_AndIdsAreKept()
    {
        var ada = MinnesotaAreas.City("00172");
        await EnsureAsync(Files([Mayor, Mayor.Replace("James Austinson", "Shawn Roux"), Council]), ada);
        var before = (await StoredElectionAsync()).Contests.Single(c => c.OfficeName == "Mayor (Ada)");

        await EnsureAsync(Files([Mayor]), ada);

        var after = Assert.Single((await StoredElectionAsync()).Contests);
        Assert.Equal(before.Id, after.Id);
        Assert.Equal("James Austinson", Assert.Single(after.Candidates).Name);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task MissingOrFailingFiles_KeepWhatIsStored(HttpStatusCode status)
    {
        var ada = MinnesotaAreas.City("00172");
        await EnsureAsync(Files([Mayor]), ada);

        await EnsureAsync(StubHttpHandler.Returning("", status), ada);

        Assert.Single((await StoredElectionAsync()).Contests);
    }

    [Fact]
    public async Task StoredRaces_SurviveStartup()
    {
        await EnsureAsync(Files([Mayor], questions: [CityQuestion]), MinnesotaAreas.City("00172"), MinnesotaAreas.City("30140"));

        using (var context = _database.CreateContext()) await VerifiedBallotSeeder.SeedAsync(context);

        var election = await StoredElectionAsync();
        Assert.Single(election.Contests);
        Assert.Single(election.Referendums);
    }

    [Fact]
    public async Task VotersElsewhere_CauseNoDownloads()
    {
        var files = Files([Mayor]);

        await EnsureAsync(files, "ocd-division/country:us/state:wi");

        Assert.Empty(files.Urls);
    }

    [Fact]
    public void ElectionDays_FollowMinnesotaLaw() =>
        Assert.Equal(new DateTime[] { new(2027, 2, 9), new(2027, 4, 13), new(2027, 5, 11), new(2027, 8, 10), new(2027, 11, 2) },
            MinnesotaElectionFiles.ElectionDays(2027));

    [Fact]
    public async Task MinnesotaAddresses_AreMatchedToTheirCountyCityAndSchoolDistrict()
    {
        var geocodio = StubHttpHandler.Returning("""
            {"results":[{"address_components":{"state":"MN"},"fields":{
              "census":{"2025":{"county_fips":"27053","county_subdivision":{"name":"Minneapolis","fips":"43000"}}},
              "school_districts":{"unified":{"name":"Minneapolis Public School District","lea_code":"2721240"}}}}]}
            """);

        var ids = await BallotServices.Geocodio(geocodio).GetOcdIdsForAddressAsync("350 S 5th St, Minneapolis, MN 55415");

        Assert.Equal(new[] { "mn:county:27", "mn:city:43000", "mn:school:030001" }, ids.Where(LocalAreas.IsLocal));
    }

    [Theory]
    [InlineData("rooftop", true)]
    [InlineData("place", false)]
    public void WardsAndDistricts_ComeFromThePrecinctMap_WhenTheLocationIsExact(string accuracy, bool found)
    {
        // A building in downtown St. Cloud, well inside its ward.
        var areas = AreasAt(45.559355, -94.15592, accuracy);

        Assert.Equal(found, areas.Any(a => a.StartsWith("mn:ward:56896:")));
        Assert.Equal(found, areas.Any(a => a.StartsWith("mn:commissioner:73:")));
    }

    [Fact]
    public void NearAWardBoundary_TheWardIsLeftOut_ButSharedDistrictsAreKept()
    {
        var (latitude, longitude) = (45.56884, -94.17579);

        var areas = AreasAt(latitude, longitude, "rooftop");

        Assert.DoesNotContain(areas, a => a.StartsWith("mn:ward:"));
        Assert.Contains(areas, a => a.StartsWith("mn:commissioner:"));
    }

    [Fact]
    public async Task ElectionsWithOnlyLocalRaces_DoNotAlertTheWholeState()
    {
        await EnsureAsync(Files([Mayor]), MinnesotaAreas.City("00172"));
        var elections = new Mock<IElectionRepository>();
        elections.Setup(r => r.GetAllAsync()).ReturnsAsync([await StoredElectionAsync()]);
        var profiles = new Mock<ICandidateProfileRepository>();
        profiles.Setup(r => r.GetAllProfilesAsync()).ReturnsAsync([]);
        var service = new NotificationService(elections.Object, profiles.Object, Mock.Of<IAddressRepository>(),
            Mock.Of<IFavoritesRepository>(), new NotificationReadStore(), NullLogger<NotificationService>.Instance);

        var feed = await service.GetNotificationsAsync(utcNowOverride: Today, deviceAddress: new UserAddress { State = "MN" });

        Assert.Empty(feed.Notifications);
    }

    public void Dispose() => _database.Dispose();

    private static List<string> AreasAt(double latitude, double longitude, string accuracy) => MinnesotaAreas.ForAddress(new GeocodioResult
    {
        Location = new GeocodioLocation { Latitude = latitude, Longitude = longitude },
        AccuracyType = accuracy
    }).ToList();

    private static async Task<LocalRace?> SingleRaceAsync(StubHttpHandler files) =>
        (await BallotServices.Minnesota(files).GetUpcomingAsync(Today)).SingleOrDefault()?.Races.SingleOrDefault();

    private async Task EnsureAsync(StubHttpHandler files, params string[] areas)
    {
        using var context = _database.CreateContext();
        await new LocalBallotService(context, [BallotServices.Minnesota(files)]).EnsureBallotAsync(areas, Today);
    }

    private async Task<Election> StoredElectionAsync()
    {
        using var context = _database.CreateContext();
        return await context.Elections.AsNoTracking()
            .Include(e => e.Contests).ThenInclude(c => c.Candidates)
            .Include(e => e.Referendums)
            .SingleAsync(e => e.ElectionDate == ElectionDay);
    }

    private static StubHttpHandler Files(string[] local, string[]? county = null, string[]? questions = null) => new(url =>
    {
        var rows = !url.Contains("/20991103/") ? null
            : url.EndsWith("localcandtbl.txt") ? local
            : url.EndsWith("cand.txt") ? county
            : questions;
        return rows == null ? (HttpStatusCode.NotFound, "") : (HttpStatusCode.OK, string.Join("\r\n", rows));
    });
}
