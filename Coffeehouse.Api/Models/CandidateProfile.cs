namespace Coffeehouse.Api.Models;

/// <summary>
/// Represents a candidate profile entity.
/// Contains server-controlled fields that the client cannot set:
/// - Id (database-generated identity)
/// - CreatedAt (server-assigned timestamp)
/// - IsVerified (server-controlled status flag)
/// </summary>
public class CandidateProfile
{
    public int Id { get; set; }
    
    /// <summary>
    /// The Open Civic Data Identifier (e.g., "ocd-division/country:us/state:ca")
    /// to link this profile to a specific geographic district.
    /// </summary>
    public string OcdId { get; set; } = string.Empty;
    
    /// <summary>
    /// The name of the candidate as it appears in the civic API, 
    /// used to match the third-party data to this claimed profile.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    
    public string? Bio { get; set; }
    
    public string? WebsiteUrl { get; set; }

    /// <summary>
    /// Server-generated creation timestamp (client cannot set).
    /// </summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Username of the candidate account that claimed/owns this profile.
    /// </summary>
    public string? OwnerUsername { get; set; }

    /// <summary>
    /// Server-controlled verification flag (client cannot set).
    /// </summary>
    public bool IsVerified { get; set; } = false;

    /// <summary>
    /// Server-controlled verification workflow status: Unverified, Pending, Verified, or Rejected.
    /// </summary>
    public string VerificationStatus { get; set; } = VerificationStatuses.Unverified;

    /// <summary>
    /// Campaign or official email submitted with a verification request.
    /// </summary>
    public string? VerificationEmail { get; set; }

    /// <summary>
    /// FEC or state filing identifier submitted with a verification request.
    /// </summary>
    public string? VerificationFilingId { get; set; }

    /// <summary>
    /// Candidate supporting notes or reviewer decision notes.
    /// </summary>
    public string? VerificationNotes { get; set; }

    /// <summary>
    /// Timestamp when verification was last requested.
    /// </summary>
    public DateTime? VerificationRequestedAt { get; set; }

    /// <summary>
    /// Timestamp when the verification request was approved or rejected.
    /// </summary>
    public DateTime? VerifiedAt { get; set; }

    /// <summary>
    /// Username of the reviewer who approved or rejected verification.
    /// </summary>
    public string? VerifiedBy { get; set; }

    /// <summary>
    /// Whether the official records checked when verification was requested list this candidate: true if they do,
    /// false if they don't, and null if they couldn't be checked. Shown to reviewers only.
    /// </summary>
    public bool? OfficialRecordMatched { get; set; }

    /// <summary>
    /// What the official record check found, such as "FEC record H8WI01234: SMITH, JANE, House WI-01". Shown to reviewers only.
    /// </summary>
    public string? OfficialRecordSummary { get; set; }
    
    // Navigation property for user-uploaded videos
    public List<Video> Videos { get; set; } = new();
}

/// <summary>
/// Canonical verification status strings for <see cref="CandidateProfile"/>.
/// </summary>
public static class VerificationStatuses
{
    public const string Unverified = "Unverified";
    public const string Pending = "Pending";
    public const string Verified = "Verified";
    public const string Rejected = "Rejected";
}
