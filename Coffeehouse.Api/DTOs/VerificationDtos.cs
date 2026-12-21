using System.ComponentModel.DataAnnotations;

namespace Coffeehouse.Api.DTOs;

/// <summary>
/// Request payload for a candidate submitting verification credentials.
/// </summary>
public class RequestVerificationDto
{
    [Required(ErrorMessage = "Official or campaign email is required.")]
    [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
    [MaxLength(200)]
    public string VerificationEmail { get; set; } = string.Empty;

    [Required(ErrorMessage = "Filing or candidate ID is required.")]
    [MinLength(3, ErrorMessage = "Filing ID must be at least 3 characters.")]
    [MaxLength(100)]
    public string VerificationFilingId { get; set; } = string.Empty;

    [MaxLength(1000)]
    public string? VerificationNotes { get; set; }
}

/// <summary>
/// Request payload for a candidate account claiming the profile of a candidate on a ballot.
/// </summary>
public class ClaimCandidateDto
{
    /// <summary>The ballot candidate's ID, from the civic API.</summary>
    [Range(1, int.MaxValue, ErrorMessage = "Choose a candidate from a ballot.")]
    public int CandidateId { get; set; }
}

/// <summary>
/// Request payload for a reviewer approving or rejecting a candidate verification request.
/// </summary>
public class ReviewVerificationDto
{
    public bool Approve { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }
}
