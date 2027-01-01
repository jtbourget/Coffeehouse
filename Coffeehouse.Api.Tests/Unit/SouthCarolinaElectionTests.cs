using System.Net;
using System.Text;
using System.Text.Json;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Tests.Unit;

/// <summary>The site's answers are shortened copies of the Election Commission's, with made-up candidates.</summary>
public sealed class SouthCarolinaElectionTests : IDisposable
{
    private static readonly DateTime Today = new(2099, 1, 1);
    private const string Senate31 = "ocd-division/country:us/state:sc/sldu:31";
    private const string State = "ocd-division/country:us/state:sc";

    private readonly SqliteDatabase _database = new();

    [Theory]
    [InlineData("Governor and Lieutenant Governor", "State", "South Carolina Governor and Lieutenant Governor", "ocd-division/country:us/state:sc")]
    [InlineData("State Treasurer", "State", "South Carolina State Treasurer", "ocd-division/country:us/state:sc")]
    [InlineData("Commissioner of Agriculture", "State", "South Carolina Commissioner of Agriculture", "ocd-division/country:us/state:sc")]
    [InlineData("Sheriff", "ANDERSON", "Anderson County Sheriff", "sc:county:anderson")]
    [InlineData("County Treasurer", "MCCORMICK", "McCormick County Treasurer", "sc:county:mccormick")]
    [InlineData("Soil and Water District Commission", "AIKEN", "Aiken County Soil and Water District Commission", "sc:county:aiken")]
    [InlineData("County Council, District 2", "BERKELEY", "Berkeley County Council, District 2", "sc:county:berkeley:council:2")]
    [InlineData("County Council at Large", "GREENVILLE", "Greenville County Council, At Large", "sc:county:greenville")]
    [InlineData("County Council Chair", "SALUDA", "Saluda County Council Chair", "sc:county:saluda")]
    [InlineData("Solicitor Circuit 10", "ANDERSON", "Solicitor, Circuit 10", "sc:circuit:10")]
    [InlineData("State House of Representatives, District 7", "ANDERSON", "South Carolina House of Representatives, District 7", "ocd-division/country:us/state:sc/sldl:7")]
    [InlineData("State Senate District 15 (Unexpired Term)", "YORK", "South Carolina State Senate, District 15 (unexpired term)", "ocd-division/country:us/state:sc/sldu:15")]
    [InlineData("Mayor, Liberty", "PICKENS", "Mayor of Liberty", "sc:city:liberty")]
    [InlineData("City Council, Columbia District 3", "RICHLAND", "Columbia City Council, District 3", "sc:city:columbia:district:3")]
    [InlineData("City Council, Columbia At Large", "RICHLAND", "Columbia City Council, At Large", "sc:city:columbia")]
    [InlineData("City Council, North Charleston District 2", "CHARLESTON", "North Charleston City Council, District 2", "sc:city:northcharleston:district:2")]
    [InlineData("Town Council, St. George", "DORCHESTER", "St. George Town Council", "sc:city:stgeorge")]
    [InlineData("School Trustee District, District 1 Area 5", "ANDERSON", "Anderson School District 1 Board of Trustees, Area 5", "sc:school:anderson:1:seat:5")]
    [InlineData("Clover School District Trustee Seat 3", "YORK", "York School District 2 Board of Trustees, Area 3", "sc:school:york:2:seat:3")]
    [InlineData("School Board, 1 Seat 2", "SALUDA", "Saluda County School District Board of Trustees, Area 2", "sc:school:saluda:seat:2")]
    [InlineData("School Trustee, District 2", "LEXINGTON", "Lexington School District 2 Board of Trustees", "sc:school:lexington:2")]
    [InlineData("School District At Large, District 5", "RICHLAND", "Lexington-Richland School District 5 Board of Trustees", "sc:school:lexington:5")]
    [InlineData("School Board, District 4", "GREENWOOD", "Greenwood School District 50 Board of Trustees, Area 4", "sc:school:greenwood:50:seat:4")]
    public void Offices_AreMatchedToTheirArea(string office, string county, string name, string area) =>
        Assert.Equal((name, area), SouthCarolinaElections.Race(office, county, county, "Statewide General Election"));

