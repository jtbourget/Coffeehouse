using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Repositories;
using Coffeehouse.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Coffeehouse.Api.Tests.Unit;

public class CandidateProfileServiceTests
{
    private readonly Mock<ICandidateProfileRepository> _repositoryMock = new();
    private readonly Mock<ICandidateRecords> _recordsMock = new();
    private readonly CandidateProfileMapper _mapper = new();
    private readonly CandidateProfileService _service;

    public CandidateProfileServiceTests()
    {
        _recordsMock
            .Setup(r => r.CheckAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(new RecordCheck(true, "FEC record H8WI02123: DOE, JANE, House WI-02."));
        _repositoryMock.Setup(r => r.GetAllProfilesAsync(It.IsAny<string?>())).ReturnsAsync(Array.Empty<CandidateProfile>());
        _service = new CandidateProfileService(
            _repositoryMock.Object,
            _mapper,
            _recordsMock.Object,
            NullLogger<CandidateProfileService>.Instance);
    }

    private static CandidateProfile Profile(string status, string? owner = "jane", int id = 5) => new()
    {
        Id = id,
        Name = "Jane Doe",
        OcdId = "ocd-division/country:us/state:wi/cd:2",
        OwnerUsername = owner,
        IsVerified = status == VerificationStatuses.Verified,
        VerificationStatus = status,
        VerificationEmail = "jane@janedoe.org",
        VerificationFilingId = "H8WI02123",
        VerificationNotes = "Call the campaign office.",
        VerifiedBy = status == VerificationStatuses.Verified ? "instructor" : null,
        OfficialRecordMatched = true,
        OfficialRecordSummary = "FEC record H8WI02123: DOE, JANE, House WI-02."
    };

    [Theory]
    [InlineData(null, false, false)]
    [InlineData("someone_else", false, false)]
    [InlineData("JANE", false, true)]
    [InlineData("instructor", true, true)]
    public async Task PrivateDetails_AreOnlyShownToTheOwnerAndReviewers(string? viewer, bool isReviewer, bool shown)
    {
        _repositoryMock.Setup(r => r.GetProfileAsync(5)).ReturnsAsync(Profile(VerificationStatuses.Verified));
        _repositoryMock.Setup(r => r.GetAllProfilesAsync(null)).ReturnsAsync(new[] { Profile(VerificationStatuses.Verified) });

        var one = await _service.GetProfileAsync(5, viewer, isReviewer);
        var listed = Assert.Single(await _service.GetAllProfilesAsync(null, viewer, isReviewer));

        foreach (var dto in new[] { one!, listed })
        {
            Assert.True(dto.IsVerified);
            Assert.True(dto.IsClaimed);
            Assert.Equal(shown, dto.OwnerUsername != null);
            Assert.Equal(shown, dto.VerificationEmail != null);
            Assert.Equal(shown, dto.VerificationFilingId != null);
            Assert.Equal(shown, dto.VerificationNotes != null);
            Assert.Equal(shown, dto.VerifiedBy != null);
            Assert.Equal(shown, dto.OfficialRecordSummary != null);
        }
    }

    [Theory]
    [InlineData("Janet Doe", "ocd-division/country:us/state:wi/cd:2")]
    [InlineData("Jane Doe", "ocd-division/country:us/state:wi/cd:3")]
    public async Task UpdateProfileAsync_VerifiedOwnerCannotMoveTheBadgeToAnotherNameOrRace(string name, string ocdId)
    {
        _repositoryMock.Setup(r => r.GetProfileAsync(5)).ReturnsAsync(Profile(VerificationStatuses.Verified));
        _repositoryMock.Setup(r => r.UpdateProfileAsync(5, It.IsAny<CandidateProfile>())).ReturnsAsync(true);
        var request = new SaveCandidateProfileRequestDto { Name = name, OcdId = ocdId };

        var byOwner = await _service.UpdateProfileAsync(5, request, "jane");
        var byReviewer = await _service.UpdateProfileAsync(5, request, "instructor", isReviewer: true);

        Assert.Equal(ServiceOutcomeStatus.Forbidden, byOwner.Status);
        Assert.Equal(ServiceOutcomeStatus.Success, byReviewer.Status);
        _repositoryMock.Verify(r => r.UpdateProfileAsync(5, It.IsAny<CandidateProfile>()), Times.Once);
    }

    [Fact]
    public async Task OwnerOnlyActions_AreForbidden_WithoutASignedInUser()
    {
        _repositoryMock.Setup(r => r.GetProfileAsync(5)).ReturnsAsync(Profile(VerificationStatuses.Verified));
        _repositoryMock.Setup(r => r.GetProfileAsync(6)).ReturnsAsync(Profile(VerificationStatuses.Unverified, owner: null, id: 6));
        var video = new SaveVideoRequestDto { Title = "Intro", VideoUrl = "/videos/intro.mp4" };
        var profile = new SaveCandidateProfileRequestDto { Name = "Jane Doe", OcdId = "ocd-division/country:us/state:wi/cd:2" };

        Assert.Equal(ServiceOutcomeStatus.Forbidden, (await _service.UpdateProfileAsync(5, profile, null)).Status);
        Assert.Equal(ServiceOutcomeStatus.Forbidden, (await _service.AddVideoAsync(5, video, null)).Status);
        Assert.Equal(ServiceOutcomeStatus.Forbidden, (await _service.RequestVerificationAsync(6,
            new RequestVerificationDto { VerificationEmail = "a@b.org", VerificationFilingId = "H8WI02123" }, null)).Status);
        Assert.Equal(ServiceOutcomeStatus.Forbidden, (await _service.ClaimAsync(1, null)).Status);
    }

    [Fact]
    public async Task ClaimAsync_TakesTheNameAndRaceFromTheBallot()
    {
        _recordsMock.Setup(r => r.FindBallotCandidateAsync(31))
            .ReturnsAsync(new BallotCandidate("Jane Doe", "ocd-division/country:us/state:wi/cd:2", "U.S. House", "H8WI02123"));
        _repositoryMock.Setup(r => r.CreateProfileAsync(It.IsAny<CandidateProfile>()))
            .ReturnsAsync((CandidateProfile p) => { p.Id = 12; return p; });

        var claimed = await _service.ClaimAsync(31, "jane");

        Assert.Equal(ServiceOutcomeStatus.Success, claimed.Status);
        Assert.Equal((12, "Jane Doe", "ocd-division/country:us/state:wi/cd:2", "jane", VerificationStatuses.Unverified),
            (claimed.Data!.Id, claimed.Data.Name, claimed.Data.OcdId, claimed.Data.OwnerUsername, claimed.Data.VerificationStatus));
        Assert.Equal(ServiceOutcomeStatus.NotFound, (await _service.ClaimAsync(32, "jane")).Status);
    }

    [Fact]
    public async Task ClaimAsync_ReturnsTheExistingProfile_WithoutSomeoneElsesDetails()
    {
        _recordsMock.Setup(r => r.FindBallotCandidateAsync(31))
            .ReturnsAsync(new BallotCandidate("Jane Doe", "ocd-division/country:us/state:wi/cd:2", "U.S. House", null));
        _repositoryMock.Setup(r => r.GetByNameAndOcdIdAsync("Jane Doe", "ocd-division/country:us/state:wi/cd:2"))
            .ReturnsAsync(Profile(VerificationStatuses.Pending));

        var claimed = await _service.ClaimAsync(31, "someone_else");

        Assert.Equal((5, true, null), (claimed.Data!.Id, claimed.Data.IsClaimed, claimed.Data.VerificationEmail));
        _repositoryMock.Verify(r => r.CreateProfileAsync(It.IsAny<CandidateProfile>()), Times.Never);
    }

    [Fact]
    public async Task RequestVerificationAsync_StoresWhatTheOfficialRecordsSay()
    {
        _repositoryMock.Setup(r => r.GetProfileAsync(5)).ReturnsAsync(Profile(VerificationStatuses.Unverified));
        var check = new RecordCheck(false, "The FEC has no candidate H8WI09999.");
        _recordsMock.Setup(r => r.CheckAsync("Jane Doe", "ocd-division/country:us/state:wi/cd:2", "H8WI09999")).ReturnsAsync(check);
        _repositoryMock.Setup(r => r.SubmitVerificationRequestAsync(5, "jane@janedoe.org", "H8WI09999", null, "jane", check))
            .ReturnsAsync(Profile(VerificationStatuses.Pending));

        var result = await _service.RequestVerificationAsync(5, new RequestVerificationDto
        {
            VerificationEmail = " jane@janedoe.org ",
            VerificationFilingId = "H8WI09999"
        }, "jane");

        Assert.Equal(ServiceOutcomeStatus.Success, result.Status);
        _repositoryMock.Verify(r => r.SubmitVerificationRequestAsync(5, "jane@janedoe.org", "H8WI09999", null, "jane", check), Times.Once);
    }

    [Theory]
    // Claiming a profile first doesn't keep the real candidate out, except while a reviewer is looking at the claim.
    [InlineData("Unverified", ServiceOutcomeStatus.Success)]
    [InlineData("Rejected", ServiceOutcomeStatus.Success)]
    [InlineData("Pending", ServiceOutcomeStatus.Forbidden)]
    public async Task RequestVerificationAsync_AnotherAccountCanTakeOverAClaim_UnlessItIsWaitingForReview(string status, ServiceOutcomeStatus expected)
    {
        _repositoryMock.Setup(r => r.GetProfileAsync(5)).ReturnsAsync(Profile(status, owner: "squatter"));
        _repositoryMock.Setup(r => r.SubmitVerificationRequestAsync(5, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<RecordCheck?>()))
            .ReturnsAsync(Profile(VerificationStatuses.Pending));

        var result = await _service.RequestVerificationAsync(5, new RequestVerificationDto
        {
            VerificationEmail = "jane@janedoe.org",
            VerificationFilingId = "H8WI02123"
        }, "jane");

        Assert.Equal(expected, result.Status);
        _repositoryMock.Verify(r => r.SubmitVerificationRequestAsync(5, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), "jane", It.IsAny<RecordCheck?>()),
            expected == ServiceOutcomeStatus.Success ? Times.Once() : Times.Never());
    }

