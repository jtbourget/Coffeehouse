namespace Coffeehouse.Api.Services;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Repositories;
using Microsoft.Extensions.Logging;

/// <summary>
/// Scoped business service for candidate profile management.
/// Depends on the ICandidateProfileRepository interface.
/// Enforces business rules against existing data and returns outcomes decoupled from HTTP codes.
/// </summary>
/// <remarks>
/// Verification works like this: a candidate account claims the profile of a candidate on a ballot, then asks to be
/// verified with a campaign email and a filing ID. The filing ID is checked against official records (the FEC, or the
/// ballots the app has stored), and a reviewer, who sees what the check found, approves or rejects the request.
/// Only verified profiles show on ballots. Once verified, only a reviewer can change the profile's name or area.
/// </remarks>
public class CandidateProfileService : ICandidateProfileService
{
    private readonly ICandidateProfileRepository _repository;
    private readonly ICandidateProfileMapper _mapper;
    private readonly ICandidateRecords _records;
    private readonly ILogger<CandidateProfileService> _logger;

    public CandidateProfileService(
        ICandidateProfileRepository repository,
        ICandidateProfileMapper mapper,
        ICandidateRecords records,
        ILogger<CandidateProfileService> logger)
    {
        _repository = repository;
        _mapper = mapper;
        _records = records;
        _logger = logger;
    }

    public async Task<IEnumerable<CandidateProfileResponseDto>> GetAllProfilesAsync(string? ocdId = null, string? viewer = null, bool isReviewer = false)
    {
        _logger.LogDebug("Retrieving candidate profiles with filter ocdId: {OcdId}", ocdId ?? "(none)");
        var profiles = await _repository.GetAllProfilesAsync(ocdId);
        return profiles.Select(p => _mapper.ToDto(p, isReviewer || IsOwner(p, viewer)));
    }

    public async Task<CandidateProfileResponseDto?> GetProfileAsync(int id, string? viewer = null, bool isReviewer = false)
    {
        _logger.LogDebug("Retrieving candidate profile ID {Id}", id);
        var profile = await _repository.GetProfileAsync(id);
        if (profile == null)
        {
            _logger.LogInformation("Candidate profile ID {Id} was not found.", id);
            return null;
        }

        return _mapper.ToDto(profile, isReviewer || IsOwner(profile, viewer));
    }

    public async Task<IEnumerable<CandidateProfileResponseDto>> GetPendingAsync()
    {
        var profiles = await _repository.GetAllProfilesAsync();
        return profiles
            .Where(p => string.Equals(p.VerificationStatus, VerificationStatuses.Pending, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.VerificationRequestedAt ?? p.CreatedAt)
            .Select(p => _mapper.ToDto(p, includePrivate: true));
    }

    public async Task<ServiceOutcome<CandidateProfileResponseDto>> ClaimAsync(int candidateId, string? actorUsername, bool isReviewer = false)
    {
        var actor = Trimmed(actorUsername);
        if (actor == null && !isReviewer)
        {
            return ServiceOutcome<CandidateProfileResponseDto>.Forbidden("Sign in with a candidate account to claim a profile.");
        }

        var candidate = await _records.FindBallotCandidateAsync(candidateId);
        if (candidate == null)
        {
            return ServiceOutcome<CandidateProfileResponseDto>.NotFound($"Candidate with ID {candidateId} isn't on any stored ballot.");
        }

        var existing = await _repository.GetByNameAndOcdIdAsync(candidate.Name, candidate.OcdId);
        if (existing != null)
        {
            return ServiceOutcome<CandidateProfileResponseDto>.Success(_mapper.ToDto(existing, isReviewer || IsOwner(existing, actor)));
        }

        var created = await _repository.CreateProfileAsync(new CandidateProfile
        {
            Name = candidate.Name,
            OcdId = candidate.OcdId,
            CreatedAt = DateTime.UtcNow,
            IsVerified = false,
            VerificationStatus = VerificationStatuses.Unverified,
            OwnerUsername = isReviewer ? null : actor
        });
        _logger.LogInformation("Created candidate profile {Id} for ballot candidate {CandidateId}.", created.Id, candidateId);
        return ServiceOutcome<CandidateProfileResponseDto>.Success(_mapper.ToDto(created, includePrivate: true));
    }

    public async Task<ServiceOutcome<CandidateProfileResponseDto>> CreateProfileAsync(SaveCandidateProfileRequestDto request, string? actorUsername = null)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            _logger.LogWarning("CreateProfile failed: Candidate name is required.");
            return ServiceOutcome<CandidateProfileResponseDto>.InvalidInput("Candidate name is required.");
        }