    [Theory]
    // Federal races come from the FEC.
    [InlineData("U.S. Senate", "State")]
    [InlineData("U.S. House of Representatives, District 3", "State")]
    // Districts the map doesn't have.
    [InlineData("Fire District Commissioner, Mayo Fire District", "SPARTANBURG")]
    [InlineData("Watershed Conservation District, Big Creek", "ANDERSON")]
    [InlineData("County Council Robertville Township", "JASPER")]
    [InlineData("County Council, District 99", "BERKELEY")]
    // A numbered seat in a town the map has no council districts for could be anywhere in town.
    [InlineData("City Council, Abbeville District 1", "ABBEVILLE")]
    [InlineData("Town Council, Seat 3, Westminster", "OCONEE")]
    // Anderson County has five school districts, and the county Board of Education's districts aren't theirs.
    [InlineData("School Board, District 3", "ANDERSON")]
    [InlineData("Board of Education, District 1", "ANDERSON")]
    public void OfficesWithoutAKnownArea_AreLeftOut(string office, string county) =>
        Assert.Null(SouthCarolinaElections.Race(office, county, county, "Statewide General Election"));

    [Fact]
    public void ASpecialElectionsName_CanGiveTheDistrict()
    {
        Assert.Equal(("Cheraw Town Council, District 5", "sc:city:cheraw:district:5"),
            SouthCarolinaElections.Race("Town Council, Cheraw", "CHESTERFIELD", "CHESTERFIELD", "Cheraw Town Council Dist 5 Special"));
        Assert.Equal(("Florence School District 5 Board of Trustees, At Large", "sc:school:florence:5"),
            SouthCarolinaElections.Race("School District At Large, School Board District 55", "FLORENCE", "FLORENCE", "Florence School District 5"));
    }

    [Fact]
    public async Task StoresTheVotersRaces_WithoutCandidatesWhoLeftTheRace()
    {
        var site = new Site
        {
            Elections = { Election("101", "Statewide General Election", "2099-11-03", "General") },
            ByDate =
            {
                ["11/03/2099"] =
                [
                    Row("Statewide General Election", "Sheriff", "ANDERSON", "ALEX O'EXAMPLE", "Republican"),
                    Row("Statewide General Election", "Sheriff", "ANDERSON", "Sam Example", "Democratic"),
                    Row("Statewide General Election", "Sheriff", "ANDERSON", "Lee Example", "Democratic", "Defeated In Primary"),
                    Row("Statewide General Election", "Sheriff", "ANDERSON", "Pat Example", "Republican", "Withdrew After Primary"),
                    Row("Statewide General Election", "Sheriff", "ANDERSON", "Jo Example", "Other Party/Party Not Specified", "Not Certified for General"),
                    Row("Statewide General Election", "School Trustee District, District 1 Area 5", "ANDERSON", "Dana Example", "Nonpartisan"),
                    Row("Statewide General Election", "School Trustee District, District 1 Area 4", "ANDERSON", "Kim Elsewhere", "Nonpartisan"),
                    Row("Statewide General Election", "Sheriff", "OCONEE", "Robin Elsewhere", "Republican"),
                    Row("Statewide General Election", "Governor and Lieutenant Governor", "State", "Pat Statewide", "Republican"),
                    Row("Statewide General Election", "U.S. Senate", "State", "Pat Federal", "Republican")
                ]
            }
        };

        // Geocodio gives the voter's state as an OCD ID.
        await EnsureAsync(site, State, "sc:county:anderson", "sc:school:anderson:1", "sc:school:anderson:1:seat:5");

        var election = Assert.Single(await StoredAsync());
        Assert.Equal(("November 2099 South Carolina General Election", new DateTime(2099, 11, 3)), (election.Name, election.ElectionDate));
        Assert.Equal(["Anderson County Sheriff", "Anderson School District 1 Board of Trustees, Area 5", "South Carolina Governor and Lieutenant Governor"],
            election.Contests.Select(c => c.OfficeName).Order());
        Assert.Equal([("Alex O'Example", "Republican"), ("Sam Example", "Democratic")],
            election.Contests.Single(c => c.OfficeName == "Anderson County Sheriff").Candidates.Select(c => (c.Name, c.Party)).Order());
        Assert.All(election.Contests, c => Assert.Equal(BallotSources.SouthCarolina, c.Source));
    }

