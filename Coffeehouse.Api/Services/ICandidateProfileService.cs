namespace Coffeehouse.Api.Services;

using System.Collections.Generic;
using System.Threading.Tasks;
using Coffeehouse.Api.DTOs;

/// <summary>
/// Service interface defining candidate profile operations.
/// </summary>
public interface ICandidateProfileService
{
    /// <param name="viewer">The signed-in user, who sees their own profile's private details.</param>
    /// <param name="isReviewer">Reviewers see every profile's private details.</param>
    Task<IEnumerable<CandidateProfileResponseDto>> GetAllProfilesAsync(string? ocdId = null, string? viewer = null, bool isReviewer = false);
    Task<CandidateProfileResponseDto?> GetProfileAsync(int id, string? viewer = null, bool isReviewer = false);

    /// <summary>Returns the profiles waiting for review, the longest-waiting first, with their private details.</summary>
    Task<IEnumerable<CandidateProfileResponseDto>> GetPendingAsync();

    /// <summary>
    /// Returns the profile of a candidate on a stored ballot, creating it for the signed-in candidate account if there is none.
    /// The profile takes the ballot's name and the race's area, so it can only ever show on that candidate's ballots.
    /// </summary>
    Task<ServiceOutcome<CandidateProfileResponseDto>> ClaimAsync(int candidateId, string? actorUsername, bool isReviewer = false);
    Task<ServiceOutcome<CandidateProfileResponseDto>> CreateProfileAsync(SaveCandidateProfileRequestDto request, string? actorUsername = null);
    Task<ServiceOutcome<CandidateProfileResponseDto>> UpdateProfileAsync(int id, SaveCandidateProfileRequestDto request, string? actorUsername = null, bool isReviewer = false);
    Task<ServiceOutcome<bool>> DeleteProfileAsync(int id, string? actorUsername = null, bool isReviewer = false);
    Task<ServiceOutcome<CandidateProfileResponseDto>> RequestVerificationAsync(int id, RequestVerificationDto request, string? actorUsername = null, bool isReviewer = false);
    Task<ServiceOutcome<CandidateProfileResponseDto>> ReviewVerificationAsync(int id, ReviewVerificationDto request, string reviewedBy);
    Task<ServiceOutcome<VideoResponseDto>> AddVideoAsync(int id, SaveVideoRequestDto request, string? actorUsername = null, bool isReviewer = false);
}
