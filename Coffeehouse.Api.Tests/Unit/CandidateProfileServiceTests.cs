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
    private readonly CandidateProfileMapper _mapper = new();
    private readonly CandidateProfileService _service;

    public CandidateProfileServiceTests()
    {
        _service = new CandidateProfileService(
            _repositoryMock.Object,
            _mapper,
            NullLogger<CandidateProfileService>.Instance);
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