    [Fact]
    public async Task BeforeTheStatePrimary_PartyCandidatesForNovemberAreOnThePrimary()
    {
        var primary = PrimaryCalendar.ForState("SC").First();
        var site = new Site
        {
            Elections = { Election("101", "Statewide General Election", $"{primary.Date.Year}-11-07", "General") },
            ByDate =
            {
                [$"11/07/{primary.Date.Year}"] =
                [
                    Row("Statewide General Election", "Sheriff", "ANDERSON", "Alex Example", "Republican"),
                    Row("Statewide General Election", "Sheriff", "ANDERSON", "Lee Example", "Republican"),
                    Row("Statewide General Election", "Sheriff", "ANDERSON", "Sam Example", "Democratic"),
                    Row("Statewide General Election", "School Trustee District, District 1 Area 5", "ANDERSON", "Dana Example", "Nonpartisan")
                ]
            }
        };

        await EnsureAsync(site, primary.Date.AddMonths(-1), "sc:county:anderson", "sc:school:anderson:1:seat:5");

        var elections = (await StoredAsync()).OrderBy(e => e.ElectionDate).ToList();
        Assert.Equal([primary.Date, new DateTime(primary.Date.Year, 11, 7)], elections.Select(e => e.ElectionDate));
        Assert.Equal(["Anderson County Sheriff (Democratic primary)", "Anderson County Sheriff (Republican primary)"],
            elections[0].Contests.Select(c => c.OfficeName).Order());
        Assert.Equal(2, elections[0].Contests.Single(c => c.OfficeName.Contains("Republican")).Candidates.Count);
        // School boards are nonpartisan, and elected in November.
        Assert.Equal("Anderson School District 1 Board of Trustees, Area 5", Assert.Single(elections[1].Contests).OfficeName);
    }

    [Fact]
    public async Task ASpecialPrimarysCandidates_AreOnlyOnThePrimaryUntilItIsOver()
    {
        var site = new Site
        {
            Elections =
            {
                Election("201", "State Senate Dist 31 Special Primary", "2099-01-26", "Special"),
                Election("202", "State Senate Dist 31 Special Election", "2099-03-24", "Special")
            },
            ByElection =
            {
                ["201"] = [Row("", "State Senate, District 31", "FLORENCE", "Alex Example", "Republican"), Row("", "State Senate, District 31", "FLORENCE", "Lee Example", "Republican")]
            },
            ByDate =
            {
                // Searched by date, a primary's candidates are named after the election they run in afterward.
                ["01/26/2099"] =
                [
                    Row("State Senate Dist 31 Special Election", "State Senate, District 31", "FLORENCE", "Alex Example", "Republican"),
                    Row("State Senate Dist 31 Special Election", "State Senate, District 31", "FLORENCE", "Lee Example", "Republican")
                ],
                ["03/24/2099"] =
                [
                    Row("State Senate Dist 31 Special Election", "State Senate, District 31", "FLORENCE", "Alex Example", "Republican"),
                    Row("State Senate Dist 31 Special Election", "State Senate, District 31", "FLORENCE", "Lee Example", "Republican"),
                    Row("State Senate Dist 31 Special Election", "State Senate, District 31", "FLORENCE", "Sam Example", "Democratic")
                ]
            }
        };

        // Geocodio gives the voter's state Senate district as an OCD ID.
        await EnsureAsync(site, "sc:county:florence", Senate31);

        var elections = (await StoredAsync()).OrderBy(e => e.ElectionDate).ToList();
        Assert.Equal(["January 2099 South Carolina Primary Elections", "March 2099 South Carolina Local Elections"], elections.Select(e => e.Name));
        var primary = Assert.Single(elections[0].Contests);
        Assert.Equal(("South Carolina State Senate, District 31 (Republican primary)", Senate31), (primary.OfficeName, primary.OcdId));
        Assert.Equal(2, primary.Candidates.Count);
        Assert.Equal([("Sam Example", "Democratic")], Assert.Single(elections[1].Contests).Candidates.Select(c => (c.Name, c.Party)));
    }