    [Fact]
    public async Task ReviewVerificationAsync_FollowsTheRequest()
    {
        _repositoryMock.Setup(r => r.GetProfileAsync(5)).ReturnsAsync(Profile(VerificationStatuses.Unverified));
        _repositoryMock.Setup(r => r.GetProfileAsync(6)).ReturnsAsync(Profile(VerificationStatuses.Pending, owner: "instructor", id: 6));
        _repositoryMock.Setup(r => r.GetProfileAsync(7)).ReturnsAsync(Profile(VerificationStatuses.Verified, id: 7));
        _repositoryMock.Setup(r => r.ReviewVerificationAsync(7, false, "Not the real candidate.", "instructor"))
            .ReturnsAsync(Profile(VerificationStatuses.Rejected, id: 7));

        // Nothing was asked yet, and a reviewer can't review their own claim.
        Assert.Equal(ServiceOutcomeStatus.InvalidInput, (await _service.ReviewVerificationAsync(5, new ReviewVerificationDto { Approve = true }, "instructor")).Status);
        Assert.Equal(ServiceOutcomeStatus.Forbidden, (await _service.ReviewVerificationAsync(6, new ReviewVerificationDto { Approve = true }, "INSTRUCTOR")).Status);
        // A badge given by mistake can be taken back, but not given twice.
        Assert.Equal(ServiceOutcomeStatus.InvalidInput, (await _service.ReviewVerificationAsync(7, new ReviewVerificationDto { Approve = true }, "instructor")).Status);
        var revoked = await _service.ReviewVerificationAsync(7, new ReviewVerificationDto { Approve = false, Notes = "Not the real candidate." }, "instructor");
        Assert.Equal(VerificationStatuses.Rejected, revoked.Data!.VerificationStatus);
    }

