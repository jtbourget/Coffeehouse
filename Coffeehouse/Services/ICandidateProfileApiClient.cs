using Coffeehouse.Models;

namespace Coffeehouse.Services;

public interface ICandidateProfileApiClient
{
    Task<ApiResult<List<CandidateProfileDisplay>>> GetProfilesAsync(string? ocdId = null, string? search = null);
    Task<ApiResult<CandidateProfileDisplay>> GetProfileAsync(int id);
    Task<ApiResult<CandidateProfileDisplay>> CreateProfileAsync(SaveCandidateProfileDto dto);
    Task<ApiResult> UpdateProfileAsync(int id, SaveCandidateProfileDto dto);
    Task<ApiResult> DeleteProfileAsync(int id);
    Task<ApiResult<CandidateProfileDisplay>> RequestVerificationAsync(int id, RequestVerificationDto dto);
    Task<ApiResult<CandidateProfileDisplay>> ReviewVerificationAsync(int id, ReviewVerificationDto dto);
    Task<ApiResult<Video>> AddVideoUrlAsync(int id, SaveVideoDto dto);
    Task<ApiResult<Video>> UploadVideoAsync(int id, string title, string filePath);
    Task<ApiResult<CandidateProfileDisplay>> FindOrCreateProfileAsync(string name, string ocdId, string? bio = null, string? websiteUrl = null);
}