    [Fact]
    public async Task ARaceOnTheHandCheckedList_IsLeftToIt()
    {
        using (var context = _database.CreateContext())
        {
            context.Elections.Add(new Election
            {
                Name = "South Carolina Special Election", ElectionDate = new DateTime(2099, 3, 24), OcdId = StateHelper.DivisionId("SC"),
                Contests = [new Contest { OfficeName = "SC State Senate District 31", OcdId = Senate31, Source = BallotSources.Verified, Candidates = [new Candidate { Name = "Sam Example", Party = "Democratic" }] }]
            });
            await context.SaveChangesAsync();
        }
        var site = new Site
        {
            Elections = { Election("202", "State Senate Dist 31 Special Election", "2099-03-24", "Special") },
            ByDate = { ["03/24/2099"] = [Row("State Senate Dist 31 Special Election", "State Senate, District 31", "FLORENCE", "Sam Example", "Democratic")] }
        };

        await EnsureAsync(site, "sc:county:florence", Senate31);

        var contest = Assert.Single(Assert.Single(await StoredAsync()).Contests);
        Assert.Equal(("SC State Senate District 31", BallotSources.Verified), (contest.OfficeName, contest.Source));
    }

    [Fact]
    public async Task StatewideCountyTownAndSchoolQuestions_AreStored()
    {
        var site = new Site
        {
            Elections = { Election("101", "Statewide General Election", "2099-11-03", "General") },
            ByDate = { ["11/03/2099"] = [] },
            Referendums =
            {
                ["1"] = Detail("Capital Project Sales Tax Referendum", "CHARLESTON", "", "", "Local Questions", "Must a sales tax be imposed?"),
                ["2"] = Detail("Capital Project Sales Tax Referendum", "CHARLESTON", "", "", "Local Questions", "Must a second sales tax be imposed?"),
                ["3"] = Detail("GENERAL OBLIGATION BOND", "CHARLESTON", "Municipality", "Hollywood", "Local Questions", "May the town issue bonds?"),
                ["4"] = Detail("Notice of Referendum", "GREENWOOD", "School District", "Greenwood School District 50", "Local Questions", "May the district build a school?"),
                ["5"] = Detail("Belton Precinct Zoning Referendum", "ANDERSON", "Special Purpose District", "Belton", "Local Questions", "Shall the precinct be zoned?"),
                ["6"] = Detail("Amendment 1", "", "", "", "Statewide Constitutional Amendments", "Must Section 1 be amended?"),
                ["8"] = Detail("Amendment 1", "", "", "", "Statewide Constitutional Amendments", "Must Section 1 be amended?"),
                ["7"] = Detail("Advisory Question 1", "", "", "", "Advisory Questions", "Should the party support this?")
            }
        };

        await EnsureAsync(site, State, "sc:county:charleston", "sc:city:hollywood", "sc:county:greenwood", "sc:school:greenwood:50", "sc:county:anderson");

        var referendums = Assert.Single(await StoredAsync()).Referendums.OrderBy(r => r.Title).ToList();
        Assert.Equal(
        [
            ("Capital Project Sales Tax Referendum, Question 1", "sc:county:charleston"),
            ("Capital Project Sales Tax Referendum, Question 2", "sc:county:charleston"),
            ("General Obligation Bond", "sc:city:hollywood"),
            ("Greenwood School District 50 Notice of Referendum", "sc:school:greenwood:50"),
            // Listed twice, the same amendment is one question.
            ("South Carolina Amendment 1", State)
        ], referendums.Select(r => (r.Title, r.OcdId)));
        Assert.Equal("Must a second sales tax be imposed?", referendums[1].Description);
    }

    [Fact]
    public async Task AnUnreadableSite_KeepsWhatIsStored()
    {
        var site = new Site
        {
            Elections = { Election("101", "Statewide General Election", "2099-11-03", "General") },
            ByDate = { ["11/03/2099"] = [Row("Statewide General Election", "Sheriff", "ANDERSON", "Alex Example", "Republican")] }
        };
        await EnsureAsync(site, "sc:county:anderson");

        await EnsureAsync(new Site { Down = true }, "sc:county:anderson");
        await EnsureAsync(new Site { Elections = site.Elections, ByDate = { ["11/03/2099"] = null } }, "sc:county:anderson");

        Assert.Single(Assert.Single(await StoredAsync()).Contests);
    }

