using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Coffeehouse.Api.DTOs;

namespace Coffeehouse.Api.Tests.Integration;

public class FavoritesIntegrationTests
{
    [Fact]
    public async Task Guests_CanBrowse_ButCannotSavePicks()
    {
        using var factory = new CoffeehouseWebApplicationFactory();
        using var guest = factory.CreateClient();

        Assert.Empty((await GetFavoritesAsync(guest))!);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.PutAsync("/api/favorites/10/100", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.DeleteAsync("/api/favorites/10")).StatusCode);
    }

    [Fact]
    public async Task VotingLists_AreSeparatePerUser()
    {
        using var factory = new CoffeehouseWebApplicationFactory();
        using var alice = await RegisterAsync(factory, "alice_fav");
        using var bob = await RegisterAsync(factory, "bob_fav");
        using var guest = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NoContent, (await alice.PutAsync("/api/favorites/10/100", null)).StatusCode);
        Assert.Empty((await GetFavoritesAsync(bob))!);
        Assert.Empty((await GetFavoritesAsync(guest))!);

        Assert.Equal(HttpStatusCode.NoContent, (await bob.PutAsync("/api/favorites/10/101", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await bob.DeleteAsync("/api/favorites/10")).StatusCode);

        Assert.Equal(100, Assert.Single((await GetFavoritesAsync(alice))!).CandidateId);
    }

    private static Task<List<FavoriteCandidateResponseDto>?> GetFavoritesAsync(HttpClient client) =>
        client.GetFromJsonAsync<List<FavoriteCandidateResponseDto>>("/api/elections/1/favorites");

    private static async Task<HttpClient> RegisterAsync(CoffeehouseWebApplicationFactory factory, string username)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Username = username,
            Password = "Password123!",
            Role = "Voter"
        });
        var auth = await response.Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }
}