    [Fact]
    public async Task GetPendingAsync_ListsTheLongestWaitingFirst()
    {
        var older = Profile(VerificationStatuses.Pending, id: 1);
        older.VerificationRequestedAt = new DateTime(2026, 12, 1);
        var newer = Profile(VerificationStatuses.Pending, id: 2);
        newer.VerificationRequestedAt = new DateTime(2026, 12, 15);
        _repositoryMock.Setup(r => r.GetAllProfilesAsync(null))
            .ReturnsAsync(new[] { newer, Profile(VerificationStatuses.Verified, id: 3), older, Profile(VerificationStatuses.Rejected, id: 4) });

        var pending = (await _service.GetPendingAsync()).ToList();

        Assert.Equal([1, 2], pending.Select(p => p.Id));
        Assert.All(pending, p => Assert.NotNull(p.VerificationEmail));
    }

    [Fact]
    public async Task CreateProfileAsync_AssignsOwnerAndDefaultsIsVerifiedFalse()
    {
        _repositoryMock
            .Setup(r => r.GetByNameAndOcdIdAsync("Jane Doe", "ocd-division/country:us/state:wi/cd:2"))
            .ReturnsAsync((CandidateProfile?)null);

        _repositoryMock
            .Setup(r => r.CreateProfileAsync(It.IsAny<CandidateProfile>()))
            .ReturnsAsync((CandidateProfile p) =>
            {
                p.Id = 42;
                return p;
            });

        var result = await _service.CreateProfileAsync(new SaveCandidateProfileRequestDto
        {
            Name = "Jane Doe",
            OcdId = "ocd-division/country:us/state:wi/cd:2",
            Bio = "Community organizer"
        }, actorUsername: "jane_cand");

        Assert.Equal(ServiceOutcomeStatus.Success, result.Status);
        Assert.NotNull(result.Data);
        Assert.Equal(42, result.Data.Id);
        Assert.False(result.Data.IsVerified);
        Assert.Equal("jane_cand", result.Data.OwnerUsername);
        Assert.Equal(VerificationStatuses.Unverified, result.Data.VerificationStatus);
    }

