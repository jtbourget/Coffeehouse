namespace Coffeehouse.Api.Services;

using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Models;

/// <summary>
/// Defines mapping operations between candidate profile and video entities and their corresponding data transfer objects.
/// </summary>
public interface ICandidateProfileMapper
{
    CandidateProfile ToEntity(SaveCandidateProfileRequestDto dto);
    /// <param name="includePrivate">
    /// True for the profile's owner and for reviewers: adds who owns it, the submitted email, filing ID and notes, who
    /// reviewed it, and the official record check.
    /// </param>
    CandidateProfileResponseDto ToDto(CandidateProfile entity, bool includePrivate = false);
    Video ToEntity(SaveVideoRequestDto dto);
    VideoResponseDto ToDto(Video entity);
}
