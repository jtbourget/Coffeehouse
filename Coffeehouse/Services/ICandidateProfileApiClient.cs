using Coffeehouse.Models;

namespace Coffeehouse.Services;

/// <summary>
/// Strongly typed client contract for candidate profile CRUD, verification submission/review, and video uploads.
/// </summary>
public interface ICandidateProfileApiClient
{
    /// <summary>Fetches candidate profiles optionally filtered by OCD division or search text.</summary>
    Task<ApiResult<List<CandidateProfileDisplay>>> GetProfilesAsync(string? ocdId = null, string? search = null);

    /// <summary>Fetches a single candidate profile by identifier.</summary>
    Task<ApiResult<CandidateProfileDisplay>> GetProfileAsync(int id);

    /// <summary>Creates a new candidate profile owned by the signed-in candidate.</summary>
    Task<ApiResult<CandidateProfileDisplay>> CreateProfileAsync(SaveCandidateProfileDto dto);

    /// <summary>Updates a verified, caller-owned candidate profile.</summary>
    Task<ApiResult> UpdateProfileAsync(int id, SaveCandidateProfileDto dto);

    /// <summary>Deletes a caller-owned or reviewer-managed candidate profile.</summary>
    Task<ApiResult> DeleteProfileAsync(int id);

    /// <summary>Submits campaign verification credentials for a candidate profile.</summary>
    Task<ApiResult<CandidateProfileDisplay>> RequestVerificationAsync(int id, RequestVerificationDto dto);

    /// <summary>Approves or rejects a pending verification request as a reviewer.</summary>
    Task<ApiResult<CandidateProfileDisplay>> ReviewVerificationAsync(int id, ReviewVerificationDto dto);

    /// <summary>Attaches a hosted campaign video URL to a verified candidate profile.</summary>
    Task<ApiResult<Video>> AddVideoUrlAsync(int id, SaveVideoDto dto);

    /// <summary>Uploads a recorded or selected campaign video file via multipart form data.</summary>
    Task<ApiResult<Video>> UploadVideoAsync(int id, string title, string filePath);

    /// <summary>Returns the profile of a candidate on a ballot, creating it for the signed-in candidate if there is none.</summary>
    Task<ApiResult<CandidateProfileDisplay>> ClaimAsync(int candidateId);

    /// <summary>Returns the verification requests waiting for review, the longest-waiting first. Reviewers only.</summary>
    Task<ApiResult<List<CandidateProfileDisplay>>> GetPendingProfilesAsync();
}