    [Fact]
    public async Task CreateProfileAsync_ReturnsDuplicate_WhenNameAndOcdIdAlreadyExist()
    {
        _repositoryMock
            .Setup(r => r.GetByNameAndOcdIdAsync("Jane Doe", "ocd-division/country:us"))
            .ReturnsAsync(new CandidateProfile { Id = 1, Name = "Jane Doe", OcdId = "ocd-division/country:us" });

        var result = await _service.CreateProfileAsync(new SaveCandidateProfileRequestDto
        {
            Name = "Jane Doe",
            OcdId = "ocd-division/country:us"
        }, "jane");

        Assert.Equal(ServiceOutcomeStatus.Duplicate, result.Status);
    }

    [Fact]
    public async Task UpdateProfileAsync_ReturnsForbidden_WhenProfileIsUnverified()
    {
        _repositoryMock
            .Setup(r => r.GetProfileAsync(5))
            .ReturnsAsync(new CandidateProfile
            {
                Id = 5,
                Name = "Jane Doe",
                OcdId = "ocd-division/country:us",
                OwnerUsername = "jane",
                IsVerified = false
            });

        var result = await _service.UpdateProfileAsync(5, new SaveCandidateProfileRequestDto
        {
            Name = "Jane Doe",
            OcdId = "ocd-division/country:us",
            Bio = "Updated"
        }, actorUsername: "jane", isReviewer: false);

        Assert.Equal(ServiceOutcomeStatus.Forbidden, result.Status);
        _repositoryMock.Verify(r => r.UpdateProfileAsync(It.IsAny<int>(), It.IsAny<CandidateProfile>()), Times.Never);
    }

