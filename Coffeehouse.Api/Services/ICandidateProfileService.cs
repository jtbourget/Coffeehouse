namespace Coffeehouse.Api.Services;

using System.Collections.Generic;
using System.Threading.Tasks;
using Coffeehouse.Api.DTOs;

/// <summary>
/// Service interface defining candidate profile operations.
/// </summary>
public interface ICandidateProfileService
{
    Task<IEnumerable<CandidateProfileResponseDto>> GetAllProfilesAsync(string? ocdId = null);
    Task<CandidateProfileResponseDto?> GetProfileAsync(int id);
    Task<ServiceOutcome<CandidateProfileResponseDto>> CreateProfileAsync(SaveCandidateProfileRequestDto request, string? actorUsername = null);
    Task<ServiceOutcome<CandidateProfileResponseDto>> UpdateProfileAsync(int id, SaveCandidateProfileRequestDto request, string? actorUsername = null, bool isReviewer = false);
    Task<ServiceOutcome<bool>> DeleteProfileAsync(int id, string? actorUsername = null, bool isReviewer = false);
    Task<ServiceOutcome<CandidateProfileResponseDto>> RequestVerificationAsync(int id, RequestVerificationDto request, string? actorUsername = null, bool isReviewer = false);
    Task<ServiceOutcome<CandidateProfileResponseDto>> ReviewVerificationAsync(int id, ReviewVerificationDto request, string reviewedBy);
    Task<ServiceOutcome<VideoResponseDto>> AddVideoAsync(int id, SaveVideoRequestDto request, string? actorUsername = null, bool isReviewer = false);
}