    [Theory]
    [InlineData(33.98718, -81.00621, "Richland County", new[]
    {
        "sc:county:richland", "sc:circuit:5", "sc:city:columbia", "sc:city:columbia:district:3", "sc:county:richland:council:5", "sc:school:richland:1",
        "sc:school:richland:1:seat:3"
    })]
    [InlineData(34.62197, -82.5105, "Anderson County", new[]
    {
        "sc:county:anderson", "sc:circuit:10", "sc:county:anderson:council:7", "sc:school:anderson:1", "sc:school:anderson:1:seat:5"
    })]
    public async Task Addresses_AreMatchedToEveryDistrictTheyAreWellInside(double latitude, double longitude, string county, string[] expected)
    {
        var geocodio = StubHttpHandler.Returning($$"""
            {"results":[{"address_components":{"state":"SC","county":"{{county}}"},"location":{"lat":{{latitude}},"lng":{{longitude}}},"accuracy_type":"rooftop","fields":{} }]}
            """);

        var areas = (await BallotServices.Geocodio(geocodio).GetOcdIdsForAddressAsync("1 Main St, Columbia, SC 29201")).Where(LocalAreas.IsLocal);

        Assert.Equal(expected.Order(), areas.Order());
        Assert.Contains("fields=cd,stateleg&", Assert.Single(geocodio.Urls));
    }

    [Fact]
    public async Task AVagueAddress_GetsNoLocalAreas()
    {
        var geocodio = StubHttpHandler.Returning("""
            {"results":[{"address_components":{"state":"SC","county":"Richland County"},"location":{"lat":33.98718,"lng":-81.00621},"accuracy_type":"place","fields":{} }]}
            """);

        Assert.DoesNotContain((await BallotServices.Geocodio(geocodio).GetOcdIdsForAddressAsync("Columbia, SC")), LocalAreas.IsLocal);
    }

    public void Dispose() => _database.Dispose();

    private static object Election(string id, string name, string date, string kind) => new { electionId = id, electionName = name, electionDate = date + "T00:00:00", kind };

    private static string[] Row(string election, string office, string county, string name, string party, string status = "Active") =>
        [election, office, county, name, "", party, county, status];

    private static string Detail(string title, string county, string districtType, string district, string type, string text) => $"""
        <html><head><title>Referendum Detail</title><script>var x = "Back to Search";</script></head><body>
        <a class="styled-button"><span class="material-icons-outlined">arrow_back</span><text>Back to Search</text></a>
        <div><h2 class="font-bold">{title}</h2></div>
        <div class="cell pt-0 grid-x"><span class="label-min-width font-bold">Election</span><span class="text-min-width">Statewide General Election</span></div>
        <div class="cell pt-0 grid-x"><span class="label-min-width font-bold">Election Date</span><span class="text-min-width">11/3/2099</span></div>
        <div class="cell pt-0 grid-x"><span class="label-min-width font-bold">Responsible County</span><span class="text-min-width">{county}</span></div>
        <div class="cell pt-0 grid-x"><span class="label-min-width font-bold">District Type</span><span class="text-min-width">{districtType}</span></div>
        <div class="cell pt-0 grid-x"><span class="label-min-width font-bold">District</span><span class="text-min-width">{district}</span></div>
        <div class="cell pt-0 grid-x"><span class="label-min-width font-bold">Referendum Type</span><span class="text-min-width">{type}</span></div>
        <div class="cell pt-2 grid-x"><span class="label-min-width font-bold">Referendum Text</span><div style="max-width: 600px">{text}</div></div>
        <div class="cell pt-2 grid-x"><span class="label-min-width font-bold">Responses</span><div class="grid-y"><span class="text-min-width">Yes</span><span class="text-min-width">No</span></div></div>
        </body></html>
        """;

    private async Task EnsureAsync(Site site, params string[] areas) => await EnsureAsync(site, Today, areas);

    private async Task EnsureAsync(Site site, DateTime today, params string[] areas)
    {
        using var context = _database.CreateContext();
        await new LocalBallotService(context, [BallotServices.SouthCarolina(site)]).EnsureBallotAsync(areas, today);
    }

    private async Task<List<Election>> StoredAsync()
    {
        using var context = _database.CreateContext();
        return await context.Elections.AsNoTracking().Include(e => e.Contests).ThenInclude(c => c.Candidates).Include(e => e.Referendums).ToListAsync();
    }

    /// <summary>Answers like the Election Commission's candidate tracking site.</summary>
    private sealed class Site : HttpMessageHandler
    {
        public List<object> Elections { get; init; } = new();

