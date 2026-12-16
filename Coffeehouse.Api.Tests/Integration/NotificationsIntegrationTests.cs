using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Infrastructure;
using Coffeehouse.Api.Models;
using Xunit;

namespace Coffeehouse.Api.Tests.Integration;

public class NotificationsIntegrationTests
{
    [Fact]
    public async Task Notifications_ReflectUpcomingElection_NewlyVerifiedBallotCandidate_AndReadAcknowledgements()
    {
        using var factory = new CoffeehouseWebApplicationFactory();
        using var voterClient = factory.CreateClient();
        using var candidateClient = factory.CreateClient();
        using var reviewerClient = factory.CreateClient();

        // Seed an upcoming election for Wisconsin with a candidate
        factory.ElectionRepository.SetElections(new List<Election>
        {
            new()
            {
                Id = 1,
                Name = "Wisconsin Judicial Election",
                ElectionDate = DateTime.UtcNow.Date.AddDays(10),
                Contests = new List<Contest>
                {
                    new()
                    {
                        Id = 11,
                        OfficeName = "Justice of the Supreme Court",
                        OcdId = "ocd-division/country:us/state:wi",
                        Candidates = new List<Candidate>
                        {
                            new() { Id = 101, ContestId = 11, Name = "Judge Test" }
                        }
                    }
                }
            }
        });

        // Register voter, register candidate, login reviewer
        var voterReg = await voterClient.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Username = "voter_notif",
            Password = "Password123!",
            Role = "Voter"
        });
        var voterAuth = await voterReg.Content.ReadFromJsonAsync<LoginResponse>();
        voterClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", voterAuth!.AccessToken);

        await voterClient.PutAsJsonAsync("/api/voterprofile/address", new SaveAddressRequestDto
        {
            Street = "2 E Main St",
            City = "Madison",
            State = "WI",
            ZipCode = "53703"
        });

        var candReg = await candidateClient.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Username = "cand_notif",
            Password = "Password123!",
            Role = "Candidate"
        });
        var candAuth = await candReg.Content.ReadFromJsonAsync<LoginResponse>();
        candidateClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", candAuth!.AccessToken);

        var revLogin = await reviewerClient.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Username = CoffeehouseWebApplicationFactory.TestReviewerUsername,
            Password = CoffeehouseWebApplicationFactory.TestReviewerPassword
        });
        var revAuth = await revLogin.Content.ReadFromJsonAsync<LoginResponse>();
        reviewerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", revAuth!.AccessToken);

        // 1. Before verification, voter sees upcoming election notification
        var initialFeed = await voterClient.GetFromJsonAsync<NotificationFeedResponseDto>("/api/notifications");
        Assert.NotNull(initialFeed);
        Assert.Equal(1, initialFeed!.UnreadCount);
        Assert.Contains(initialFeed.Notifications, n => n.Type == NotificationTypes.UpcomingElection);

        // 2. Candidate creates profile, requests verification, reviewer approves
        var createResp = await candidateClient.PostAsJsonAsync("/api/candidateprofiles", new SaveCandidateProfileRequestDto
        {
            OcdId = "ocd-division/country:us/state:wi",
            Name = "Judge Test",
            Bio = "Judicial candidate"
        });
        var created = await createResp.Content.ReadFromJsonAsync<CandidateProfileResponseDto>();

        await candidateClient.PostAsJsonAsync($"/api/candidateprofiles/{created!.Id}/verification-request", new RequestVerificationDto
        {
            VerificationEmail = "judge@campaign.example.com",
            VerificationFilingId = "WI-2027-777"
        });

        var approveResp = await reviewerClient.PostAsJsonAsync($"/api/candidateprofiles/{created.Id}/verify", new ReviewVerificationDto
        {
            Approve = true,
            Notes = "Confirmed"
        });
        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);

        // 3. Voter now receives BOTH the upcoming election and newly verified ballot candidate alerts
        var updatedFeed = await voterClient.GetFromJsonAsync<NotificationFeedResponseDto>("/api/notifications");
        Assert.NotNull(updatedFeed);
        Assert.Equal(2, updatedFeed!.UnreadCount);
        var candidateVerifiedNotif = Assert.Single(updatedFeed.Notifications, n => n.Type == NotificationTypes.CandidateVerified);
        Assert.Contains("Judge Test", candidateVerifiedNotif.Title);

        // 4. Mark single notification read -> UnreadCount drops to 1
        var markOne = await voterClient.PostAsync($"/api/notifications/{candidateVerifiedNotif.Id}/read", null);
        Assert.Equal(HttpStatusCode.NoContent, markOne.StatusCode);

        var afterOneRead = await voterClient.GetFromJsonAsync<NotificationFeedResponseDto>("/api/notifications");
        Assert.Equal(1, afterOneRead!.UnreadCount);

        // 5. Mark all read -> UnreadCount drops to 0
        var markAll = await voterClient.PostAsync("/api/notifications/read-all", null);
        Assert.Equal(HttpStatusCode.NoContent, markAll.StatusCode);

        var afterAllRead = await voterClient.GetFromJsonAsync<NotificationFeedResponseDto>("/api/notifications");
        Assert.Equal(0, afterAllRead!.UnreadCount);
    }

    [Fact]
    public async Task Guests_GetAlertsForTheAddressOnTheirOwnDevice()
    {
        using var factory = new CoffeehouseWebApplicationFactory();
        factory.ElectionRepository.SetElections(new[] { ("Wisconsin", 1), ("Ohio", 2) }.Select(s => new Election
        {
            Id = s.Item2,
            Name = $"{s.Item1} General Election",
            ElectionDate = DateTime.UtcNow.Date.AddDays(10)
        }));
        using var madison = factory.CreateClient();
        using var columbus = factory.CreateClient();
        madison.DefaultRequestHeaders.Add(DeviceAddress.HeaderName, Header("Madison", "WI"));
        columbus.DefaultRequestHeaders.Add(DeviceAddress.HeaderName, Header("Columbus", "OH"));

        var madisonFeed = await madison.GetFromJsonAsync<NotificationFeedResponseDto>("/api/notifications");
        var columbusFeed = await columbus.GetFromJsonAsync<NotificationFeedResponseDto>("/api/notifications");

        Assert.Contains("Wisconsin", Assert.Single(madisonFeed!.Notifications).Title);
        Assert.Contains("Ohio", Assert.Single(columbusFeed!.Notifications).Title);
    }

    [Fact]
    public async Task Guests_CannotMarkAlertsReadForOtherGuests()
    {
        using var factory = new CoffeehouseWebApplicationFactory();
        factory.ElectionRepository.SetElections(new[]
        {
            new Election { Id = 1, Name = "Wisconsin General Election", ElectionDate = DateTime.UtcNow.Date.AddDays(10) }
        });
        using var first = factory.CreateClient();
        using var second = factory.CreateClient();
        var alert = Assert.Single((await first.GetFromJsonAsync<NotificationFeedResponseDto>("/api/notifications"))!.Notifications);

        await first.PostAsync($"/api/notifications/{alert.Id}/read", null);
        await first.PostAsync("/api/notifications/read-all", null);

        var feed = await second.GetFromJsonAsync<NotificationFeedResponseDto>("/api/notifications");
        Assert.Equal(1, feed!.UnreadCount);
    }

    private static string Header(string city, string state) => Uri.EscapeDataString(
        JsonSerializer.Serialize(new { Street = "1 Main St", City = city, State = state, ZipCode = "00000" }));
}