        if (string.IsNullOrWhiteSpace(request.OcdId))
        {
            _logger.LogWarning("CreateProfile failed: District identifier (OcdId) is required.");
            return ServiceOutcome<CandidateProfileResponseDto>.InvalidInput("District identifier (OcdId) is required.");
        }

        // Business rule depending on existing data: Duplicate check
        var existing = await _repository.GetByNameAndOcdIdAsync(request.Name.Trim(), request.OcdId.Trim());
        if (existing != null)
        {
            _logger.LogWarning("CreateProfile failed: Candidate profile already exists for '{Name}' in district '{OcdId}'.", request.Name.Trim(), request.OcdId.Trim());
            return ServiceOutcome<CandidateProfileResponseDto>.Duplicate(
                $"A candidate profile already exists for '{request.Name.Trim()}' in district '{request.OcdId.Trim()}'.");
        }

        var entity = _mapper.ToEntity(request);
        // Server-controlled fields: client cannot set these
        entity.Name = entity.Name.Trim();
        entity.OcdId = entity.OcdId.Trim();
        entity.CreatedAt = DateTime.UtcNow;
        entity.IsVerified = false;
        entity.VerificationStatus = VerificationStatuses.Unverified;
        entity.OwnerUsername = Trimmed(actorUsername);

        var createdProfile = await _repository.CreateProfileAsync(entity);
        _logger.LogInformation("Created candidate profile with ID {Id} for '{Name}'.", createdProfile.Id, createdProfile.Name);
        return ServiceOutcome<CandidateProfileResponseDto>.Success(_mapper.ToDto(createdProfile, includePrivate: true));
    }

    public async Task<ServiceOutcome<CandidateProfileResponseDto>> UpdateProfileAsync(
        int id,
        SaveCandidateProfileRequestDto request,
        string? actorUsername = null,
        bool isReviewer = false)
    {
        var existing = await _repository.GetProfileAsync(id);
        if (existing == null)
        {
            _logger.LogWarning("UpdateProfile failed: Candidate profile with ID {Id} was not found.", id);
            return ServiceOutcome<CandidateProfileResponseDto>.NotFound($"Candidate profile with ID {id} was not found.");
        }

        if (!isReviewer)
        {
            if (!existing.IsVerified)
            {
                _logger.LogWarning("UpdateProfile denied: Candidate profile ID {Id} is not verified.", id);
                return ServiceOutcome<CandidateProfileResponseDto>.Forbidden("Candidates cannot edit their profile until verification is approved.");
            }

            if (!IsOwner(existing, actorUsername))
            {
                _logger.LogWarning("UpdateProfile denied: User '{User}' does not own verified profile ID {Id}.", actorUsername, id);
                return ServiceOutcome<CandidateProfileResponseDto>.Forbidden("You can only edit the candidate profile you have verified as.");
            }

            // The badge was given for one candidate in one race. Renaming the profile would move it to someone else.
            if (CandidateProfileLinks.NormalizeName(request.Name) != CandidateProfileLinks.NormalizeName(existing.Name) ||
                !string.Equals(request.OcdId?.Trim(), existing.OcdId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("UpdateProfile denied: User '{User}' tried to change the name or area of verified profile ID {Id}.", actorUsername, id);
                return ServiceOutcome<CandidateProfileResponseDto>.Forbidden(
                    "A verified profile's name and district can't be changed. Ask a reviewer if they are wrong.");
            }
        }

        // Business rule depending on existing data: Duplicate check against other profiles
        var duplicate = await _repository.GetByNameAndOcdIdAsync(request.Name.Trim(), request.OcdId.Trim());
        if (duplicate != null && duplicate.Id != id)
        {
            _logger.LogWarning("UpdateProfile failed: Candidate profile already exists for '{Name}' in district '{OcdId}' (ID {ExistingId}).", request.Name.Trim(), request.OcdId.Trim(), duplicate.Id);
            return ServiceOutcome<CandidateProfileResponseDto>.Duplicate(
                $"A candidate profile already exists for '{request.Name.Trim()}' in district '{request.OcdId.Trim()}'.");
        }

        var entity = _mapper.ToEntity(request);
        await _repository.UpdateProfileAsync(id, entity);

        var updated = await _repository.GetProfileAsync(id);
        _logger.LogInformation("Updated candidate profile with ID {Id}.", id);
        return ServiceOutcome<CandidateProfileResponseDto>.Success(_mapper.ToDto(updated!, includePrivate: true));
    }

    public Task<ServiceOutcome<bool>> DeleteProfileAsync(int id, string? actorUsername = null, bool isReviewer = false)
    {
        _logger.LogWarning("DeleteProfile denied: Deleting candidate profiles is disabled (profile ID {Id}, actor '{User}').", id, actorUsername ?? "anonymous");
        return Task.FromResult(ServiceOutcome<bool>.Forbidden("Deleting candidate profiles is not allowed."));
    }

    public async Task<ServiceOutcome<CandidateProfileResponseDto>> RequestVerificationAsync(
        int id,
        RequestVerificationDto request,
        string? actorUsername = null,
        bool isReviewer = false)
    {
        var existing = await _repository.GetProfileAsync(id);
        if (existing == null)
        {
            _logger.LogWarning("RequestVerification failed: Candidate profile with ID {Id} was not found.", id);
            return ServiceOutcome<CandidateProfileResponseDto>.NotFound($"Candidate profile with ID {id} was not found.");
        }

        if (existing.IsVerified)
        {
            return ServiceOutcome<CandidateProfileResponseDto>.InvalidInput("This candidate profile is already verified.");
        }

        var actor = Trimmed(actorUsername);
        string? newOwner = null;
        if (!isReviewer)
        {
            if (actor == null)
            {
                return ServiceOutcome<CandidateProfileResponseDto>.Forbidden("Sign in with a candidate account to request verification.");
            }

            if (!string.IsNullOrWhiteSpace(existing.OwnerUsername) && !IsOwner(existing, actor))
            {
                // Someone else's claim only holds while a reviewer is looking at it, so nobody can keep a real candidate out
                // by claiming their profile first. After a rejection, or if no request was made, another account may ask.
                if (string.Equals(existing.VerificationStatus, VerificationStatuses.Pending, StringComparison.OrdinalIgnoreCase))
                {
                    return ServiceOutcome<CandidateProfileResponseDto>.Forbidden("Another account's request for this candidate is waiting for review.");
                }
                _logger.LogInformation("Candidate profile ID {Id} is being claimed by a different account.", id);
            }

            var allProfiles = await _repository.GetAllProfilesAsync();
            if (allProfiles.Any(p => p.Id != id && p.IsVerified && IsOwner(p, actor)))
            {
                return ServiceOutcome<CandidateProfileResponseDto>.Forbidden("Your account is already verified for another candidate profile.");
            }
            newOwner = actor;
        }

        if (string.IsNullOrWhiteSpace(request.VerificationEmail))
        {
            return ServiceOutcome<CandidateProfileResponseDto>.InvalidInput("Official or campaign email is required.");
        }

        if (string.IsNullOrWhiteSpace(request.VerificationFilingId))
        {
            return ServiceOutcome<CandidateProfileResponseDto>.InvalidInput("Filing or candidate ID is required.");
        }

        var check = await _records.CheckAsync(existing.Name, existing.OcdId, request.VerificationFilingId);
        var updated = await _repository.SubmitVerificationRequestAsync(
            id,
            request.VerificationEmail.Trim(),
            request.VerificationFilingId.Trim(),
            string.IsNullOrWhiteSpace(request.VerificationNotes) ? null : request.VerificationNotes.Trim(),
            newOwner,
            check);

        if (updated == null)
        {
            return ServiceOutcome<CandidateProfileResponseDto>.NotFound($"Candidate profile with ID {id} was not found.");
        }

        _logger.LogInformation("Verification requested for candidate profile ID {Id} (official record match: {Matched}).", id, check.Matched);
        return ServiceOutcome<CandidateProfileResponseDto>.Success(_mapper.ToDto(updated, includePrivate: true));
    }

    public async Task<ServiceOutcome<CandidateProfileResponseDto>> ReviewVerificationAsync(int id, ReviewVerificationDto request, string reviewedBy)
    {
        var existing = await _repository.GetProfileAsync(id);
        if (existing == null)
        {
            _logger.LogWarning("ReviewVerification failed: Candidate profile with ID {Id} was not found.", id);
            return ServiceOutcome<CandidateProfileResponseDto>.NotFound($"Candidate profile with ID {id} was not found.");
        }

        // A request is approved or rejected once. A verified profile can still be rejected, to take the badge back.
        var pending = string.Equals(existing.VerificationStatus, VerificationStatuses.Pending, StringComparison.OrdinalIgnoreCase);
        if (request.Approve ? !pending : !pending && !existing.IsVerified)
        {
            return ServiceOutcome<CandidateProfileResponseDto>.InvalidInput(request.Approve
                ? "Only a profile waiting for review can be approved."
                : "Only a profile waiting for review, or a verified one, can be rejected.");
        }

        if (!request.Approve && string.IsNullOrWhiteSpace(request.Notes))
        {
            return ServiceOutcome<CandidateProfileResponseDto>.InvalidInput("Please provide a reason when rejecting a verification request.");
        }

        var reviewer = string.IsNullOrWhiteSpace(reviewedBy) ? "reviewer" : reviewedBy.Trim();
        if (IsOwner(existing, reviewer))
        {
            return ServiceOutcome<CandidateProfileResponseDto>.Forbidden("Another reviewer must review a profile you claimed.");
        }

        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        var updated = await _repository.ReviewVerificationAsync(id, request.Approve, notes, reviewer);
        if (updated == null)
        {
            return ServiceOutcome<CandidateProfileResponseDto>.NotFound($"Candidate profile with ID {id} was not found.");
        }

        _logger.LogInformation("Verification {Decision} for candidate profile ID {Id} by {Reviewer}.",
            request.Approve ? "approved" : "rejected", id, reviewer);
        return ServiceOutcome<CandidateProfileResponseDto>.Success(_mapper.ToDto(updated, includePrivate: true));
    }

    public async Task<ServiceOutcome<VideoResponseDto>> AddVideoAsync(
        int id,
        SaveVideoRequestDto request,
        string? actorUsername = null,
        bool isReviewer = false)
    {
        var profile = await _repository.GetProfileAsync(id);
        if (profile == null)
        {
            _logger.LogWarning("AddVideo failed: Candidate profile with ID {Id} was not found.", id);
            return ServiceOutcome<VideoResponseDto>.NotFound($"Candidate profile with ID {id} was not found.");
        }

        if (!profile.IsVerified)
        {
            _logger.LogWarning("AddVideo denied: Candidate profile ID {Id} is not verified.", id);
            return ServiceOutcome<VideoResponseDto>.Forbidden("Only verified candidates can add or upload videos. Complete verification first.");
        }

        if (!isReviewer && !IsOwner(profile, actorUsername))
        {
            _logger.LogWarning("AddVideo denied: User '{User}' does not own verified profile ID {Id}.", actorUsername, id);
            return ServiceOutcome<VideoResponseDto>.Forbidden("You can only add videos to the candidate profile you have verified as.");
        }

        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return ServiceOutcome<VideoResponseDto>.InvalidInput("Video title is required.");
        }

        if (string.IsNullOrWhiteSpace(request.VideoUrl))
        {
            return ServiceOutcome<VideoResponseDto>.InvalidInput("Video URL is required.");
        }

        var video = _mapper.ToEntity(new SaveVideoRequestDto
        {
            Title = request.Title.Trim(),
            VideoUrl = request.VideoUrl.Trim()
        });

        var addedVideo = await _repository.AddVideoAsync(id, video);
        if (addedVideo == null)
        {
            _logger.LogWarning("AddVideo failed: Candidate profile with ID {Id} was not found.", id);
            return ServiceOutcome<VideoResponseDto>.NotFound($"Candidate profile with ID {id} was not found.");
        }

        _logger.LogInformation("Added video {VideoId} to candidate profile with ID {Id}.", addedVideo.Id, id);
        return ServiceOutcome<VideoResponseDto>.Success(_mapper.ToDto(addedVideo));
    }

    /// <summary>True if the user owns the profile. Nobody owns an unclaimed profile, and a missing user owns nothing.</summary>
    private static bool IsOwner(CandidateProfile profile, string? username) =>
        Trimmed(username) is { } user && string.Equals(profile.OwnerUsername?.Trim(), user, StringComparison.OrdinalIgnoreCase);

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
