using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Coffeehouse.Api.Services;
using Coffeehouse.Api.Tests.Unit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Coffeehouse.Api.Tests.Integration;

/// <summary>
/// Google refuses a key when billing is off on its Cloud project. Addresses must still be enterable then, so the API
/// looks the typed address up with Geocodio instead.
/// </summary>
public class AddressLookupFallbackTests
{
    private const string Refused = """{"error":{"code":403,"message":"The caller does not have permission","status":"PERMISSION_DENIED"}}""";

    // A shortened copy of a real Geocodio answer, with a made-up address.
    private const string GeocodioAnswer = """
        {"results":[
          {"address_components":{"number":"123","formatted_street":"N Main St","city":"Madison","county":"Dane County","state":"WI","zip":"53703"},
           "accuracy":1,"accuracy_type":"rooftop"},
          {"address_components":{"number":"123","formatted_street":"N Main St","city":"Madison","state":"WI","zip":"53703"},
           "accuracy":0.9,"accuracy_type":"range_interpolation"},
          {"address_components":{"number":"123","formatted_street":"Lakewood Rd","city":"Madison","state":"ME","zip":"04950"},
           "accuracy":0.88,"accuracy_type":"range_interpolation"},
          {"address_components":{"city":"Madison","state":"WI","zip":"53703"},"accuracy":0.6,"accuracy_type":"place"}
        ]}
        """;

    private sealed record Suggestion(string PlaceId, string Description, string MainText, string SecondaryText);
    private sealed record Address(string Street, string City, string State, string ZipCode);