    [Fact]
    public async Task UpdateProfileAsync_ReturnsForbidden_WhenCallerDoesNotOwnVerifiedProfile()
    {
        _repositoryMock
            .Setup(r => r.GetProfileAsync(5))
            .ReturnsAsync(new CandidateProfile
            {
                Id = 5,
                Name = "Jane Doe",
                OcdId = "ocd-division/country:us",
                OwnerUsername = "jane",
                IsVerified = true,
                VerificationStatus = VerificationStatuses.Verified
            });

        var result = await _service.UpdateProfileAsync(5, new SaveCandidateProfileRequestDto
        {
            Name = "Jane Doe",
            OcdId = "ocd-division/country:us",
            Bio = "Hijacked"
        }, actorUsername: "other_candidate", isReviewer: false);

        Assert.Equal(ServiceOutcomeStatus.Forbidden, result.Status);
        _repositoryMock.Verify(r => r.UpdateProfileAsync(It.IsAny<int>(), It.IsAny<CandidateProfile>()), Times.Never);
    }

    [Fact]
    public async Task UpdateProfileAsync_Succeeds_ForVerifiedOwner()
    {
        var profile = new CandidateProfile
        {
            Id = 5,
            Name = "Jane Doe",
            OcdId = "ocd-division/country:us",
            OwnerUsername = "jane",
            IsVerified = true,
            VerificationStatus = VerificationStatuses.Verified
        };

        _repositoryMock.Setup(r => r.GetProfileAsync(5)).ReturnsAsync(profile);
        _repositoryMock.Setup(r => r.GetByNameAndOcdIdAsync("Jane Doe", "ocd-division/country:us")).ReturnsAsync(profile);
        _repositoryMock.Setup(r => r.UpdateProfileAsync(5, It.IsAny<CandidateProfile>())).ReturnsAsync(true);

        var result = await _service.UpdateProfileAsync(5, new SaveCandidateProfileRequestDto
        {
            Name = "Jane Doe",
            OcdId = "ocd-division/country:us",
            Bio = "Updated bio"
        }, actorUsername: "JANE", isReviewer: false);

        Assert.Equal(ServiceOutcomeStatus.Success, result.Status);
        _repositoryMock.Verify(r => r.UpdateProfileAsync(5, It.Is<CandidateProfile>(p => p.Bio == "Updated bio")), Times.Once);
    }