        /// <summary>Candidate rows searched by date, with the election's name; null answers with a broken page.</summary>
        public Dictionary<string, string[][]?> ByDate { get; } = new();

        /// <summary>Candidate rows of one election, searched by its ID, which have no election column.</summary>
        public Dictionary<string, string[][]> ByElection { get; } = new();

        /// <summary>Referendum pages by ID; all of them are listed for every date.</summary>
        public Dictionary<string, string> Referendums { get; } = new();

        public bool Down { get; init; }

        private static readonly string[] Columns =
            ["Election Name", "Office", "Associated Counties", "Name on Ballot", "Running Mate", "Party", "Location of Filing", "Candidate Status"];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Down) return Answer(HttpStatusCode.InternalServerError, "<html>Error</html>");
            var url = request.RequestUri!.PathAndQuery;
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            string Field(string name) =>
                System.Text.RegularExpressions.Regex.Match(body, $"name=\"?{name}\"?[^\\n]*\\n(?:[^\\r\\n]+\\r?\\n)*\\r?\\n(.*?)\\r?\\n").Groups[1].Value;

            var elections = Elections.Select(e => JsonSerializer.SerializeToElement(e)).ToList();
            if (url.StartsWith("/Candidate/GetYearsByElectionType"))
            {
                var kind = url.Split('=')[1];
                var years = elections.Where(e => e.GetProperty("kind").GetString() == kind).Select(e => new { electionYear = int.Parse(e.GetProperty("electionDate").GetString()![..4]) });
                return Answer(HttpStatusCode.OK, JsonSerializer.Serialize(years.Distinct()));
            }
            if (url.StartsWith("/Candidate/GetElections"))
            {
                var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
                var listed = elections.Where(e => e.GetProperty("kind").GetString() == query["electionType"] && e.GetProperty("electionDate").GetString()!.StartsWith(query["year"]!)).ToList();
                // A year with none of a kind is an error.
                return listed.Count == 0 ? Answer(HttpStatusCode.InternalServerError, "<!DOCTYPE html>") : Answer(HttpStatusCode.OK, JsonSerializer.Serialize(listed));
            }
            if (url == "/Candidate/CandidateSearchDate/")
            {
                var rows = ByDate.GetValueOrDefault(Field("ElectionDate"), []);
                return rows == null ? Answer(HttpStatusCode.OK, "<html>Down for maintenance</html>") : Answer(HttpStatusCode.OK, Table(Columns, rows));
            }
            if (url == "/Candidate/CandidateSearch/")
            {
                var rows = ByElection.GetValueOrDefault(Field("ElectionId"), []);
                return Answer(HttpStatusCode.OK, Table(Columns[1..], rows.Select(r => r[1..]).ToArray()));
            }
            if (url == "/Candidate/ReferendumSearch/")
            {
                var rows = string.Concat(Referendums.Keys.Select((id, i) => $"""<tr data-index="{i}" data-key="{id}"><td class="all"><a href="ReferendumDetail?referendumId={id}">Title</a></td><td></td><td></td><td></td></tr>"""));
                return Answer(HttpStatusCode.OK, $"""<table class="display" id="gridReferendumSearch"><thead><tr><th>Title</th></tr></thead><tbody>{rows}</tbody></table>""");
            }
            if (url.StartsWith("/Candidate/ReferendumDetail"))
            {
                var id = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["referendumId"]!;
                return Answer(HttpStatusCode.OK, Referendums[id]);
            }
            return Answer(HttpStatusCode.NotFound, "");
        }

        private static string Table(string[] columns, string[][] rows)
        {
            var html = new StringBuilder("""<table class="display display responsive" data-order="[]" id="gridCandidateSearch"><thead><tr>""");
            foreach (var column in columns) html.Append($"<th class=\"all\">{column}</th>");
            html.Append("</tr></thead><tbody>");
            for (var i = 0; i < rows.Length; i++)
            {
                html.Append($"<tr data-index=\"{i}\" data-key=\"{1000 + i}\">");
                foreach (var cell in rows[i]) html.Append($"<td class=\"desktop\">{WebUtility.HtmlEncode(cell)}</td>");
                html.Append("</tr>");
            }
            return html.Append("</tbody></table>").ToString();
        }

        private static HttpResponseMessage Answer(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, body.StartsWith('[') ? "application/json" : "text/html") };
    }
}
