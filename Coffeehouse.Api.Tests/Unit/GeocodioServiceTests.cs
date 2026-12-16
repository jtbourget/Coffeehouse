using System.Net;
using Coffeehouse.Api.Services;

namespace Coffeehouse.Api.Tests.Unit;

public class GeocodioServiceTests
{
    [Theory]
    [InlineData("2 E Main St, Madison, WI 53703", "WI")]
    [InlineData("400 La Crosse St, La Crosse, WI 54601", "WI")]
    [InlineData("335 S Broadway, De Pere, Wisconsin 54115", "WI")]
    [InlineData("1 Washington Ave, Albany, New York 12210", "NY")]
    [InlineData("400 La Crosse St, La Crosse, WI 54601, USA", "WI")]
    [InlineData("400 La Crosse St La Crosse WI 54601", "WI")]
    [InlineData("Unknown place", "")]
    [InlineData("", "")]
    public void ExtractStateFromAddress_FindsTheState(string address, string expected)
    {
        Assert.Equal(expected, GeocodioService.ExtractStateFromAddress(address));
    }

    [Fact]
    public async Task WithoutApiKey_ReturnsCountryAndState_WithoutCallingTheApi()
    {
        var handler = StubHttpHandler.Returning(StubHttpHandler.EmptyResults);

        var ids = await BallotServices.Geocodio(handler, apiKey: null).GetOcdIdsForAddressAsync("2 E Main St, Madison, WI 53703");

        Assert.Equal(new[] { "ocd-division/country:us", "ocd-division/country:us/state:wi" }, ids);
        Assert.Empty(handler.Urls);
    }

    [Fact]
    public async Task ResolvesDistricts_PreferringSuppliedOcdIds()
    {
        var handler = StubHttpHandler.Returning("""
            {"results":[{"address_components":{"state":"WI"},"fields":{
              "congressional_districts":[{"district_number":2}],
              "state_legislative_districts":{
                "house":[{"district_number":"76","ocd_id":"ocd-division/country:us/state:wi/sldl:76"}],
                "senate":[{"district_number":"26"}]}}}]}
            """);

        var ids = await BallotServices.Geocodio(handler).GetOcdIdsForAddressAsync("2 E Main St, Madison, WI 53703");

        Assert.Equal(new[]
        {
            "ocd-division/country:us",
            "ocd-division/country:us/state:wi",
            "ocd-division/country:us/state:wi/cd:2",
            "ocd-division/country:us/state:wi/sldl:76",
            "ocd-division/country:us/state:wi/sldu:26"
        }, ids);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "{}")]
    [InlineData(HttpStatusCode.OK, "not json")]
    public async Task ApiFailure_FallsBackToCountryAndState(HttpStatusCode status, string body)
    {
        var ids = await BallotServices.Geocodio(StubHttpHandler.Returning(body, status))
            .GetOcdIdsForAddressAsync("2 E Main St, Madison, WI 53703");

        Assert.Equal(new[] { "ocd-division/country:us", "ocd-division/country:us/state:wi" }, ids);
    }

    [Fact]
    public async Task RepeatLookups_UseTheSavedAnswer_PerAddress()
    {
        var handler = StubHttpHandler.Returning("""
            {"results":[{"address_components":{"state":"WI"},"fields":{"congressional_districts":[{"district_number":2}]}}]}
            """);
        var service = BallotServices.Geocodio(handler);

        var first = await service.GetOcdIdsForAddressAsync("2 E Main St, Madison, WI 53703");
        var expected = first.ToList();
        first.Clear(); // A caller changing its list must not affect later lookups.
        var second = await service.GetOcdIdsForAddressAsync("2 e main st, Madison, WI 53703 ");

        Assert.Equal(expected, second);
        Assert.Single(handler.Urls);

        await service.GetOcdIdsForAddressAsync("3 E Main St, Madison, WI 53703");
        Assert.Equal(2, handler.Urls.Count);
    }

    [Fact]
    public async Task FailedLookups_AreTriedAgain()
    {
        var handler = StubHttpHandler.Returning("{}", HttpStatusCode.TooManyRequests);
        var service = BallotServices.Geocodio(handler);

        await service.GetOcdIdsForAddressAsync("2 E Main St, Madison, WI 53703");
        await service.GetOcdIdsForAddressAsync("2 E Main St, Madison, WI 53703");

        Assert.Equal(2, handler.Urls.Count);
    }
}