    private static (HttpClient Client, IDisposable Factory) Start(StubHttpHandler google, StubHttpHandler geocodio, string? geocodioKey = "test-key")
    {
        var baseFactory = new CoffeehouseWebApplicationFactory();
        var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("GooglePlacesApiKey", "test-key");
            builder.UseSetting("GeocodioApiKey", geocodioKey ?? "");
            builder.ConfigureServices(s =>
            {
                s.AddHttpClient<GooglePlacesService>().ConfigurePrimaryHttpMessageHandler(() => google);
                s.AddHttpClient<GeocodioService>().ConfigurePrimaryHttpMessageHandler(() => geocodio);
            });
        });
        return (factory.CreateClient(), new Both(factory, baseFactory));
    }

    [Fact]
    public async Task WhenGoogleRefusesTheKey_TheTypedAddressIsFoundWithGeocodio_AndCanBePicked()
    {
        var google = StubHttpHandler.Returning(Refused, HttpStatusCode.Forbidden);
        var geocodio = StubHttpHandler.Returning(GeocodioAnswer);
        var (client, factory) = Start(google, geocodio);
        using var _ = factory;

        var response = await client.GetAsync("/api/places/autocomplete?query=" + Uri.EscapeDataString("123 n main st madison wi"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var suggestion = Assert.Single((await response.Content.ReadFromJsonAsync<List<Suggestion>>())!);
        Assert.Equal("123 N Main St, Madison, WI 53703", suggestion.Description);
        Assert.Equal("123 N Main St", suggestion.MainText);
        Assert.Equal("Madison, WI 53703", suggestion.SecondaryText);
        Assert.Contains("q=123%20n%20main%20st%20madison%20wi", Assert.Single(geocodio.Urls));

        // Picking it fills in the address without asking Google or Geocodio again.
        var details = await client.GetFromJsonAsync<Address>("/api/places/details/" + Uri.EscapeDataString(suggestion.PlaceId));
        Assert.Equal(new Address("123 N Main St", "Madison", "WI", "53703"), details);
        Assert.Single(google.Urls);
        Assert.Single(geocodio.Urls);
    }

    [Fact]
    public async Task AfterARefusal_GoogleIsLeftAloneForAWhile()
    {
        var google = StubHttpHandler.Returning(Refused, HttpStatusCode.Forbidden);
        var (client, factory) = Start(google, StubHttpHandler.Returning(GeocodioAnswer));
        using var _ = factory;

        foreach (var typed in new[] { "123 n main", "123 n main st", "123 n main st madison" })
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/places/autocomplete?query=" + Uri.EscapeDataString(typed))).StatusCode);
        }

        Assert.Single(google.Urls);
    }

    [Theory]
    [InlineData("123", "test-key")]          // not a full address yet: Geocodio isn't asked
    [InlineData("Main Street", "test-key")]  // no house number
    [InlineData("123 n main st madison wi", null)] // no Geocodio key either
    public async Task WhenNothingCanBeFound_TheAppIsToldToTypeTheFullAddress(string typed, string? geocodioKey)
    {
        var geocodio = StubHttpHandler.Returning(GeocodioAnswer);
        var (client, factory) = Start(StubHttpHandler.Returning(Refused, HttpStatusCode.Forbidden), geocodio, geocodioKey);
        using var _ = factory;

        var response = await client.GetAsync("/api/places/autocomplete?query=" + Uri.EscapeDataString(typed));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("Type your full street address", problem!.Detail);
        Assert.Empty(geocodio.Urls);
    }

    [Fact]
    public async Task WhenGoogleWorks_GeocodioIsNotAsked()
    {
        var google = StubHttpHandler.Returning("""
            {"suggestions":[{"placePrediction":{"placeId":"abc","text":{"text":"123 N Main St, Madison, WI, USA"},
              "structuredFormat":{"mainText":{"text":"123 N Main St"},"secondaryText":{"text":"Madison, WI, USA"}}}}]}
            """);
        var geocodio = StubHttpHandler.Returning(GeocodioAnswer);
        var (client, factory) = Start(google, geocodio);
        using var _ = factory;

        var suggestions = await client.GetFromJsonAsync<List<Suggestion>>("/api/places/autocomplete?query=123%20n%20main%20st");

        Assert.Equal("abc", Assert.Single(suggestions!).PlaceId);
        Assert.Empty(geocodio.Urls);
    }

    [Fact]
    public async Task ADamagedAddressSuggestion_IsRefused()
    {
        var google = StubHttpHandler.Returning(Refused, HttpStatusCode.Forbidden);
        var (client, factory) = Start(google, StubHttpHandler.Returning(GeocodioAnswer));
        using var _ = factory;

        var response = await client.GetAsync("/api/places/details/" + Uri.EscapeDataString("address:not-an-address"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(google.Urls);
    }

    [Fact]
    public async Task WhenGoogleCantGiveDetails_TheAppIsToldWhy()
    {
        var (client, factory) = Start(StubHttpHandler.Returning(Refused, HttpStatusCode.Forbidden), StubHttpHandler.Returning(GeocodioAnswer));
        using var _ = factory;

        var response = await client.GetAsync("/api/places/details/SomeGooglePlace");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("typing it in full", (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
    }

    [Theory]
    [InlineData("2 e main st madison", "2", "Main St", true)]
    [InlineData("2 e main st madison", "2", "Lakewood Rd", false)]
    [InlineData("2 e main st madison", "12", "E Main St", false)]
    [InlineData("1600 Pennsylvania Ave", "1600", "Pennsylvania Ave NW", true)]
    public void OnlyTheTypedNumberAndStreetAreOffered(string typed, string number, string street, bool offered) =>
        Assert.Equal(offered, GeocodioService.MatchesTyped(typed, number, street));

    [Theory]
    [InlineData("123 Main", true)]
    [InlineData("123 n main st, madison wi", true)]
    [InlineData("123", false)]
    [InlineData("Main Street", false)]
    [InlineData("12 3", false)]
    public void OnlyTextWithAHouseNumberAndStreetIsLookedUp(string text, bool lookedUp) =>
        Assert.Equal(lookedUp, GeocodioService.LooksLikeStreetAddress(text));

    private sealed class Both(IDisposable a, IDisposable b) : IDisposable
    {
        public void Dispose() { a.Dispose(); b.Dispose(); }
    }
}
