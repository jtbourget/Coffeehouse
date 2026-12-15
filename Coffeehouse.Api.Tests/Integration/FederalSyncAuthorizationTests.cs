using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Coffeehouse.Api.DTOs;

namespace Coffeehouse.Api.Tests.Integration;

public class FederalSyncAuthorizationTests
{
    [Fact]
    public async Task Sync_IsRestrictedToReviewers()
    {
        const string url = "/api/candidates/federal/sync?contestId=1&state=WI";
        using var factory = new CoffeehouseWebApplicationFactory();
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync(url, null)).StatusCode);

        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Username = "candidate_sync",
            Password = "Password123!",
            Role = "Candidate"
        });
        var auth = await response.Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(url, null)).StatusCode);
    }
}