    [Fact]
    public async Task RequestVerificationAsync_PreventsSecondVerifiedClaimBySameAccount()
    {
        _repositoryMock.Setup(r => r.GetProfileAsync(2)).ReturnsAsync(new CandidateProfile
        {
            Id = 2,
            Name = "Second Candidate",
            OcdId = "ocd-division/country:us",
            IsVerified = false
        });

        _repositoryMock.Setup(r => r.GetAllProfilesAsync(null)).ReturnsAsync(new[]
        {
            new CandidateProfile
            {
                Id = 1,
                Name = "First Candidate",
                OcdId = "ocd-division/country:us",
                OwnerUsername = "jane",
                IsVerified = true
            }
        });

        var result = await _service.RequestVerificationAsync(2, new RequestVerificationDto
        {
            VerificationEmail = "jane@campaign.org",
            VerificationFilingId = "FEC-123"
        }, actorUsername: "jane", isReviewer: false);

        Assert.Equal(ServiceOutcomeStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task ReviewVerificationAsync_RejectRequiresNotes_AndApproveMarksVerified()
    {
        _repositoryMock.Setup(r => r.GetProfileAsync(3)).ReturnsAsync(new CandidateProfile
        {
            Id = 3,
            Name = "Alex Voter",
            OcdId = "ocd-division/country:us",
            VerificationStatus = VerificationStatuses.Pending
        });

        var rejectWithoutNotes = await _service.ReviewVerificationAsync(3, new ReviewVerificationDto
        {
            Approve = false,
            Notes = ""
        }, "instructor");

        Assert.Equal(ServiceOutcomeStatus.InvalidInput, rejectWithoutNotes.Status);

        _repositoryMock
            .Setup(r => r.ReviewVerificationAsync(3, true, "Verified FEC filing", "instructor"))
            .ReturnsAsync(new CandidateProfile
            {
                Id = 3,
                Name = "Alex Voter",
                OcdId = "ocd-division/country:us",
                IsVerified = true,
                VerificationStatus = VerificationStatuses.Verified,
                VerifiedBy = "instructor"
            });

        var approveResult = await _service.ReviewVerificationAsync(3, new ReviewVerificationDto
        {
            Approve = true,
            Notes = "Verified FEC filing"
        }, "instructor");

        Assert.Equal(ServiceOutcomeStatus.Success, approveResult.Status);
        Assert.True(approveResult.Data!.IsVerified);
        Assert.Equal(VerificationStatuses.Verified, approveResult.Data.VerificationStatus);
    }

    [Fact]
    public async Task AddVideoAsync_EnforcesVerifiedAndOwnerRules()
    {
        _repositoryMock.Setup(r => r.GetProfileAsync(10)).ReturnsAsync(new CandidateProfile
        {
            Id = 10,
            Name = "Jane",
            OcdId = "ocd-division/country:us",
            OwnerUsername = "jane",
            IsVerified = false
        });

        var unverifiedResult = await _service.AddVideoAsync(10, new SaveVideoRequestDto
        {
            Title = "Intro",
            VideoUrl = "/videos/intro.mp4"
        }, "jane", isReviewer: false);
        Assert.Equal(ServiceOutcomeStatus.Forbidden, unverifiedResult.Status);

        _repositoryMock.Setup(r => r.GetProfileAsync(10)).ReturnsAsync(new CandidateProfile
        {
            Id = 10,
            Name = "Jane",
            OcdId = "ocd-division/country:us",
            OwnerUsername = "jane",
            IsVerified = true
        });

        var wrongOwnerResult = await _service.AddVideoAsync(10, new SaveVideoRequestDto
        {
            Title = "Intro",
            VideoUrl = "/videos/intro.mp4"
        }, "someone_else", isReviewer: false);
        Assert.Equal(ServiceOutcomeStatus.Forbidden, wrongOwnerResult.Status);

        _repositoryMock
            .Setup(r => r.AddVideoAsync(10, It.IsAny<Video>()))
            .ReturnsAsync((int id, Video v) =>
            {
                v.Id = 99;
                v.CandidateProfileId = id;
                return v;
            });

        var validResult = await _service.AddVideoAsync(10, new SaveVideoRequestDto
        {
            Title = "Intro",
            VideoUrl = "/videos/intro.mp4"
        }, "jane", isReviewer: false);

        Assert.Equal(ServiceOutcomeStatus.Success, validResult.Status);
        Assert.Equal(99, validResult.Data!.Id);
    }

    [Fact]
    public async Task DeleteProfileAsync_AlwaysReturnsForbidden_EvenForOwnerOrReviewer()
    {
        var ownerAttempt = await _service.DeleteProfileAsync(10, "jane", isReviewer: false);
        var reviewerAttempt = await _service.DeleteProfileAsync(10, "instructor", isReviewer: true);

        Assert.Equal(ServiceOutcomeStatus.Forbidden, ownerAttempt.Status);
        Assert.Equal(ServiceOutcomeStatus.Forbidden, reviewerAttempt.Status);
        _repositoryMock.Verify(r => r.DeleteProfileAsync(It.IsAny<int>()), Times.Never);
    }
}
