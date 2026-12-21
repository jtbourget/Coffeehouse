namespace Coffeehouse.Api.Repositories;

using System.Collections.Generic;
using System.Threading.Tasks;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;

/// <summary>
/// Defines repository operations for retrieving, creating, and updating candidate profiles.
/// </summary>
public interface ICandidateProfileRepository
{
    Task<IEnumerable<CandidateProfile>> GetAllProfilesAsync(string? ocdId = null);
    Task<CandidateProfile?> GetProfileAsync(int id);
    Task<CandidateProfile?> GetByNameAndOcdIdAsync(string name, string ocdId);
    Task<CandidateProfile> CreateProfileAsync(CandidateProfile profile);
    Task<bool> UpdateProfileAsync(int id, CandidateProfile profile);
    Task<bool> DeleteProfileAsync(int id);
    /// <param name="ownerUsername">The account the profile now belongs to, or null to keep its owner.</param>
    /// <param name="check">What official records say about the candidate.</param>
    Task<CandidateProfile?> SubmitVerificationRequestAsync(int id, string email, string filingId, string? notes, string? ownerUsername = null, RecordCheck? check = null);
    Task<CandidateProfile?> ReviewVerificationAsync(int id, bool approve, string? notes, string reviewedBy);
    Task<Video?> AddVideoAsync(int candidateProfileId, Video video);
    Task<bool> ProfileExistsAsync(int id);
}
