using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Models;
using Xunit;

namespace Coffeehouse.Api.Tests.Integration;

public class CandidateVerificationAndVideoIntegrationTests
{
    private static async Task<string> RegisterAndAuthenticateAsync(
        HttpClient client,
        string username,
        string password,
        string role)
    {
        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Username = username,
            Password = password,
            Role = role
        });
        response.EnsureSuccessStatusCode();
        var auth = await response.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(auth);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return auth.AccessToken;
    }

    private static async Task LoginAsDemoUserAsync(HttpClient client, string username, string password)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Username = username,
            Password = password
        });
        response.EnsureSuccessStatusCode();
        var auth = await response.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(auth);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
    }

    [Fact]
    public async Task FullCandidateVerificationAndTikTokVideoUploadWorkflow_EnforcesOwnershipAndVerification()
    {
        using var factory = new CoffeehouseWebApplicationFactory();
        using var voterClient = factory.CreateClient();
        using var ownerClient = factory.CreateClient();
        using var otherCandidateClient = factory.CreateClient();
        using var reviewerClient = factory.CreateClient();

        await RegisterAndAuthenticateAsync(voterClient, "voter_user", "Password123!", "Voter");
        await RegisterAndAuthenticateAsync(ownerClient, "cand_owner", "Password123!", "Candidate");
        await RegisterAndAuthenticateAsync(otherCandidateClient, "cand_other", "Password123!", "Candidate");
        await LoginAsDemoUserAsync(
            reviewerClient,
            CoffeehouseWebApplicationFactory.TestReviewerUsername,
            CoffeehouseWebApplicationFactory.TestReviewerPassword);

        // 1. Voter cannot create candidate profiles
        var voterCreate = await voterClient.PostAsJsonAsync("/api/candidateprofiles", new SaveCandidateProfileRequestDto
        {
            OcdId = "ocd-division/country:us/state:wi/test",
            Name = "Unauthorized Voter Profile"
        });
        Assert.Equal(HttpStatusCode.Forbidden, voterCreate.StatusCode);

        // 2. Owner creates a candidate profile (starts Unverified, owned by cand_owner)
        var createResp = await ownerClient.PostAsJsonAsync("/api/candidateprofiles", new SaveCandidateProfileRequestDto
        {
            OcdId = "ocd-division/country:us/state:wi/governor-test",
            Name = "Jane Candidate",
            Bio = "Initial draft bio",
            WebsiteUrl = "https://janecandidate.example.com"
        });
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<CandidateProfileResponseDto>();
        Assert.NotNull(created);
        Assert.Equal("cand_owner", created!.OwnerUsername);
        Assert.False(created.IsVerified);
        Assert.Equal(VerificationStatuses.Unverified, created.VerificationStatus);

        // 3. Unverified candidate cannot edit profile or upload videos yet
        var unverifiedEdit = await ownerClient.PutAsJsonAsync($"/api/candidateprofiles/{created.Id}", new SaveCandidateProfileRequestDto
        {
            OcdId = created.OcdId,
            Name = "Jane Edited Too Early",
            Bio = "Should be forbidden"
        });
        Assert.Equal(HttpStatusCode.Forbidden, unverifiedEdit.StatusCode);

        var unverifiedVideo = await ownerClient.PostAsJsonAsync($"/api/candidateprofiles/{created.Id}/videos", new SaveVideoRequestDto
        {
            Title = "Early Video",
            VideoUrl = "https://example.com/early.mp4"
        });
        Assert.Equal(HttpStatusCode.Forbidden, unverifiedVideo.StatusCode);

        // 4. Owner submits verification request -> status becomes Pending
        var verifyReqResp = await ownerClient.PostAsJsonAsync($"/api/candidateprofiles/{created.Id}/verification-request", new RequestVerificationDto
        {
            VerificationEmail = "jane@campaign.example.com",
            VerificationFilingId = "FEC-2028-WI-999",
            VerificationNotes = "Official filing attached"
        });
        Assert.Equal(HttpStatusCode.OK, verifyReqResp.StatusCode);
        var pendingProfile = await verifyReqResp.Content.ReadFromJsonAsync<CandidateProfileResponseDto>();
        Assert.NotNull(pendingProfile);
        Assert.Equal(VerificationStatuses.Pending, pendingProfile!.VerificationStatus);
        Assert.False(pendingProfile.IsVerified);
        // The filing ID isn't on the FEC's or any stored ballot, and the reviewer is told so.
        Assert.False(pendingProfile.OfficialRecordMatched);
        Assert.NotNull(pendingProfile.OfficialRecordSummary);

        // 4a. The submitted email and filing ID are private: only the owner and reviewers see them
        using var guestClient = factory.CreateClient();
        foreach (var (client, shown) in new[] { (guestClient, false), (otherCandidateClient, false), (ownerClient, true), (reviewerClient, true) })
        {
            var seen = await client.GetFromJsonAsync<CandidateProfileResponseDto>($"/api/candidateprofiles/{created.Id}");
            Assert.True(seen!.IsClaimed);
            Assert.Equal(shown ? "jane@campaign.example.com" : null, seen.VerificationEmail);
            Assert.Equal(shown ? "cand_owner" : null, seen.OwnerUsername);
            var listed = await client.GetFromJsonAsync<List<CandidateProfileResponseDto>>("/api/candidateprofiles");
            Assert.Equal(shown ? "FEC-2028-WI-999" : null, listed!.Single(p => p.Id == created.Id).VerificationFilingId);
        }

        // 4b. Only reviewers get the queue of requests waiting for review
        Assert.Equal(HttpStatusCode.Forbidden, (await ownerClient.GetAsync("/api/candidateprofiles/pending")).StatusCode);
        var queue = await reviewerClient.GetFromJsonAsync<List<CandidateProfileResponseDto>>("/api/candidateprofiles/pending");
        Assert.Equal(created.Id, Assert.Single(queue!).Id);

        // 5. Candidate cannot self-approve verification
        var selfApprove = await ownerClient.PostAsJsonAsync($"/api/candidateprofiles/{created.Id}/verify", new ReviewVerificationDto
        {
            Approve = true,
            Notes = "Self approved"
        });
        Assert.Equal(HttpStatusCode.Forbidden, selfApprove.StatusCode);

        // 6. Reviewer (instructor) approves verification
        var approveResp = await reviewerClient.PostAsJsonAsync($"/api/candidateprofiles/{created.Id}/verify", new ReviewVerificationDto
        {
            Approve = true,
            Notes = "Verified against filing database"
        });
        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);
        var verifiedProfile = await approveResp.Content.ReadFromJsonAsync<CandidateProfileResponseDto>();
        Assert.NotNull(verifiedProfile);
        Assert.True(verifiedProfile!.IsVerified);
        Assert.Equal(VerificationStatuses.Verified, verifiedProfile.VerificationStatus);
        Assert.Equal("instructor", verifiedProfile.VerifiedBy);

        // 7. Verified owner can now edit their profile, but not move the badge to another name
        var verifiedEdit = await ownerClient.PutAsJsonAsync($"/api/candidateprofiles/{created.Id}", new SaveCandidateProfileRequestDto
        {
            OcdId = created.OcdId,
            Name = "Jane Candidate",
            Bio = "Updated official platform bio",
            WebsiteUrl = "https://janecandidate.example.com"
        });
        Assert.Equal(HttpStatusCode.NoContent, verifiedEdit.StatusCode);

        var renamed = await ownerClient.PutAsJsonAsync($"/api/candidateprofiles/{created.Id}", new SaveCandidateProfileRequestDto
        {
            OcdId = created.OcdId,
            Name = "Someone Famous"
        });
        Assert.Equal(HttpStatusCode.Forbidden, renamed.StatusCode);

        // 8. A different candidate account cannot edit or upload videos to Jane's verified profile
        var otherEdit = await otherCandidateClient.PutAsJsonAsync($"/api/candidateprofiles/{created.Id}", new SaveCandidateProfileRequestDto
        {
            OcdId = created.OcdId,
            Name = "Hijacked Name"
        });
        Assert.Equal(HttpStatusCode.Forbidden, otherEdit.StatusCode);

        var otherVideo = await otherCandidateClient.PostAsJsonAsync($"/api/candidateprofiles/{created.Id}/videos", new SaveVideoRequestDto
        {
            Title = "Unauthorized Clip",
            VideoUrl = "https://example.com/bad.mp4"
        });
        Assert.Equal(HttpStatusCode.Forbidden, otherVideo.StatusCode);

        // 9. Verified owner uploads an .mp4 clip and static file middleware serves it back
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("Campaign Town Hall Clip"), "title");
        var fakeMp4Bytes = new byte[] { 0x00, 0x00, 0x00, 0x18, 0x66, 0x74, 0x79, 0x70, 0x6D, 0x70, 0x34, 0x32 };
        var fileContent = new ByteArrayContent(fakeMp4Bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
        form.Add(fileContent, "file", "townhall.mp4");

        var uploadResp = await ownerClient.PostAsync($"/api/candidateprofiles/{created.Id}/videos/upload", form);
        Assert.Equal(HttpStatusCode.OK, uploadResp.StatusCode);
        var uploadedVideo = await uploadResp.Content.ReadFromJsonAsync<VideoResponseDto>();
        Assert.NotNull(uploadedVideo);
        Assert.Equal("Campaign Town Hall Clip", uploadedVideo!.Title);
        Assert.StartsWith("/videos/", uploadedVideo.VideoUrl);
        factory.TrackCreatedVideoUrl(uploadedVideo.VideoUrl);

        // 10. Static file endpoint serves the uploaded MP4
        using var publicClient = factory.CreateClient();
        var staticResp = await publicClient.GetAsync(uploadedVideo.VideoUrl);
        Assert.Equal(HttpStatusCode.OK, staticResp.StatusCode);
        Assert.Equal("video/mp4", staticResp.Content.Headers.ContentType?.MediaType);
        var streamedBytes = await staticResp.Content.ReadAsByteArrayAsync();
        Assert.Equal(fakeMp4Bytes, streamedBytes);

        // 11. Deleting a candidate profile is forbidden for both owner and reviewer
        var ownerDelete = await ownerClient.DeleteAsync($"/api/candidateprofiles/{created.Id}");
        var reviewerDelete = await reviewerClient.DeleteAsync($"/api/candidateprofiles/{created.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, ownerDelete.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, reviewerDelete.StatusCode);
    }
}
