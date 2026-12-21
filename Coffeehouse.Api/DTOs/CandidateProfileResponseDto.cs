namespace Coffeehouse.Api.DTOs;

/// <summary>
/// Data transfer object representing a candidate profile and associated media.
/// Contains server-controlled properties like Id, CreatedAt, and IsVerified.
/// The owner and verification details are only filled in for the profile's owner and for reviewers.
/// </summary>
public class CandidateProfileResponseDto
{
    public int Id { get; set; }
    public string OcdId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Bio { get; set; }
    public string? WebsiteUrl { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? OwnerUsername { get; set; }

    /// <summary>True if a candidate account has claimed the profile. Shown to everyone, unlike who claimed it.</summary>
    public bool IsClaimed { get; set; }
    public bool IsVerified { get; set; }
    public string VerificationStatus { get; set; } = "Unverified";
    public string? VerificationEmail { get; set; }
    public string? VerificationFilingId { get; set; }
    public string? VerificationNotes { get; set; }
    public DateTime? VerificationRequestedAt { get; set; }
    public DateTime? VerifiedAt { get; set; }
    public string? VerifiedBy { get; set; }
    public bool? OfficialRecordMatched { get; set; }
    public string? OfficialRecordSummary { get; set; }
    public List<VideoResponseDto> Videos { get; set; } = new();
}
