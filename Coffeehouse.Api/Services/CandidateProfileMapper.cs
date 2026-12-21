namespace Coffeehouse.Api.Services;

using System;
using System.Linq;
using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Models;

/// <summary>
/// Provides mapping functionality between candidate profile and video entities and their corresponding data transfer objects.
/// </summary>
public class CandidateProfileMapper : ICandidateProfileMapper
{
    public CandidateProfile ToEntity(SaveCandidateProfileRequestDto dto)
    {
        return new CandidateProfile
        {
            OcdId = dto.OcdId,
            Name = dto.Name,
            Bio = dto.Bio,
            WebsiteUrl = dto.WebsiteUrl
        };
    }

    public CandidateProfileResponseDto ToDto(CandidateProfile entity, bool includePrivate = false)
    {
        var status = string.IsNullOrWhiteSpace(entity.VerificationStatus)
            ? (entity.IsVerified ? VerificationStatuses.Verified : VerificationStatuses.Unverified)
            : entity.VerificationStatus;

        return new CandidateProfileResponseDto
        {
            Id = entity.Id,
            OcdId = entity.OcdId,
            Name = entity.Name,
            Bio = entity.Bio,
            WebsiteUrl = entity.WebsiteUrl,
            CreatedAt = entity.CreatedAt,
            IsClaimed = !string.IsNullOrWhiteSpace(entity.OwnerUsername),
            IsVerified = entity.IsVerified,
            VerificationStatus = status,
            VerifiedAt = entity.VerifiedAt,
            // Contact details and filing IDs are private, and voters don't need to know who reviewed whom.
            OwnerUsername = includePrivate ? entity.OwnerUsername : null,
            VerificationEmail = includePrivate ? entity.VerificationEmail : null,
            VerificationFilingId = includePrivate ? entity.VerificationFilingId : null,
            VerificationNotes = includePrivate ? entity.VerificationNotes : null,
            VerificationRequestedAt = includePrivate ? entity.VerificationRequestedAt : null,
            VerifiedBy = includePrivate ? entity.VerifiedBy : null,
            OfficialRecordMatched = includePrivate ? entity.OfficialRecordMatched : null,
            OfficialRecordSummary = includePrivate ? entity.OfficialRecordSummary : null,
            Videos = entity.Videos?.Select(v => ToDto(v)).ToList() ?? new()
        };
    }

    public Video ToEntity(SaveVideoRequestDto dto)
    {
        return new Video
        {
            Title = dto.Title,
            VideoUrl = dto.VideoUrl
        };
    }

    public VideoResponseDto ToDto(Video entity)
    {
        return new VideoResponseDto
        {
            Id = entity.Id,
            Title = entity.Title,
            VideoUrl = entity.VideoUrl,
            UploadedAt = entity.UploadedAt,
            CandidateProfileId = entity.CandidateProfileId
        };
    }
}
