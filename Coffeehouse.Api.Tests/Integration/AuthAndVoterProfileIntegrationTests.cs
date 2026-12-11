using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Coffeehouse.Api.Controllers;
using Coffeehouse.Api.DTOs;
using Xunit;

namespace Coffeehouse.Api.Tests.Integration;

public class AuthAndVoterProfileIntegrationTests
{
    [Fact]
    public async Task Register_Login_And_VoterProfile_AddressFlow_IsScopedPerUser()
    {
        using var factory = new CoffeehouseWebApplicationFactory();
        using var aliceClient = factory.CreateClient();
        using var bobClient = factory.CreateClient();

        // 1. Register Alice as Voter
        var aliceRegister = await aliceClient.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Username = "alice_voter",
            Password = "Password123!",
            Role = "Voter"
        });
        Assert.Equal(HttpStatusCode.OK, aliceRegister.StatusCode);
        var aliceAuth = await aliceRegister.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(aliceAuth);
        Assert.Equal("alice_voter", aliceAuth!.Username);
        Assert.Equal("Voter", aliceAuth.Role);
        Assert.False(string.IsNullOrWhiteSpace(aliceAuth.AccessToken));

        // 2. Register Bob as Voter
        var bobRegister = await bobClient.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Username = "bob_voter",
            Password = "Password123!",
            Role = "Voter"
        });
        Assert.Equal(HttpStatusCode.OK, bobRegister.StatusCode);
        var bobAuth = await bobRegister.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(bobAuth);

        aliceClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", aliceAuth.AccessToken);
        bobClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bobAuth!.AccessToken);

        // 3. Alice updates her voter profile address
        var aliceSaveResponse = await aliceClient.PutAsJsonAsync("/api/voterprofile/address", new SaveAddressRequestDto
        {
            Street = "123 Capitol Square",
            City = "Madison",
            State = "WI",
            ZipCode = "53703"
        });
        Assert.Equal(HttpStatusCode.OK, aliceSaveResponse.StatusCode);

        // 4. Bob saves a different address via /api/address
        var bobSaveResponse = await bobClient.PutAsJsonAsync("/api/address", new SaveAddressRequestDto
        {
            Street = "456 Lakeside Dr",
            City = "Milwaukee",
            State = "WI",
            ZipCode = "53202"
        });
        Assert.Equal(HttpStatusCode.OK, bobSaveResponse.StatusCode);

        // 5. Alice's voter profile returns Madison; Bob's returns Milwaukee
        var aliceProfile = await aliceClient.GetFromJsonAsync<VoterProfileDto>("/api/voterprofile");
        var bobProfile = await bobClient.GetFromJsonAsync<VoterProfileDto>("/api/voterprofile");

        Assert.NotNull(aliceProfile?.Address);
        Assert.Equal("alice_voter", aliceProfile!.Username);
        Assert.Equal("Madison", aliceProfile.Address!.City);

        Assert.NotNull(bobProfile?.Address);
        Assert.Equal("bob_voter", bobProfile!.Username);
        Assert.Equal("Milwaukee", bobProfile.Address!.City);
    }

    [Fact]
    public async Task Register_RejectsReviewerRole_AndDuplicateUsername()
    {
        using var factory = new CoffeehouseWebApplicationFactory();
        using var client = factory.CreateClient();

        var reviewerAttempt = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Username = "sneaky_reviewer",
            Password = "Password123!",
            Role = "Reviewer"
        });
        Assert.Equal(HttpStatusCode.BadRequest, reviewerAttempt.StatusCode);

        var firstCandidate = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Username = "candidate_one",
            Password = "Password123!",
            Role = "Candidate"
        });
        Assert.Equal(HttpStatusCode.OK, firstCandidate.StatusCode);

        var duplicateCandidate = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Username = "CANDIDATE_ONE",
            Password = "Password123!",
            Role = "Candidate"
        });
        Assert.Equal(HttpStatusCode.BadRequest, duplicateCandidate.StatusCode);
    }

    [Fact]
    public async Task AuthMe_And_VoterProfile_RequireAuthentication()
    {
        using var factory = new CoffeehouseWebApplicationFactory();
        using var anonClient = factory.CreateClient();

        var meResponse = await anonClient.GetAsync("/api/auth/me");
        var profileResponse = await anonClient.GetAsync("/api/voterprofile");

        Assert.Equal(HttpStatusCode.Unauthorized, meResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, profileResponse.StatusCode);
    }

    [Fact]
    public async Task AnonymousAddress_ReturnsNotFoundInitially_ThenSavesAndReturnsAddress()
    {
        using var factory = new CoffeehouseWebApplicationFactory();
        using var anonClient = factory.CreateClient();

        var initialGet = await anonClient.GetAsync("/api/address");
        Assert.Equal(HttpStatusCode.NotFound, initialGet.StatusCode);

        var saveResponse = await anonClient.PostAsJsonAsync("/api/address", new SaveAddressRequestDto
        {
            Street = "1600 Pennsylvania Ave",
            City = "Washington",
            State = "DC",
            ZipCode = "20500"
        });
        Assert.Equal(HttpStatusCode.OK, saveResponse.StatusCode);

        var afterSave = await anonClient.GetFromJsonAsync<AddressResponseDto>("/api/address");
        Assert.NotNull(afterSave);
        Assert.Equal("Washington", afterSave!.City);
    }
}
